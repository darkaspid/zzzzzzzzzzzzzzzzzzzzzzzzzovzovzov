using System.Linq;
using System.Numerics;
using Content.Server.Explosion.EntitySystems;
using Content.Shared._Scab.Vehicles;
using Content.Shared.CombatMode;
using Content.Shared.Popups;
using Content.Shared.Projectiles;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.ContentPack;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Events;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Random;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Server._Scab.Vehicles;

/// <summary>
/// Оружие машин. Клиент шлёт ScabVehicleFireEvent, пока игрок держит ЛКМ; сервер проверяет, что он сидит в этой машине,
/// и стреляет из всех точек его места (Seat), у которых прошёл кулдаун и не разрушена нужная деталь.
/// </summary>
public sealed partial class ScabVehicleWeaponSystem : EntitySystem
{
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IResourceManager _resource = default!;
    [Dependency] private ExplosionSystem _explosion = default!;
    [Dependency] private SharedCombatModeSystem _combat = default!;
    [Dependency] private SharedPopupSystem _popup = default!;

    private readonly Dictionary<(EntityUid Vehicle, string Hardpoint), (TimeSpan Next, int Ammo)> _state = new();
    private readonly HashSet<string> _missing = new();
    private readonly Dictionary<EntityUid, TimeSpan> _hint = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeNetworkEvent<ScabVehicleFireEvent>(OnFire);
        SubscribeLocalEvent<ScabVehicleBulletComponent, PreventCollideEvent>(OnPrevent);
        SubscribeLocalEvent<ScabVehicleBulletComponent, StartCollideEvent>(OnBulletHit);
        SubscribeLocalEvent<ScabVehicleComponent, ComponentShutdown>(OnVehicleShutdown);
    }

    private void OnVehicleShutdown(Entity<ScabVehicleComponent> ent, ref ComponentShutdown args)
    {
        foreach (var key in _state.Keys.Where(k => k.Vehicle == ent.Owner).ToList())
            _state.Remove(key);
    }

    private void OnPrevent(Entity<ScabVehicleBulletComponent> ent, ref PreventCollideEvent args)
    {
        if (args.OtherEntity == ent.Comp.Vehicle)
            args.Cancelled = true;
    }

    private void OnBulletHit(Entity<ScabVehicleBulletComponent> ent, ref StartCollideEvent args)
    {
        if (ent.Comp.Exploded || ent.Comp.ExplosionTotal <= 0f)
            return;

        ent.Comp.Exploded = true;
        _explosion.QueueExplosion(_transform.GetMapCoordinates(ent), "Default",
            ent.Comp.ExplosionTotal, ent.Comp.ExplosionSlope, ent.Comp.ExplosionMaxTile, ent.Owner);
    }

    private void OnFire(ScabVehicleFireEvent ev, EntitySessionEventArgs args)
    {
        if (args.SenderSession.AttachedEntity is not { } user)
            return;
        if (!TryComp<ScabVehicleRiderComponent>(user, out var rider))
            return;

        var vehicle = GetEntity(ev.Vehicle);
        if (rider.Vehicle != vehicle || !TryComp<ScabVehicleComponent>(vehicle, out var veh) || veh.Wrecked)
            return;
        if (!float.IsFinite(ev.Target.X) || !float.IsFinite(ev.Target.Y))
            return;

        // Стрелять из машины можно только в боевом режиме (клиент тоже проверяет, но доверяем только серверу)
        if (!_combat.IsInCombatMode(user))
        {
            Hint(user);
            return;
        }

        var xform = Transform(vehicle);
        var rot = _transform.GetWorldRotation(xform);
        var pos = _transform.GetWorldPosition(xform);
        var now = _timing.CurTime;

        foreach (var hp in veh.Hardpoints)
        {
            if (hp.Seat != rider.SeatId || string.IsNullOrEmpty(hp.Projectile))
                continue;
            if (!string.IsNullOrEmpty(hp.Part) && veh.Parts.Any(p => p.Id == hp.Part && p.Destroyed))
                continue;

            var key = (vehicle, hp.Id);
            if (!_state.TryGetValue(key, out var st))
                st = (TimeSpan.Zero, hp.Ammo);
            if (now < st.Next)
                continue;

            Fire(user, vehicle, hp, rot, pos, xform.MapID, ev.Target);

            st.Next = now + TimeSpan.FromSeconds(hp.Cooldown);
            if (hp.Ammo > 0)
            {
                st.Ammo--;
                if (st.Ammo <= 0)
                {
                    st.Next = now + TimeSpan.FromSeconds(hp.Reload);
                    st.Ammo = hp.Ammo;
                }
            }
            _state[key] = st;
        }
    }

    /// <summary>Подсказка «включите боевой режим» - не чаще раза в 3 секунды.</summary>
    private void Hint(EntityUid user)
    {
        var now = _timing.CurTime;
        if (_hint.TryGetValue(user, out var next) && now < next)
            return;

        if (_hint.Count > 64)
            _hint.Clear();

        _hint[user] = now + TimeSpan.FromSeconds(3);
        _popup.PopupEntity(Loc.GetString("scab-vehicle-fire-need-combat"), user, user);
    }

    private void Fire(EntityUid user, EntityUid vehicle, VehicleHardpoint hp, Angle rot, Vector2 pos, MapId map, Vector2 target)
    {
        var muzzle = pos + rot.RotateVec(hp.Offset);
        var facing = MathHelper.DegreesToRadians(hp.Facing);
        var ang = facing;

        if (hp.Arc > 0f)
        {
            var toTarget = target - muzzle;
            if (toTarget.LengthSquared() > 0.01f)
            {
                var local = (-rot).RotateVec(toTarget);
                var a = MathF.Atan2(-local.X, local.Y);
                var d = a - facing;
                while (d > MathF.PI) d -= MathF.Tau;
                while (d < -MathF.PI) d += MathF.Tau;
                var arc = MathHelper.DegreesToRadians(hp.Arc);
                ang = facing + Math.Clamp(d, -arc, arc);
            }
        }

        if (hp.Spread > 0f)
            ang += MathHelper.DegreesToRadians(_random.NextFloat(-hp.Spread, hp.Spread));

        var dir = rot.RotateVec(new Vector2(-MathF.Sin(ang), MathF.Cos(ang)));
        var bullet = Spawn(hp.Projectile, new MapCoordinates(muzzle, map), rotation: new Angle(MathF.Atan2(-dir.X, dir.Y)));

        var bc = EnsureComp<ScabVehicleBulletComponent>(bullet);
        bc.Vehicle = vehicle;
        Dirty(bullet, bc);

        if (TryComp<ProjectileComponent>(bullet, out var proj))
        {
            proj.Shooter = user;
            Dirty(bullet, proj);
        }

        var vel = dir * hp.Speed;
        if (TryComp<PhysicsComponent>(vehicle, out var vbody))
            vel += vbody.LinearVelocity;
        _physics.SetLinearVelocity(bullet, vel);

        // Снаряд летит по воздуху: иначе TileFrictionController гасит скорость, и пуля останавливается через пару метров.
        if (TryComp<PhysicsComponent>(bullet, out var bbody))
            _physics.SetBodyStatus(bullet, bbody, BodyStatus.InAir);

        if (hp.Cooldown >= 1f)
            Spawn("VehicleFxSparks", new MapCoordinates(muzzle, map));

        PlaySafe(hp.Sound, vehicle);
    }

    private void PlaySafe(string? path, EntityUid uid)
    {
        if (string.IsNullOrEmpty(path))
            return;

        if (!_resource.ContentFileExists(new ResPath(path)))
        {
            if (_missing.Add(path))
                Log.Warning($"ScabVehicle: звук выстрела не найден: {path}");
            return;
        }

        _audio.PlayPvs(new SoundPathSpecifier(path), uid);
    }
}