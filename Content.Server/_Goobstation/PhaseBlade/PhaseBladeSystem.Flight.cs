using System.Numerics;
using Content.Shared._Goobstation.PhaseBlade;
using Content.Shared.Damage.Components;
using Content.Shared.Mobs.Components;
using Content.Shared.Physics;
using Content.Shared.Weapons.Melee;
using Robust.Shared.Audio;
using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;

namespace Content.Server._Goobstation.PhaseBlade;

public sealed partial class PhaseBladeSystem
{
    [Dependency] private readonly SharedPhysicsSystem _physics = default!;

    private const float HitRadius = 0.6f;
    private const float SampleStep = 0.3f;
    private const float RehitDelay = 0.45f;
    private const float AirHoverTime = 0.45f;
    private const float WallHoverTime = 1.0f;

    private readonly List<(EntityUid, PhaseBladeFlightComponent)> _flights = new();

    private void UpdateFlights(float frameTime)
    {
        // Копия списка: урон может создавать и удалять сущности.
        _flights.Clear();
        var query = EntityQueryEnumerator<PhaseBladeFlightComponent>();
        while (query.MoveNext(out var uid, out var flight))
            _flights.Add((uid, flight));

        foreach (var (uid, flight) in _flights)
        {
            if (!flight.Released && !TerminatingOrDeleted(uid))
                UpdateFlight(uid, flight, frameTime);
        }
    }

    private void UpdateFlight(EntityUid uid, PhaseBladeFlightComponent flight, float frameTime)
    {
        flight.Age += frameTime;
        var current = _transform.GetMapCoordinates(uid);

        if (!TryComp<PhaseBladeComponent>(flight.Blade, out var blade)
            || TerminatingOrDeleted(flight.Owner)
            || _transform.GetMapCoordinates(flight.Owner).MapId != current.MapId
            || flight.Age > 9f)
        {
            Release(uid, flight, false);
            return;
        }

        switch (flight.State)
        {
            case PhaseBladeFlightState.Outbound:
                MoveOutbound(uid, flight, blade, current, frameTime);
                break;
            case PhaseBladeFlightState.Hover:
                UpdateHover(uid, flight, blade, current, frameTime);
                break;
            case PhaseBladeFlightState.Return:
                MoveReturn(uid, flight, blade, current, frameTime);
                break;
            case PhaseBladeFlightState.Spiral:
                MoveSpiral(uid, flight, blade, current, frameTime);
                break;
        }
    }

    #region Бросок

    private static Vector2 Bezier(PhaseBladeFlightComponent f, float s)
    {
        var inv = 1f - s;
        return inv * inv * f.Start + 2f * inv * s * f.Control + s * s * f.End;
    }

    private void MoveOutbound(EntityUid uid, PhaseBladeFlightComponent flight, PhaseBladeComponent blade,
        MapCoordinates current, float frameTime)
    {
        var ds = blade.ThrowSpeed * frameTime / flight.PathLength;
        var newS = MathF.Min(1f, flight.Progress + ds);
        var samples = Math.Max(1, (int) MathF.Ceiling(ds * flight.PathLength / SampleStep));

        var prev = current.Position;
        var hitWall = false;
        for (var i = 1; i <= samples && !hitWall; i++)
        {
            var point = Bezier(flight, float.Lerp(flight.Progress, newS, i / (float) samples));
            var delta = point - prev;
            var length = delta.Length();
            if (length > 0.001f)
            {
                var direction = delta / length;
                var ray = new CollisionRay(prev, direction, (int) CollisionGroup.Impassable);
                foreach (var hit in _physics.IntersectRay(current.MapId, ray, length + 0.15f, flight.Owner, false))
                {
                    if (hit.HitEntity == uid || HasComp<MobStateComponent>(hit.HitEntity))
                        continue;

                    point = prev + direction * MathF.Max(0f, hit.Distance - 0.25f);
                    hitWall = true;
                    Damage(flight, blade, hit.HitEntity);
                    Spawn("EffectPhaseBladeSpark", new MapCoordinates(hit.HitPos, current.MapId));
                    _audio.PlayPvs(new SoundPathSpecifier("/Audio/Weapons/Guns/Hits/laser_sear_wall.ogg"), uid);
                    break;
                }
            }

            Strike(uid, flight, blade, new MapCoordinates(point, current.MapId));
            prev = point;
        }

        flight.Progress = newS;
        _transform.SetWorldPosition(uid, prev);

        if (!hitWall && newS < 1f)
            return;

        // У стены клинок «вгрызается» и вращается на месте, в воздухе ненадолго зависает.
        flight.State = PhaseBladeFlightState.Hover;
        flight.WallHover = hitWall;
        flight.HoverLeft = hitWall ? WallHoverTime : AirHoverTime;
        SetVisual(uid, hitWall ? 55f : 44f, 0.5f);
    }

