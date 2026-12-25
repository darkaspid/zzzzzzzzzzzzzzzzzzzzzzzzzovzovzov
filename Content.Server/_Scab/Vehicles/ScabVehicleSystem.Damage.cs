using System.Linq;
using System.Numerics;
using Content.Server.Damage.Systems;
using Content.Server.Explosion.EntitySystems;
using Content.Shared._Scab.Vehicles;
using Content.Shared.Camera;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Goobstation.Maths.FixedPoint;
using Content.Shared.Mobs.Components;
using Content.Shared.Popups;
using Content.Shared.Projectiles;
using Content.Shared.Storage;
using Content.Shared.Storage.Components;
using Content.Shared.Throwing;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.ContentPack;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Events;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Scab.Vehicles;

/// <summary>
/// Урон: снаряды - по столкновению, остальное - по DamageModifyEvent (дубли в тик отсекаются).
/// Дальше: сторона -> броня -> случайная деталь стороны -> деградация -> развал.
/// Плюс: таран (стены/люди), эффекты попаданий, звуки, тряска камеры, фары, обломки, взрыв.
/// </summary>
public sealed partial class ScabVehicleSystem
{
    [Dependency] private DamageableSystem _damageable = default!;
    [Dependency] private SharedAppearanceSystem _appearance = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private ExplosionSystem _explosion = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private IResourceManager _resource = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private ThrowingSystem _throwing = default!;
    [Dependency] private StaminaSystem _stamina = default!;

    private readonly HashSet<string> _missingSounds = new();

    /// <summary>
    /// Звук транспорта. Если файла нет в ресурсах - один раз пишем предупреждение и молчим:
    /// PlayPvs на несуществующем файле кидает FileNotFoundException и роняет сервер.
    /// </summary>
    private void PlaySafe(SoundSpecifier? sound, EntityUid uid)
    {
        if (sound == null)
            return;

        if (sound is SoundPathSpecifier path && !_resource.ContentFileExists(path.Path))
        {
            if (_missingSounds.Add(path.Path.ToString()))
                Log.Warning($"ScabVehicle: звуковой файл не найден: {path.Path}");
            return;
        }

        _audio.PlayPvs(sound, uid);
    }
    [Dependency] private SharedCameraRecoilSystem _recoil = default!;
    [Dependency] private SharedPointLightSystem _light = default!;

    private const string FxHit = "VehicleFxHit";
    private const string FxSparks = "VehicleFxSparks";
    private const string FxExplosion = "VehicleFxExplosion";

    private void InitializeDamage()
    {
        SubscribeLocalEvent<ScabVehicleComponent, StartCollideEvent>(OnCollide);
        SubscribeLocalEvent<ScabVehicleComponent, DamageModifyEvent>(OnDamageModify);
    }

    // ------------------------------------------------------------------ входящий урон

    private void OnCollide(Entity<ScabVehicleComponent> ent, ref StartCollideEvent args)
    {
        if (ent.Comp.Wrecked)
            return;

        if (TryComp<ProjectileComponent>(args.OtherEntity, out var proj))
        {
            ent.Comp.LastProjectileTick = _timing.CurTick;
            ApplyIncoming(ent, proj.Damage, proj.Shooter, args.OtherEntity);
            return;
        }

        if (!args.OurFixture.Hard || !args.OtherFixture.Hard)
            return;

        HandleImpact(ent, args.OtherEntity);
    }

    private void OnDamageModify(Entity<ScabVehicleComponent> ent, ref DamageModifyEvent args)
    {
        if (ent.Comp.Wrecked || ent.Comp.LastProjectileTick == _timing.CurTick)
            return;

        ApplyIncoming(ent, args.Damage, args.Origin, null);
    }

    /// <summary>Контакт корпуса: делегируем тарану (то же, что и свип по ходу движения).</summary>
    private void HandleImpact(Entity<ScabVehicleComponent> ent, EntityUid other)
    {
        if (!TryComp<PhysicsComponent>(ent, out var body))
            return;

        var vel = body.LinearVelocity;
        RamTarget(ent, other, vel.Length(), vel);
    }