    private void UpdateHover(EntityUid uid, PhaseBladeFlightComponent flight, PhaseBladeComponent blade,
        MapCoordinates current, float frameTime)
    {
        Strike(uid, flight, blade, current);

        flight.SparkTimer -= frameTime;
        if (flight.WallHover && flight.SparkTimer <= 0f)
        {
            flight.SparkTimer = 0.11f;
            Spawn("EffectPhaseBladeSpark", new MapCoordinates(current.Position + _random.NextVector2(0.35f), current.MapId));
        }

        flight.HoverLeft -= frameTime;
        if (flight.HoverLeft > 0f)
            return;

        flight.State = PhaseBladeFlightState.Return;
        SetVisual(uid, 38f, 0.7f);
        _audio.PlayPvs(new SoundCollectionSpecifier("PhaseBladeMiss"), uid);
    }

    private void MoveReturn(EntityUid uid, PhaseBladeFlightComponent flight, PhaseBladeComponent blade,
        MapCoordinates current, float frameTime)
    {
        var owner = _transform.GetWorldPosition(flight.Owner);
        var toOwner = owner - current.Position;
        var distance = toOwner.Length();

        if (flight.ReturnTime <= 0f)
        {
            // Стартуем боком к владельцу: дальше самонаведение закручивает дугу.
            var baseAngle = MathF.Atan2(toOwner.Y, toOwner.X) + flight.Side * 1.2f;
            flight.Velocity = new Vector2(MathF.Cos(baseAngle), MathF.Sin(baseAngle)) * 16f;
        }

        flight.ReturnTime += frameTime;
        var speed = float.Lerp(16f, blade.ReturnSpeed, MathF.Min(1f, flight.ReturnTime / 0.35f));
        var maxTurn = (5f + 10f * flight.ReturnTime) * frameTime;

        var heading = MathF.Atan2(flight.Velocity.Y, flight.Velocity.X);
        var wanted = MathF.Atan2(toOwner.Y, toOwner.X);
        var diff = wanted - heading;
        while (diff > MathF.PI) diff -= MathF.Tau;
        while (diff < -MathF.PI) diff += MathF.Tau;
        heading += Math.Clamp(diff, -maxTurn, maxTurn);
        flight.Velocity = new Vector2(MathF.Cos(heading), MathF.Sin(heading)) * speed;

        var arrived = distance <= speed * frameTime + 0.5f;
        var next = arrived ? owner : current.Position + flight.Velocity * frameTime;
        Sweep(uid, flight, blade, current.Position, next, current.MapId);
        _transform.SetWorldPosition(uid, next);

        if (arrived)
            Release(uid, flight, true);
    }

    #endregion

    #region Спираль

    /// <summary>
    /// Гипотрохоида: основной виток расширяется, встречный виток с частотой -3 рисует четырёхлучевую звезду.
    /// </summary>
    private static Vector2 SpiralPoint(PhaseBladeComponent blade, PhaseBladeFlightComponent flight, Vector2 center, float t)
    {
        var theta = MathF.Tau * blade.SpiralTurns * t + flight.Phase;
        var radius = float.Lerp(blade.SpiralStartRadius, blade.SpiralEndRadius, t);
        var lobe = blade.SpiralLobeFrequency * (theta - flight.Phase) + flight.Phase;
        return center + radius * (new Vector2(MathF.Cos(theta), MathF.Sin(theta))
                                  + blade.SpiralLobeRatio * new Vector2(MathF.Cos(lobe), MathF.Sin(lobe)));
    }