    /// <summary>
    /// Свип по инерции: пока машина катится, всё перед капотом получает таран. Нужен, потому что
    /// StartCollide срабатывает один раз, а предметы/мобы с другими масками он может не ловить вовсе.
    /// </summary>
    private void UpdateRam()
    {
        var query = EntityQueryEnumerator<ScabVehicleComponent, ScabVehicleDriveComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var comp, out var drive, out var xform))
        {
            if (comp.RamHits.Count > 0)
            {
                List<EntityUid>? expired = null;
                foreach (var (target, until) in comp.RamHits)
                {
                    if (_timing.CurTime >= until || TerminatingOrDeleted(target))
                        (expired ??= new()).Add(target);
                }
                if (expired != null)
                {
                    foreach (var e in expired)
                        comp.RamHits.Remove(e);
                }
            }

            if (comp.Wrecked || drive.Momentum < comp.RamMinSpeed)
                continue;

            var rot = _transform.GetWorldRotation(xform);
            var fwd = rot.RotateVec(Vector2.UnitY) * drive.MomentumDir;
            var right = rot.RotateVec(Vector2.UnitX);
            var vel = fwd * drive.Momentum;
            var origin = _transform.GetMapCoordinates(uid, xform);
            var half = comp.HalfExtents;
            var center = new MapCoordinates(origin.Position + fwd * half.Y, origin.MapId);
            var ent = new Entity<ScabVehicleComponent>(uid, comp);

            foreach (var other in _lookup.GetEntitiesInRange(center, half.X + 0.4f))
            {
                // Список из lookup собран заранее: предыдущий RamTarget мог удалить эту сущность
                // (или родителя/контейнер), и у неё уже нет TransformComponent.
                if (other == uid || TerminatingOrDeleted(other))
                    continue;

                if (!TryComp(other, out TransformComponent? otherXform))
                    continue;

                var rel = _transform.GetWorldPosition(otherXform) - origin.Position;
                if (Vector2.Dot(rel, fwd) < half.Y - 0.9f || MathF.Abs(Vector2.Dot(rel, right)) > half.X + 0.35f)
                    continue;

                RamTarget(ent, other, drive.Momentum, vel);
            }
        }
    }

    private void RamTarget(Entity<ScabVehicleComponent> ent, EntityUid other, float speed, Vector2 vel)
    {
        var comp = ent.Comp;
        if (comp.Wrecked || other == ent.Owner || TerminatingOrDeleted(other)
            || HasComp<ScabVehicleRiderComponent>(other) || HasComp<ProjectileComponent>(other)
            || HasComp<ScabVehicleComponent>(other))
            return;

        if (comp.RamHits.TryGetValue(other, out var until) && _timing.CurTime < until)
            return;

        if (!TryComp<PhysicsComponent>(other, out var otherBody))
            return;

        var dir = vel.LengthSquared() > 0.01f
            ? Vector2.Normalize(vel)
            : _transform.GetWorldRotation(ent).RotateVec(Vector2.UnitY);

        if (HasComp<MobStateComponent>(other))
        {
            if (speed < comp.MobHitMinSpeed)
                return;

            comp.RamHits[other] = _timing.CurTime + TimeSpan.FromSeconds(0.7);
            RamMob(ent, other, speed, dir);
            return;
        }

        if (speed < comp.RamMinSpeed)
            return;

        switch (otherBody.BodyType)
        {
            case BodyType.Dynamic:
                comp.RamHits[other] = _timing.CurTime + TimeSpan.FromSeconds(0.3);
                if (speed >= comp.RamPushMinSpeed)
                    RamPush(ent, other, dir, speed);
                break;

            case BodyType.Static:
                comp.RamHits[other] = _timing.CurTime + TimeSpan.FromSeconds(0.4);
                RamStructure(ent, other, speed, dir);
                break;
        }
    }

    /// <summary>Моб: Blunt + мощный удар по стамине (на высокой скорости - ещё и отброс).</summary>
    private void RamMob(Entity<ScabVehicleComponent> ent, EntityUid other, float speed, Vector2 dir)
    {
        var comp = ent.Comp;
        var power = MathF.Sqrt(MathF.Max(comp.RamPower, 0.1f));

        var hitCoords = _transform.GetMapCoordinates(other);

        var hurt = new DamageSpecifier();
        hurt.DamageDict["Blunt"] = FixedPoint2.New(speed * comp.MobHitDamage * power);
        _damageable.TryChangeDamage(other, hurt, origin: ent);
        _stamina.TakeStaminaDamage(other, speed * comp.RamStaminaDamage * power, source: ent);

        if (speed >= comp.RamPushMinSpeed)
            RamPush(ent, other, dir, speed);

        Spawn(FxHit, hitCoords);
        PlaySafe(comp.HitSound, Deleted(other) ? ent.Owner : other);
        ShakeOccupants(ent, MathF.Min(speed * 0.03f, 0.6f));
    }

    /// <summary>Отброс по направлению движения с небольшим разносом в сторону. Только динамические тела.</summary>
    private void RamPush(Entity<ScabVehicleComponent> ent, EntityUid target, Vector2 dir, float speed)
    {
        var comp = ent.Comp;
        if (TerminatingOrDeleted(target))
            return;

        var rel = _transform.GetWorldPosition(target) - _transform.GetWorldPosition(ent);
        var lateral = rel - dir * Vector2.Dot(rel, dir);
        var push = lateral.LengthSquared() > 0.01f ? dir + Vector2.Normalize(lateral) * 0.35f : dir;
        push = Vector2.Normalize(push);

        var dist = Math.Clamp(speed * comp.RamPushPower * MathF.Sqrt(MathF.Max(comp.RamPower, 0.1f)), 1f, 10f);
        _throwing.TryThrow(target, push * dist, speed * 1.2f);
    }

    /// <summary>Структура: Structural + Blunt. Не двигается. Сломали - машина почти не страдает.</summary>
    private void RamStructure(Entity<ScabVehicleComponent> ent, EntityUid other, float speed, Vector2 dir)
    {
        var comp = ent.Comp;
        var amount = speed * comp.RamStructureDamage * comp.RamPower;

        var hitCoords = _transform.GetMapCoordinates(other);

        var dmg = new DamageSpecifier();
        dmg.DamageDict["Structural"] = FixedPoint2.New(amount);
        dmg.DamageDict["Blunt"] = FixedPoint2.New(amount * 0.4f);
        _damageable.TryChangeDamage(other, dmg, origin: ent);

        var broke = TerminatingOrDeleted(other) || EntityManager.IsQueuedForDeletion(other);

        Spawn(FxHit, hitCoords);
        PlaySafe(comp.HitSound, Deleted(other) ? ent.Owner : other);
        ShakeOccupants(ent, MathF.Min(speed * (broke ? 0.03f : 0.06f), 1.2f));

        if (speed < comp.CrashMinSpeed || _timing.CurTime < comp.NextCrash)
            return;

        var self = MathF.Pow(speed - comp.CrashMinSpeed + 1f, 1.35f) * comp.CrashDamage * (broke ? 0.25f : 1f);
        var blunt = new DamageSpecifier();
        blunt.DamageDict["Blunt"] = FixedPoint2.New(self);

        comp.NextCrash = _timing.CurTime + TimeSpan.FromSeconds(0.5);
        var side = SideFromWorldVector(ent, dir);
        Log.Info($"ScabVehicle {ToPrettyString(ent)}: ram {ToPrettyString(other)} speed={speed:0.#} dmg={amount:0.#} broke={broke} self={self:0.#}");
        ApplyHit(ent, side, self, blunt, null);
    }

    private void ApplyIncoming(Entity<ScabVehicleComponent> ent, DamageSpecifier damage, EntityUid? origin, EntityUid? sideSource)
    {
        var side = ResolveSide(ent, sideSource ?? origin);

        var dmg = new DamageSpecifier(damage);
        if (ent.Comp.Armor.TryGetValue(side, out var armorId))
            dmg = DamageSpecifier.ApplyModifierSet(dmg, _proto.Index(armorId));

        var total = 0f;
        foreach (var v in dmg.DamageDict.Values)
        {
            if (v > 0)
                total += v.Float();
        }
        if (total <= 0f)
            return;

        Log.Info($"ScabVehicle {ToPrettyString(ent)}: hit side={side} dmg={total:0.#}");
        ApplyHit(ent, side, total, dmg, origin);
    }

    private VehicleSide ResolveSide(Entity<ScabVehicleComponent> ent, EntityUid? source)
    {
        if (source is not { } src || TerminatingOrDeleted(src))
            return _random.Pick(AllSides);

        var delta = _transform.GetWorldPosition(src) - _transform.GetWorldPosition(ent);
        return SideFromWorldVector(ent, delta);
    }

    /// <summary>Мировой вектор -> сторона машины в локальных координатах с учётом габаритов.</summary>
    private VehicleSide SideFromWorldVector(Entity<ScabVehicleComponent> ent, Vector2 worldVec)
    {
        if (worldVec.LengthSquared() < 0.0001f)
            return _random.Pick(AllSides);

        var rot = _transform.GetWorldRotation(ent);
        var local = new Angle(-rot.Theta).RotateVec(worldVec);
        var half = ent.Comp.HalfExtents;
        var rx = MathF.Abs(local.X) / MathF.Max(half.X, 0.1f);
        var ry = MathF.Abs(local.Y) / MathF.Max(half.Y, 0.1f);

        if (rx > ry)
            return local.X > 0f ? VehicleSide.East : VehicleSide.West;

        return local.Y > 0f ? VehicleSide.North : VehicleSide.South;
    }

    private void ApplyHit(Entity<ScabVehicleComponent> ent, VehicleSide side, float amount,
        DamageSpecifier delta, EntityUid? origin)
    {
        var comp = ent.Comp;

        var hitSide = _random.Prob(comp.StrayHitChance) ? _random.Pick(AllSides) : side;

        PlayHitEffects(ent, hitSide, amount);

        var part = PickPart(comp, hitSide, null)
                   ?? PickPart(comp, null, VehiclePartKind.Chassis)
                   ?? PickPart(comp, null, null);

        if (part != null)
            DamagePart(ent, part, amount);

        if (part == null || part.Kind != VehiclePartKind.Chassis)
        {
            var frame = PickPart(comp, hitSide, VehiclePartKind.Chassis)
                        ?? PickPart(comp, null, VehiclePartKind.Chassis);
            if (frame != null)
                DamagePart(ent, frame, amount * comp.FrameTransfer);
        }

        if (comp.Wrecked)
            return;

        SplashOccupants(ent, hitSide, delta, origin);
        AfterDamage(ent);
    }

    private VehiclePart? PickPart(ScabVehicleComponent comp, VehicleSide? side, VehiclePartKind? kind)
    {
        var candidates = comp.Parts
            .Where(p => !p.Destroyed
                        && (side == null || p.Side == side)
                        && (kind == null || p.Kind == kind))
            .ToList();
        if (candidates.Count == 0)
            return null;

        var roll = _random.NextFloat() * candidates.Sum(p => Math.Max(0.01f, p.Weight));
        foreach (var p in candidates)
        {
            roll -= Math.Max(0.01f, p.Weight);
            if (roll <= 0f)
                return p;
        }
        return candidates[^1];
    }

    private void DamagePart(Entity<ScabVehicleComponent> ent, VehiclePart part, float amount)
    {
        if (part.Destroyed || amount <= 0f || ent.Comp.Wrecked)
            return;

        var before = part.Health.Float();
        part.Health = FixedPoint2.Max(FixedPoint2.Zero, part.Health - FixedPoint2.New(amount));

        if (part.Kind == VehiclePartKind.FuelTank && !part.Destroyed)
        {
            OnFuelTankDamaged(ent, part, amount);
            if (ent.Comp.Wrecked)
                return;
        }

        if (!part.Destroyed)
            return;

        OnPartDestroyed(ent, part);

        var overkill = amount - before;
        if (overkill > 0f && !ent.Comp.Wrecked)
        {
            var frame = PickPart(ent.Comp, part.Side, VehiclePartKind.Chassis)
                        ?? PickPart(ent.Comp, null, VehiclePartKind.Chassis);
            if (frame != null)
                DamagePart(ent, frame, overkill * ent.Comp.OverkillToFrame);
        }
    }

    // ------------------------------------------------------------------ детонация бака

    /// <summary>Любое попадание в бак: шанс мгновенного взрыва; если бак пробит сильно - поджигаем шнур.</summary>
    private void OnFuelTankDamaged(Entity<ScabVehicleComponent> ent, VehiclePart part, float amount)
    {
        var comp = ent.Comp;
        var hitFraction = amount / MathF.Max(part.MaxHealth.Float(), 1f);
        var chance = Math.Clamp(comp.FuelHitExplodeChance * (1f + hitFraction * 3f), 0f, 1f);

        if (_random.Prob(chance))
        {
            _popup.PopupEntity(Loc.GetString("scab-vehicle-fuel-boom"), ent, PopupType.LargeCaution);
            Wreck(ent, explode: true);
            return;
        }

        if (comp.FuelFuseEnd == null && part.Fraction <= comp.FuelFuseThreshold)
        {
            comp.FuelFuseEnd = _timing.CurTime + TimeSpan.FromSeconds(comp.FuelFuseTime);
            comp.NextFuseFx = TimeSpan.Zero;
            _popup.PopupEntity(Loc.GetString("scab-vehicle-fuel-leak"), ent, PopupType.LargeCaution);
        }
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        UpdateRam();

        List<Entity<ScabVehicleComponent>>? boom = null;
        var query = EntityQueryEnumerator<ScabVehicleComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (comp.Wrecked || comp.FuelFuseEnd is not { } end)
                continue;

            var tank = comp.Parts.FirstOrDefault(p => p.Kind == VehiclePartKind.FuelTank && !p.Destroyed);
            if (tank == null || tank.Fraction > comp.FuelFuseThreshold + 0.05f)
            {
                // бак починили (или он уже разрушен и обработан) - шнур гаснет
                comp.FuelFuseEnd = null;
                continue;
            }

            var ent = new Entity<ScabVehicleComponent>(uid, comp);
            if (_timing.CurTime >= comp.NextFuseFx)
            {
                comp.NextFuseFx = _timing.CurTime + TimeSpan.FromSeconds(0.3);
                Spawn(FxSparks, LocalToMap(ent, PartLocalPos(ent, tank)));
                ShakeOccupants(ent, 0.12f);
            }

            if (_timing.CurTime >= end)
                (boom ??= new()).Add(ent);
        }

        if (boom == null)
            return;

        foreach (var ent in boom)
        {
            if (!ent.Comp.Wrecked && !TerminatingOrDeleted(ent))
                Wreck(ent, explode: true);
        }
    }

    private void OnPartDestroyed(Entity<ScabVehicleComponent> ent, VehiclePart part)
    {
        _popup.PopupEntity(Loc.GetString("scab-vehicle-part-destroyed", ("part", Loc.GetString(part.Name))),
            ent, PopupType.MediumCaution);

        PlaySafe(ent.Comp.PartBreakSound, ent);
        Spawn(FxSparks, LocalToMap(ent, PartLocalPos(ent, part)));
        ShakeOccupants(ent, 0.5f);

        SpawnDebris(ent, part);

        switch (part.Kind)
        {
            case VehiclePartKind.FuelTank:
                if (_random.Prob(ent.Comp.FuelExplosionChance))
                    Wreck(ent, explode: true);
                break;

            case VehiclePartKind.AmmoRack:
                if (_random.Prob(ent.Comp.AmmoExplosionChance))
                {
                    _popup.PopupEntity(Loc.GetString("scab-vehicle-ammo-boom"), ent, PopupType.LargeCaution);
                    Wreck(ent, explode: true);
                }
                break;

            case VehiclePartKind.Cabin:
                foreach (var seat in ent.Comp.Seats.Where(s => s.Side == part.Side))
                {
                    if (_container.TryGetContainer(ent, ScabVehicleConst.SeatContainer(seat.Id), out var c)
                        && c is ContainerSlot { ContainedEntity: { } occupant })
                    {
                        Unseat(occupant);
                        DamageOccupantBlunt(occupant, 10);
                    }
                }
                break;

            case VehiclePartKind.Trunk:
                DumpTrunk(ent);
                break;
        }
    }

    private void SplashOccupants(Entity<ScabVehicleComponent> ent, VehicleSide side, DamageSpecifier delta, EntityUid? origin)
    {
        var cabinBroken = ent.Comp.Parts.Any(p => p.Kind == VehiclePartKind.Cabin && p.Side == side && p.Destroyed);

        foreach (var seat in ent.Comp.Seats.Where(s => s.Side == side))
        {
            if (!_container.TryGetContainer(ent, ScabVehicleConst.SeatContainer(seat.Id), out var c)
                || c is not ContainerSlot { ContainedEntity: { } occupant })
                continue;

            var chance = seat.HitChance * (cabinBroken ? 2f : 1f);
            if (!_random.Prob(Math.Clamp(chance, 0f, 1f)))
                continue;

            _damageable.TryChangeDamage(occupant, delta * seat.DamageShare, origin: origin);
            _popup.PopupEntity(Loc.GetString("scab-vehicle-hit-occupant"), occupant, occupant, PopupType.LargeCaution);
        }
    }

    private void DamageOccupantBlunt(EntityUid occupant, float amount)
    {
        var dmg = new DamageSpecifier();
        dmg.DamageDict["Blunt"] = FixedPoint2.New(amount);
        _damageable.TryChangeDamage(occupant, dmg);
    }

    public float GetIntegrity(ScabVehicleComponent comp)
    {
        var max = comp.Parts.Sum(p => p.MaxHealth.Float());
        return max <= 0f ? 1f : comp.Parts.Sum(p => p.Health.Float()) / max;
    }

    private void AfterDamage(Entity<ScabVehicleComponent> ent)
    {
        if (ent.Comp.Wrecked)
            return;

        var chassis = ent.Comp.Parts.Where(p => p.Kind == VehiclePartKind.Chassis).ToList();
        if (GetIntegrity(ent.Comp) <= ent.Comp.WreckIntegrity
            || (chassis.Count > 0 && chassis.All(p => p.Destroyed)))
        {
            Wreck(ent, explode: false);
            return;
        }

        UpdateDrive(ent);
        UpdateVisuals(ent);
        UpdateLights(ent);
    }

    // ------------------------------------------------------------------ визуал/фары

    private void UpdateVisuals(Entity<ScabVehicleComponent> ent)
    {
        foreach (var side in AllSides)
        {
            var parts = ent.Comp.Parts.Where(p => p.Side == side).ToList();
            var max = parts.Sum(p => p.MaxHealth.Float());
            var f = max <= 0f ? 1f : parts.Sum(p => p.Health.Float()) / max;

            var key = side switch
            {
                VehicleSide.North => VehicleVisuals.North,
                VehicleSide.South => VehicleVisuals.South,
                VehicleSide.East => VehicleVisuals.East,
                _ => VehicleVisuals.West,
            };
            _appearance.SetData(ent, key, f);
        }

        var engine = AvgOrOne(ent.Comp.Parts.Where(p => p.Kind == VehiclePartKind.Engine).Select(p => p.Fraction));
        _appearance.SetData(ent, VehicleVisuals.Integrity, GetIntegrity(ent.Comp));
        _appearance.SetData(ent, VehicleVisuals.EngineHealth, engine);
        _appearance.SetData(ent, VehicleVisuals.Destroyed,
            string.Join(',', ent.Comp.Parts.Where(p => p.Destroyed).Select(p => p.Id)));
    }

    /// <summary>Фары горят, пока за рулём кто-то есть и двигатель жив.</summary>
    private void UpdateLights(Entity<ScabVehicleComponent> ent)
    {
        var engines = ent.Comp.Parts.Where(p => p.Kind == VehiclePartKind.Engine).ToList();
        var engineOk = !ent.Comp.Wrecked && (engines.Count == 0 || engines.Any(p => !p.Destroyed));
        var driven = TryComp<ScabVehicleDriveComponent>(ent, out var drive) && drive.Driver != null;
        var on = driven && engineOk;

        _light.SetEnabled(ent, on);
        _appearance.SetData(ent, VehicleVisuals.Lights, on);
    }

    // ------------------------------------------------------------------ эффекты

    private Vector2 PartLocalPos(Entity<ScabVehicleComponent> ent, VehiclePart part)
    {
        if (part.FxOffset != Vector2.Zero)
            return part.FxOffset;

        var half = ent.Comp.HalfExtents;
        return part.Side switch
        {
            VehicleSide.North => new Vector2(0f, half.Y),
            VehicleSide.South => new Vector2(0f, -half.Y),
            VehicleSide.East => new Vector2(half.X, 0f),
            _ => new Vector2(-half.X, 0f),
        };
    }

    private MapCoordinates LocalToMap(Entity<ScabVehicleComponent> ent, Vector2 local)
    {
        var origin = _transform.GetMapCoordinates(ent);
        var rot = _transform.GetWorldRotation(ent);
        return new MapCoordinates(origin.Position + rot.RotateVec(local), origin.MapId);
    }

    private MapCoordinates EdgePosition(Entity<ScabVehicleComponent> ent, VehicleSide side)
    {
        var half = ent.Comp.HalfExtents;
        var local = side switch
        {
            VehicleSide.North => new Vector2(_random.NextFloat(-0.5f, 0.5f), half.Y),
            VehicleSide.South => new Vector2(_random.NextFloat(-0.5f, 0.5f), -half.Y),
            VehicleSide.East => new Vector2(half.X, _random.NextFloat(-1f, 1f)),
            _ => new Vector2(-half.X, _random.NextFloat(-1f, 1f)),
        };
        return LocalToMap(ent, local);
    }

    private void PlayHitEffects(Entity<ScabVehicleComponent> ent, VehicleSide side, float amount)
    {
        Spawn(FxHit, EdgePosition(ent, side));
        PlaySafe(ent.Comp.HitSound, ent);
        ShakeOccupants(ent, MathF.Min(0.08f + amount * 0.004f, 0.5f));
    }

    private void ShakeOccupants(Entity<ScabVehicleComponent> ent, float strength)
    {
        foreach (var seat in ent.Comp.Seats)
        {
            if (!_container.TryGetContainer(ent, ScabVehicleConst.SeatContainer(seat.Id), out var c)
                || c is not ContainerSlot { ContainedEntity: { } occupant })
                continue;

            var a = _random.NextFloat(0f, MathF.Tau);
            _recoil.KickCamera(occupant, new Vector2(MathF.Cos(a), MathF.Sin(a)) * strength);
        }
    }

    // ------------------------------------------------------------------ обломки

    private void SpawnDebris(Entity<ScabVehicleComponent> ent, VehiclePart part)
    {
        if (part.Debris.Count == 0)
            return;

        var local = PartLocalPos(ent, part);
        var dir = local.LengthSquared() > 0.01f ? Vector2.Normalize(local) : new Vector2(0f, 1f);

        foreach (var proto in part.Debris)
        {
            SpawnDebrisEntity(ent, proto, local, dir);
        }
    }

    private void SpawnDebrisEntity(Entity<ScabVehicleComponent> ent, EntProtoId proto, Vector2 localPos, Vector2 localDir, float speedMul = 1f)
    {
        var origin = _transform.GetMapCoordinates(ent);
        var rot = _transform.GetWorldRotation(ent);
        var carVel = TryComp<PhysicsComponent>(ent, out var body) ? body.LinearVelocity : Vector2.Zero;

        var jitter = new Vector2(_random.NextFloat(-0.35f, 0.35f), _random.NextFloat(-0.35f, 0.35f));
        var pos = origin.Position + rot.RotateVec(localPos + jitter);
        var worldDir = rot.RotateVec(localDir + jitter);
        if (worldDir.LengthSquared() > 0.001f)
            worldDir = Vector2.Normalize(worldDir);

        var debris = Spawn(proto, new MapCoordinates(pos, origin.MapId),
            rotation: new Angle(_random.NextFloat(0f, MathF.Tau)));

        _physics.SetLinearVelocity(debris, carVel * 0.5f + worldDir * _random.NextFloat(3f, 8f) * speedMul);
        _physics.SetAngularVelocity(debris, _random.NextFloat(-9f, 9f));
    }

    private void DumpTrunk(Entity<ScabVehicleComponent> ent)
    {
        if (TryComp<StorageComponent>(ent, out var storage))
            _container.EmptyContainer(storage.Container, true);
    }

    /// <summary>Развал: высадка, багажник, обломки, взрывная волна, огненный шар, звук, остов с дымом.</summary>
    private void Wreck(Entity<ScabVehicleComponent> ent, bool explode)
    {
        if (ent.Comp.Wrecked)
            return;
        ent.Comp.Wrecked = true;

        EjectAll(ent, injure: true);
        DumpTrunk(ent);
        _light.SetEnabled(ent, false);

        foreach (var part in ent.Comp.Parts.Where(p => !p.Destroyed))
        {
            SpawnDebris(ent, part);
        }

        for (var i = 0; i < ent.Comp.ScrapCount; i++)
        {
            var a = _random.NextFloat(0f, MathF.Tau);
            var dir = new Vector2(MathF.Cos(a), MathF.Sin(a));
            SpawnDebrisEntity(ent, ent.Comp.ScrapPrototype, dir * 0.6f, dir, explode ? 2.5f : 1f);
        }

        var coords = _transform.GetMapCoordinates(ent);
        var rot = _transform.GetWorldRotation(ent);

        // Визуальный взрыв (один, либо серия при взрыве бака)
        var blasts = explode ? 9 : 1;
        for (var i = 0; i < blasts; i++)
        {
            var offset = i == 0 ? Vector2.Zero : new Vector2(_random.NextFloat(-2f, 2f), _random.NextFloat(-2.4f, 2.4f));
            Spawn(FxExplosion, new MapCoordinates(coords.Position + offset, coords.MapId));
        }

        PlaySafe(ent.Comp.DestroySound, ent);
        if (explode)
            _explosion.QueueExplosion(coords, "Default", ent.Comp.BlastTotal, ent.Comp.BlastSlope, ent.Comp.BlastMaxTile, ent);
        else
            _explosion.QueueExplosion(coords, "Default", ent.Comp.WreckBlastTotal, ent.Comp.WreckBlastSlope, ent.Comp.WreckBlastMaxTile, ent);

        Spawn(ent.Comp.WreckPrototype, coords, rotation: rot);
        QueueDel(ent);
    }
}