    private void MoveSpiral(EntityUid uid, PhaseBladeFlightComponent flight, PhaseBladeComponent blade,
        MapCoordinates current, float frameTime)
    {
        var center = _transform.GetWorldPosition(flight.Owner);
        var from = flight.Elapsed;
        flight.Elapsed = MathF.Min(from + frameTime, blade.SpiralDuration);

        // Оценка максимальной скорости по кривой, чтобы шаги по дуге были не длиннее SampleStep.
        var omega = MathF.Tau * blade.SpiralTurns / blade.SpiralDuration;
        var maxSpeed = blade.SpiralEndRadius * omega * (1f + blade.SpiralLobeRatio * MathF.Abs(blade.SpiralLobeFrequency)) * 1.15f;
        var samples = Math.Max(1, (int) MathF.Ceiling(frameTime * maxSpeed / SampleStep));

        var position = current.Position;
        for (var i = 1; i <= samples; i++)
        {
            var t = float.Lerp(from, flight.Elapsed, i / (float) samples) / blade.SpiralDuration;
            position = SpiralPoint(blade, flight, center, t);
            Strike(uid, flight, blade, new MapCoordinates(position, current.MapId));
        }

        _transform.SetWorldPosition(uid, position);
        if (flight.Elapsed < blade.SpiralDuration)
            return;

        flight.State = PhaseBladeFlightState.Return;
        SetVisual(uid, 38f, 0.7f);
    }

    #endregion

    #region Урон

    private void Sweep(EntityUid uid, PhaseBladeFlightComponent flight, PhaseBladeComponent blade,
        Vector2 from, Vector2 to, MapId map)
    {
        var samples = Math.Max(1, (int) MathF.Ceiling((to - from).Length() / SampleStep));
        for (var i = 1; i <= samples; i++)
            Strike(uid, flight, blade, new MapCoordinates(Vector2.Lerp(from, to, i / (float) samples), map));
    }

    private void Strike(EntityUid uid, PhaseBladeFlightComponent flight, PhaseBladeComponent blade, MapCoordinates at)
    {
        foreach (var target in _lookup.GetEntitiesInRange(at, HitRadius, LookupFlags.Uncontained))
        {
            if (target == uid || target == flight.Owner || !HasComp<DamageableComponent>(target))
                continue;

            // Живые существа и стены/окна; предметы на полу и проводку не трогаем.
            var solid = TryComp<PhysicsComponent>(target, out var body) && body.CanCollide && body.Hard
                && (body.CollisionLayer & (int) CollisionGroup.Impassable) != 0;
            if (!solid && !HasComp<MobStateComponent>(target))
                continue;

            Damage(flight, blade, target);
        }
    }

    private void Damage(PhaseBladeFlightComponent flight, PhaseBladeComponent blade, EntityUid target)
    {
        if (flight.HitCooldowns.TryGetValue(target, out var ready) && flight.Age < ready
            || !TryComp<MeleeWeaponComponent>(flight.Blade, out var melee)
            || !HasComp<DamageableComponent>(target))
            return;

        flight.HitCooldowns[target] = flight.Age + RehitDelay;
        if (HasComp<MobStateComponent>(target))
        {
            MarkHit(blade, target);
            ApplyMark(target, blade);
            Spawn("EffectPhaseBladeSlash", _transform.GetMapCoordinates(target));
            _audio.PlayPvs(new SoundCollectionSpecifier("PhaseBladeHit"), target);
        }

        // Умножение сохраняет armorPenetration.
        _damageable.TryChangeDamage(target, melee.Damage * blade.FlightDamageMultiplier, origin: flight.Owner);
    }

    #endregion

    private void Release(EntityUid uid, PhaseBladeFlightComponent flight, bool toHand)
    {
        if (flight.Released)
            return;

        flight.Released = true;
        if (!TerminatingOrDeleted(flight.Blade))
        {
            var coords = toHand && !TerminatingOrDeleted(flight.Owner)
                ? Transform(flight.Owner).Coordinates
                : Transform(uid).Coordinates;
            _containers.Remove(flight.Blade, flight.Container, force: true, destination: coords);

            // Руки заняты или хозяин без сознания: клинок останется у его ног.
            if (toHand)
            {
                _hands.TryPickupAnyHand(flight.Owner, flight.Blade);
                Spawn("EffectPhaseBladeSpark", _transform.GetMapCoordinates(flight.Owner));
                _audio.PlayPvs(new SoundCollectionSpecifier("PhaseBladeHit"), flight.Owner);
            }
        }

        QueueDel(uid);
    }

    private void OnFlightTerminating(Entity<PhaseBladeFlightComponent> ent, ref EntityTerminatingEvent args)
    {
        // Если снаряд удалили извне, не даём клинку пропасть вместе с ним.
        if (ent.Comp.Released || TerminatingOrDeleted(ent.Comp.Blade)
            || Transform(ent).MapUid is not { } map || TerminatingOrDeleted(map))
            return;

        ent.Comp.Released = true;
        _containers.Remove(ent.Comp.Blade, ent.Comp.Container, force: true, destination: Transform(ent).Coordinates);
    }
}
