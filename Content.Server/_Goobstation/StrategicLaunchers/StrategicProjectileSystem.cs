// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;            // CS1061: ToArray
using Robust.Shared.Physics;  // CS0103: BodyType
using System.Numerics;
using Content.Goobstation.Maths.FixedPoint;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Explosion.EntitySystems;
using Content.Server.Temperature.Systems;
using Content.Shared._Goobstation.StrategicLaunchers;
using Content.Shared.Atmos.Components;
using Content.Shared.Damage;
using Content.Shared.Destructible;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Emp;
using Content.Shared.Eye.Blinding.Components;
using Content.Shared.Eye.Blinding.Systems;
using Content.Shared.Mobs.Components;
using Content.Shared.Projectiles;
using Content.Shared.Radiation.Components;
using Content.Shared.Repairable;
using Content.Shared.StatusEffectNew;
using Content.Shared.Stunnable;
using Content.Shared.Temperature.Components;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Events;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Spawners;
using Robust.Shared.Timing;

namespace Content.Server._Goobstation.StrategicLaunchers;

public sealed partial class StrategicProjectileSystem : EntitySystem
{
    [Dependency] IGameTiming _timing = default!;
    [Dependency] SharedTransformSystem _xform = default!;
    [Dependency] EntityLookupSystem _lookup = default!;
    [Dependency] SharedEmpSystem _emp = default!;
    [Dependency] DamageableSystem _damageable = default!;
    [Dependency] ExplosionSystem _explosion = default!;
    [Dependency] SharedStaminaSystem _stamina = default!;
    [Dependency] StatusEffectsSystem _status = default!;
    [Dependency] Content.Shared.StatusEffect.StatusEffectsSystem _oldStatus = default!;
    [Dependency] FlammableSystem _flammable = default!;
    [Dependency] TemperatureSystem _temperature = default!;
    [Dependency] SharedPhysicsSystem _physics = default!;
    [Dependency] SharedContainerSystem _container = default!;
    [Dependency] IPrototypeManager _proto = default!;
    [Dependency] IRobustRandom _random = default!;

    private const string CrewContainerId = "apex_crew";
    private readonly List<(TimeSpan At, MapCoordinates Pos)> _bomblets = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<StrategicProjectileComponent, MapInitEvent>(OnProjectileMapInit);
        SubscribeLocalEvent<StrategicProjectileComponent, StartCollideEvent>(OnStartCollide);
        SubscribeLocalEvent<StrategicProjectileComponent, PreventCollideEvent>(OnPreventCollide);
        SubscribeLocalEvent<StrategicProjectileComponent, DamageChangedEvent>(OnProjectileDamaged);
        SubscribeLocalEvent<StrategicProjectileComponent, DestructionEventArgs>(OnProjectileDestroyed);
    }

    private static bool IsDecoyWarhead(StrategicProjectileComponent component) =>
        component.IsDecoy || !string.IsNullOrEmpty(component.DecoyLabel) || component.DecoyProto != null;

    private EntityUid? GetShooter(EntityUid uid) =>
        TryComp<ProjectileComponent>(uid, out var proj) ? proj.Shooter : null;

    private void OnProjectileMapInit(EntityUid uid, StrategicProjectileComponent component, MapInitEvent args)
    {
        component.ImpactTime = _timing.CurTime;
        // Strategic ordnance always owns its own deletion/penetration lifecycle.
        if (TryComp<ProjectileComponent>(uid, out var projectile))
            projectile.DeleteOnCollide = false;
    }

    private void OnPreventCollide(EntityUid uid, StrategicProjectileComponent component, ref PreventCollideEvent args)
    {
        if (component.Played)
            return;

        var other = args.OtherEntity;

        // Bluspace phase passes through everything for its whole flight.
        if (component.Phase)
        {
            args.Cancelled = true;
            return;
        }

        EntityUid? launcher = null;
        if (TryComp<ProjectileComponent>(uid, out var proj))
        {
            if (other == proj.Shooter || other == proj.Weapon || proj.IgnoredEntities.Contains(other))
            {
                args.Cancelled = true;
                return;
            }
            launcher = proj.Weapon ?? proj.Shooter;
        }

        // The launcher and its own hull are ignored until the projectile clears the launch tube.
        if (launcher is { } launcherUid && Exists(launcherUid) &&
            TryComp<TransformComponent>(launcherUid, out var launcherXform))
        {
            if (other == launcherUid)
            {
                args.Cancelled = true;
                return;
            }

            var launcherGrid = launcherXform.GridUid;
            if (launcherGrid is { } grid && component.LaunchOrigin is { } origin)
            {
                var onLauncherGrid = other == grid || Transform(other).GridUid == grid;
                if (onLauncherGrid && origin.MapId == Transform(uid).MapID)
                {
                    var pos = _xform.GetWorldPosition(uid);
                    if (Vector2.Distance(origin.Position, pos) < 12f)
                    {
                        args.Cancelled = true;
                        return;
                    }
                }
            }
        }
    }

    private void OnProjectileDamaged(EntityUid uid, StrategicProjectileComponent component, DamageChangedEvent args)
    {
        if (!args.DamageIncreased || component.Played)
            return;

        // Trapped decoys go off on any damage, not just destruction.
        if (!component.Trap)
            return;

        var coords = _xform.GetMapCoordinates(uid);
        DetonateDirty(uid, component, coords, GetShooter(uid));
    }

    private void OnProjectileDestroyed(EntityUid uid, StrategicProjectileComponent component, DestructionEventArgs args)
    {
        if (component.Played)
            return;

        var coords = _xform.GetMapCoordinates(uid);
        var shooter = GetShooter(uid);

        // Downed nuclear/strategic warheads and trapped decoys go off dirty (EMP/radiation/jammer/area),
        // never with their full nuclear blast.
        if (component.Trap || component.DirtyOnDestroy)
        {
            DetonateDirty(uid, component, coords, shooter);
            return;
        }

        // Ordinary explosive shells intercepted in flight still cook off normally.
        if (!IsDecoyWarhead(component) && component.ExplosionIntensity > 0f)
        {
            Detonate(uid, component, coords, null, shooter, Transform(uid).GridUid, shotDown: true);
            return;
        }

        UnloadCrew(uid, coords);
        component.Played = true;
        QueueDel(uid);
    }

    private void OnStartCollide(EntityUid uid, StrategicProjectileComponent component, ref StartCollideEvent args)
    {
        if (component.Played || component.Stuck || !args.OtherFixture.Hard)
            return;

        var mapCoords = _xform.GetMapCoordinates(uid);
        var target = args.OtherEntity;
        var gridUid = Transform(target).GridUid ?? (HasComp<MapGridComponent>(target) ? target : null);
        Arrive(uid, component, mapCoords, target, GetShooter(uid), gridUid);
    }

    /// <summary>
    /// Handles reaching a surface/target point: delayed warheads stick first, everything else detonates.
    /// Trapped decoys touching a hull without being shot down only pop a small EMP.
    /// </summary>
    private void Arrive(EntityUid uid, StrategicProjectileComponent component, MapCoordinates mapCoords,
        EntityUid? target, EntityUid? shooter, EntityUid? gridUid)
    {
        if (component.Played || component.Stuck)
            return;

        if (component.Delay > 0f)
        {
            component.Stuck = true;
            component.StuckUntil = _timing.CurTime + TimeSpan.FromSeconds(component.Delay);
            if (TryComp<PhysicsComponent>(uid, out var body))
                _physics.SetLinearVelocity(uid, Vector2.Zero, body: body);
            return;
        }

        Detonate(uid, component, mapCoords, target, shooter, gridUid);
    }

    private void Detonate(EntityUid uid, StrategicProjectileComponent component, MapCoordinates mapCoords,
        EntityUid? target, EntityUid? shooter, EntityUid? gridUid, bool shotDown = false)
    {
        if (component.Played)
            return;

        if (component.Trap && !shotDown)
        {
            component.Played = true;
            _emp.EmpPulse(mapCoords, 5f, 150000f, TimeSpan.FromSeconds(10));
            QueueDel(uid);
            return;
        }

        // Non-trapped decoys unfold into an active decoy emitter instead of exploding.
        if (IsDecoyWarhead(component) && !component.Trap && component.DecoyProto != null)
        {
            DeployDecoy(uid, component, mapCoords);
            return;
        }

        component.Played = true;
        ApplyImpact(uid, component, mapCoords, target, shooter, gridUid);

        if (component.PulsesRemaining > 0)
        {
            EnsureComp<TimedDespawnComponent>(uid).Lifetime = MathF.Max(1f, component.PulsesRemaining * MathF.Max(0.1f, component.PulseDamageInterval) + 1f);
            return;
        }

        if (component.DeleteOnImpact)
            QueueDel(uid);
        else
            EnsureComp<TimedDespawnComponent>(uid).Lifetime = 0.25f;
    }

    /// <summary>
    /// Used by force-field domes and other external interceptors.
    /// </summary>
    public void ForceDetonate(EntityUid uid, EntityUid? target = null)
    {
        if (!TryComp<StrategicProjectileComponent>(uid, out var component) || component.Played)
            return;

        var coords = _xform.GetMapCoordinates(uid);
        Detonate(uid, component, coords, target ?? uid, GetShooter(uid), Transform(uid).GridUid);
    }

    public void DetonateDirty(EntityUid uid, StrategicProjectileComponent component, MapCoordinates coords, EntityUid? shooter)
    {
        if (component.Played)
            return;

        component.Played = true;
        ApplyDirtyImpact(uid, component, coords, shooter);
        QueueDel(uid);
    }

    private void ApplyDirtyImpact(EntityUid uid, StrategicProjectileComponent component, MapCoordinates coords, EntityUid? shooter)
    {
        var coordsConverted = _xform.ToCoordinates(coords);

        if (component.EmpRadius > 0f)
            _emp.EmpPulse(coords, component.EmpRadius, component.EmpEnergy, TimeSpan.FromSeconds(component.EmpDuration));

        if (component.RadiationIntensity > 0f)
            SpawnRadiationZone(component, coordsConverted);

        if (component.JamRadius > 0f)
            SpawnJammerField(uid, component, coordsConverted);

        if (component.AreaEffectProto is { } areaProto)
            SpawnAreaEffect(component, areaProto, coordsConverted);
    }

    public void SpawnRadiationZone(StrategicProjectileComponent component, EntityCoordinates coordsConverted)
    {
        var rad = Spawn("StrategicRadiationZone", coordsConverted);
        if (TryComp<RadiationSourceComponent>(rad, out var source))
        {
            source.Intensity = component.RadiationIntensity;
            source.TerminalDecaySlope = component.RadiationSlope;
        }
        EnsureComp<TimedDespawnComponent>(rad).Lifetime = component.RadiationDuration;
    }

    public void SpawnJammerField(EntityUid owner, StrategicProjectileComponent component, EntityCoordinates coordsConverted)
    {
        var jam = Spawn("StrategicJammerField", coordsConverted);
        if (TryComp<StrategicDeployedEffectComponent>(jam, out var deployed))
        {
            var lifetime = component.JamDuration > 0f ? component.JamDuration : 45f;
            deployed.Radius = component.JamRadius;
            deployed.JamRadius = component.JamRadius;
            deployed.Lifetime = lifetime;
            deployed.IsDecoy = false;
            deployed.Started = true;
            deployed.Expires = _timing.CurTime + TimeSpan.FromSeconds(lifetime);
            deployed.NextPulse = _timing.CurTime;
            EnsureComp<TimedDespawnComponent>(jam).Lifetime = lifetime;
        }
    }

    public EntityUid SpawnAreaEffect(StrategicProjectileComponent component, EntProtoId areaProto, EntityCoordinates coordsConverted)
    {
        var area = Spawn(areaProto, coordsConverted);
        if (TryComp<StrategicAreaEffectComponent>(area, out var areaComp))
        {
            areaComp.Radius = component.AreaEffectRadius > 0 ? component.AreaEffectRadius : areaComp.Radius;
            areaComp.Duration = component.AreaEffectDuration > 0 ? component.AreaEffectDuration : areaComp.Duration;
            if (component.AreaEffectDamage > 0)
                areaComp.DamagePerSecond = component.AreaEffectDamage;
            if (!string.IsNullOrEmpty(component.AreaEffectDamageType))
                areaComp.DamageType = component.AreaEffectDamageType;
            areaComp.PullStrength = component.AreaEffectPull ? component.AreaEffectPullStrength : 0f;
            areaComp.IgnoreShields = component.IgnoreShields;
            areaComp.Expires = _timing.CurTime + TimeSpan.FromSeconds(areaComp.Duration);
            areaComp.Started = true;
        }
        return area;
    }

    private void DeployDecoy(EntityUid uid, StrategicProjectileComponent component, MapCoordinates coords)
    {
        if (component.Played)
            return;

        component.Played = true;
        var coordsConverted = _xform.ToCoordinates(coords);
        if (component.DecoyProto is { } decoyProto)
        {
            var decoy = Spawn(decoyProto, coordsConverted);
            if (TryComp<StrategicDeployedEffectComponent>(decoy, out var deployed))
            {
                deployed.Lifetime = component.DecoyTime > 0f ? component.DecoyTime : component.DecoyLifetime;
                deployed.DecoyChance = 0.75f;
                deployed.IsDecoy = true;
                deployed.Trap = component.Trap;
                deployed.TrapEmpRadius = component.EmpRadius > 0f ? component.EmpRadius : 10f;
                deployed.TrapEmpEnergy = component.EmpEnergy;
                deployed.TrapEmpDuration = component.EmpDuration;
                deployed.TrapRadiationIntensity = component.RadiationIntensity;
                deployed.TrapRadiationDuration = component.RadiationDuration;
                deployed.TrapJamRadius = component.JamRadius;
                deployed.TrapJamDuration = component.JamDuration;
                deployed.TrapAreaEffectProto = component.AreaEffectProto;
                deployed.TrapAreaEffectRadius = component.AreaEffectRadius;
                deployed.TrapAreaEffectDuration = component.AreaEffectDuration;
                deployed.Started = true;
                deployed.Expires = _timing.CurTime + TimeSpan.FromSeconds(deployed.Lifetime);
                deployed.NextPulse = _timing.CurTime;
            }
        }
        QueueDel(uid);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        // Delayed cluster bomblets (old cluster semantics: timed explosions spread in area).
        var budget = 6;
        for (var i = 0; i < _bomblets.Count && budget > 0;)
        {
            if (_bomblets[i].At > _timing.CurTime)
            {
                i++;
                continue;
            }

            _explosion.QueueExplosion(_bomblets[i].Pos, "Default", 40f, 5f, 10f, null);
            _bomblets.RemoveAt(i);
            budget--;
        }

        var airburstQuery = EntityQueryEnumerator<StrategicProjectileComponent, TransformComponent>();
        while (airburstQuery.MoveNext(out var uid, out var component, out var xform))
        {
            if (TerminatingOrDeleted(uid))
                continue;

            var mapCoords = _xform.GetMapCoordinates(uid, xform);
            var shooter = GetShooter(uid);

            // Post-impact periodic pulses continue after the warhead has detonated.
            if (component.Played)
            {
                if (component.PulsesRemaining <= 0 || _timing.CurTime < component.NextPulse)
                    continue;

                ApplyPulse(uid, component, xform);
                component.PulsesRemaining--;
                component.NextPulse = _timing.CurTime + TimeSpan.FromSeconds(MathF.Max(0.1f, component.PulseDamageInterval));

                if (component.PulsesRemaining <= 0 && component.DeleteOnImpact)
                    QueueDel(uid);
                continue;
            }

            // Stuck warheads: decoys just fade, everything else detonates when the fuze expires.
            if (component.Stuck)
            {
                if (_timing.CurTime < component.StuckUntil)
                    continue;

                if (component.Trap && IsDecoyWarhead(component))
                {
                    component.Played = true;
                    QueueDel(uid);
                }
                else
                {
                    Detonate(uid, component, mapCoords, null, shooter, xform.GridUid);
                }
                continue;
            }

            // Timed airburst fuze detonates while still flying.
            if (component.AirburstDelay >= 0f &&
                _timing.CurTime >= component.ImpactTime + TimeSpan.FromSeconds(component.AirburstDelay))
            {
                Detonate(uid, component, mapCoords, null, shooter, xform.GridUid);
                continue;
            }

            var hasTarget = component.Target is { } targetMap && targetMap.MapId == mapCoords.MapId;
            var toTarget = Vector2.Zero;
            if (hasTarget && component.Target is { } validTarget)
                toTarget = validTarget.Position - mapCoords.Position;
            var speed = component.Speed > 0f
                ? component.Speed
                : TryComp<PhysicsComponent>(uid, out var body) ? body.LinearVelocity.Length() : 0f;
            component.Traveled += speed * frameTime;
            var reach = MathF.Max(component.ProximityRadius, speed * frameTime + 0.5f);
            var reachedTarget = hasTarget && toTarget.Length() <= reach;
            var reachedMax = component.MaxDistance > 0f && component.Traveled >= component.MaxDistance;

            // Decoy warheads reach the target/max distance, hang there for DecoyTime, then fade.
            if (IsDecoyWarhead(component))
            {
                if (reachedTarget || reachedMax)
                {
                    if (!component.Trap && component.DecoyProto != null)
                    {
                        DeployDecoy(uid, component, mapCoords);
                        continue;
                    }

                    component.Stuck = true;
                    component.StuckUntil = _timing.CurTime + TimeSpan.FromSeconds(component.DecoyTime > 0f ? component.DecoyTime : 25f);
                    if (TryComp<PhysicsComponent>(uid, out var decoyBody))
                        _physics.SetLinearVelocity(uid, Vector2.Zero, body: decoyBody);
                }
                continue;
            }

            if (reachedTarget || reachedMax)
            {
                Arrive(uid, component, mapCoords, null, shooter, xform.GridUid);
                continue;
            }
        }
    }

    private void ApplyPulse(EntityUid uid, StrategicProjectileComponent component, TransformComponent xform)
    {
        if (component.PulseDamageRadius <= 0f || component.PulseDamage <= 0f)
            return;

        var coords = _xform.GetMapCoordinates(uid, xform);
        if (!_proto.TryIndex<Content.Shared.Damage.Prototypes.DamageTypePrototype>(component.PulseDamageType, out var damageType))
            return;

        EntityUid? shooterGrid = null;
        if (component.PulsesOnlyHostiles && TryComp<ProjectileComponent>(uid, out var proj) &&
            proj.Shooter is { } shooter && Exists(shooter))
        {
            shooterGrid = Transform(shooter).GridUid;
        }

        var spec = new DamageSpecifier(damageType, component.PulseDamage);
        foreach (var ent in _lookup.GetEntitiesInRange<DamageableComponent>(coords, component.PulseDamageRadius))
        {
            if (ent.Owner == uid)
                continue;
            if (component.PulsesOnlyHostiles && shooterGrid != null && Transform(ent.Owner).GridUid == shooterGrid)
                continue;
            _damageable.TryChangeDamage((ent.Owner, ent.Comp), spec, true, origin: uid);
        }
    }

    public void ApplyImpact(EntityUid uid, StrategicProjectileComponent component, MapCoordinates coords, EntityUid? target, EntityUid? shooter, EntityUid? gridUid = null)
    {
        var coordsConverted = _xform.ToCoordinates(coords);
        var bonus = 1f;
        if (gridUid is { } grid && TryComp<StrategicKineticFreezeComponent>(grid, out var frozen))
        {
            if (frozen.Expires > _timing.CurTime)
                bonus += frozen.Bonus;
            RemCompDeferred<StrategicKineticFreezeComponent>(grid);
        }

        var direction = _xform.GetWorldRotation(uid).ToWorldVec();
        if (direction.LengthSquared() < 0.0001f && TryComp<ProjectileComponent>(uid, out var projComp))
            direction = projComp.Angle.ToVec();
        if (direction.LengthSquared() < 0.0001f)
            direction = Vector2.UnitX;
        direction = direction.Normalized();

        var dropPos = coords.Position + direction * (component.CrewCapacity > 0 ? 2.5f : 0f);
        var dropCoords = new MapCoordinates(dropPos, coords.MapId);

        // 1. EMP.
        if (component.EmpRadius > 0f)
            _emp.EmpPulse(coords, component.EmpRadius, component.EmpEnergy, TimeSpan.FromSeconds(component.EmpDuration));

        // 2. Standard explosion.
        if (component.ExplosionIntensity > 0f)
        {
            _explosion.QueueExplosion(
                coords,
                component.ExplosionType,
                component.ExplosionIntensity * bonus,
                component.ExplosionSlope,
                component.ExplosionMaxTileIntensity,
                shooter ?? uid,
                component.ExplosionTileBreakScale,
                component.ExplosionMaxTileBreak,
                component.ExplosionCanCreateVacuum);
        }

        // 3. Direct structural damage in radius.
        if (component.AreaDamageRadius > 0f && (component.AreaExplosiveDamage > 0f || component.AreaStructuralDamage > 0f))
            ApplyAreaDamage(coords, component, uid, shooter, target, bonus);

        // 4. Cumulative jet (shaped charge).
        if (component.JetLength > 0f && component.JetDamage > 0f)
            FireJet(coords, direction, component, uid, shooter);

        // 5. Radiation zone.
        if (component.RadiationIntensity > 0f)
            SpawnRadiationZone(component, coordsConverted);

        // 6. Spawn the hazard / persistent area effect at the impact point.
        if (component.AreaEffectProto is { } areaProto)
            SpawnAreaEffect(component, areaProto, coordsConverted);

        // 7. Old-style timed cluster bomblets spread around the impact point.
        if (component.ClusterCount > 0)
        {
            for (var i = 0; i < component.ClusterCount; i++)
            {
                var at = _timing.CurTime + TimeSpan.FromSeconds(component.ClusterTime * i / component.ClusterCount + _random.NextFloat() * 0.25f);
                var pos = new MapCoordinates(coords.Position + _random.NextVector2(component.ClusterSpread), coords.MapId);
                _bomblets.Add((at, pos));
            }
        }

        // 8. One-shot gravity pull.
        if (component.Pull > 0f)
        {
            foreach (var ent in _lookup.GetEntitiesInRange(coords, component.Pull))
            {
                if (!TryComp<PhysicsComponent>(ent, out var body) || body.BodyType == BodyType.Static)
                    continue;
                var delta = coords.Position - _xform.GetWorldPosition(ent);
                if (delta.LengthSquared() > 0.1f)
                    _physics.SetLinearVelocity(ent, Vector2.Normalize(delta) * 12f, body: body);
            }
        }

        // 9. Jammer field.
        if (component.JamRadius > 0f)
            SpawnJammerField(uid, component, coordsConverted);

        // 10. Repair module: zero damage of structures/machines (not mobs, not guns) in radius.
        if (component.RepairRadius > 0f)
        {
            foreach (var ent in _lookup.GetEntitiesInRange<DamageableComponent>(coords, component.RepairRadius))
            {
                if (HasComp<MobStateComponent>(ent.Owner) || HasComp<GunComponent>(ent.Owner))
                    continue;
                _damageable.SetAllDamage((ent.Owner, ent.Comp), FixedPoint2.Zero);
            }
        }

        // 11. Crew and cargo are unloaded past the breached hull.
        UnloadCrew(uid, dropCoords);

        // 12. Payload ring spawned around the drop point.
        if (component.SpawnPayload.Count > 0)
        {
            for (var i = 0; i < component.SpawnPayload.Count; i++)
            {
                var off = Vector2.Zero;
                if (component.SpawnSpread > 0f && i > 0)
                {
                    var ang = (i - 1) * MathF.Tau / Math.Max(1, component.SpawnPayload.Count - 1);
                    off = new Vector2(MathF.Cos(ang), MathF.Sin(ang)) * component.SpawnSpread;
                }
                Spawn(component.SpawnPayload[i], new MapCoordinates(dropCoords.Position + off, dropCoords.MapId));
            }
        }

        // Optional scatter-spawn helper.
        if (component.SpawnOnHit is { } spawnProto && component.SpawnCount > 0)
        {
            for (var i = 0; i < component.SpawnCount; i++)
            {
                var offset = new Vector2(
                    _random.NextFloat(-component.SpawnScatter, component.SpawnScatter),
                    _random.NextFloat(-component.SpawnScatter, component.SpawnScatter));
                Spawn(spawnProto, coordsConverted.Offset(offset));
            }
        }

        // Deploy a decoy emitter from a non-decoy warhead carrying a decoy payload.
        if (!IsDecoyWarhead(component) && component.DecoyProto is { } decoyProto)
        {
            var decoy = Spawn(decoyProto, coordsConverted);
            if (TryComp<StrategicDeployedEffectComponent>(decoy, out var deployed))
            {
                deployed.Lifetime = component.DecoyLifetime;
                deployed.DecoyChance = 0.75f;
                deployed.IsDecoy = true;
                deployed.Trap = component.Trap;
                deployed.TrapEmpRadius = component.EmpRadius > 0f ? component.EmpRadius : 10f;
                deployed.TrapEmpEnergy = component.EmpEnergy;
                deployed.TrapEmpDuration = component.EmpDuration;
                deployed.TrapRadiationIntensity = component.RadiationIntensity;
                deployed.TrapRadiationDuration = component.RadiationDuration;
                deployed.TrapJamRadius = component.JamRadius;
                deployed.TrapJamDuration = component.JamDuration;
                deployed.TrapAreaEffectProto = component.AreaEffectProto;
                deployed.TrapAreaEffectRadius = component.AreaEffectRadius;
                deployed.TrapAreaEffectDuration = component.AreaEffectDuration;
                deployed.Started = true;
                deployed.Expires = _timing.CurTime + TimeSpan.FromSeconds(deployed.Lifetime);
                deployed.NextPulse = _timing.CurTime;
            }
        }

        // Submunitions (guided/projectile fan).
        if (component.SubmunitionProto is { } subProto && component.SubmunitionCount > 0)
            SpawnSubmunitions(subProto, coords, component, shooter);

        // Open tiles around impact (bunker-busters / cluster munitions).
        if (component.TileOpenRadius > 0f)
            OpenTiles(coords, component.TileOpenRadius);

        // Periodic pulse damage (infrasound / vibration warheads).
        if (component.PulseDamageRadius > 0f && component.PulseDamage > 0f)
        {
            ApplyPulse(uid, component, Transform(uid));
            component.PulsesRemaining = Math.Max(0, component.PulseCount - 1);
            component.NextPulse = _timing.CurTime + TimeSpan.FromSeconds(MathF.Max(0.1f, component.PulseDamageInterval));
        }

        // Thermite / incendiary payload.
        if (component.IgniteRadius > 0f)
        {
            foreach (var ent in _lookup.GetEntitiesInRange<FlammableComponent>(coords, component.IgniteRadius))
            {
                if (ent.Owner == uid)
                    continue;
                _flammable.SetFireStacks(ent.Owner, MathF.Max(component.IgniteStacks, ent.Comp.FireStacks), ent.Comp, ignite: true);
            }
        }

        // Cryogenic payload.
        if (component.FreezeRadius > 0f)
        {
            foreach (var ent in _lookup.GetEntitiesInRange<TemperatureComponent>(coords, component.FreezeRadius))
            {
                _temperature.ForceChangeTemperature(ent.Owner, component.FreezeTemperature, ent.Comp);
                if (TryComp<DamageableComponent>(ent.Owner, out var dmg))
                    DamageEntity(ent.Owner, dmg, "Cold", 15f, shooter ?? uid, component.IgnoreShields);
            }
        }

        // Status effects (infrasound / terror etc.).
        if (!string.IsNullOrEmpty(component.StatusEffect) && component.StatusRadius > 0f)
        {
            foreach (var ent in _lookup.GetEntitiesInRange(coords, component.StatusRadius))
            {
                _status.TryAddStatusEffectDuration(ent, component.StatusEffect!, TimeSpan.FromSeconds(component.StatusDuration));
            }
        }

        // Stamina damage (infrasound).
        if (component.StaminaRadius > 0f && component.StaminaDamage > 0f)
        {
            foreach (var ent in _lookup.GetEntitiesInRange(coords, component.StaminaRadius))
                _stamina.TakeStaminaDamage(ent, component.StaminaDamage, source: shooter, visual: true);
        }

        // Radar / vision blinding.
        if (component.BlindRadius > 0f && component.BlindDuration > 0f)
        {
            foreach (var ent in _lookup.GetEntitiesInRange(coords, component.BlindRadius))
            {
                if (HasComp<BlindableComponent>(ent) && HasComp<Content.Shared.StatusEffect.StatusEffectsComponent>(ent))
                {
                    _oldStatus.TryAddStatusEffect<TemporaryBlindnessComponent>(ent, TemporaryBlindnessSystem.BlindingStatusEffect,
                        TimeSpan.FromSeconds(component.BlindDuration), true);
                }
            }

            // Blind radars and consoles in range.
            foreach (var console in _lookup.GetEntitiesInRange<KuvConsoleComponent>(coords, component.BlindRadius))
            {
                console.Comp.RadarBlindUntil = _timing.CurTime + TimeSpan.FromSeconds(component.BlindDuration);
            }
            foreach (var radar in _lookup.GetEntitiesInRange<KuvRadarInfraComponent>(coords, component.BlindRadius))
            {
                radar.Comp.BlindUntil = _timing.CurTime + TimeSpan.FromSeconds(component.BlindDuration);
            }
        }

        // Cryogenic kinetic priming: makes the next explosive/kinetic hit stronger.
        if (component.KineticFreezeBonus > 0f && gridUid is { } freezeGrid)
        {
            var freeze = EnsureComp<StrategicKineticFreezeComponent>(freezeGrid);
            freeze.Bonus = component.KineticFreezeBonus;
            freeze.Expires = _timing.CurTime + TimeSpan.FromSeconds(15);
        }

        // Repair block (acid / napalm gel).
        if (component.RepairBlockRadius > 0f && component.RepairBlockDuration > 0f)
        {
            foreach (var ent in _lookup.GetEntitiesInRange(coords, component.RepairBlockRadius))
            {
                if (!HasComp<RepairableComponent>(ent))
                    continue;

                var blocked = EnsureComp<RepairBlockedComponent>(ent);
                var until = _timing.CurTime + TimeSpan.FromSeconds(component.RepairBlockDuration);
                if (blocked.Expires < until)
                    blocked.Expires = until;
            }
        }
    }

    private void UnloadCrew(EntityUid uid, MapCoordinates drop)
    {
        if (!_container.TryGetContainer(uid, CrewContainerId, out var crew))
            return;

        foreach (var mob in crew.ContainedEntities.ToArray())
        {
            _container.Remove(mob, crew, force: true);
            _xform.SetMapCoordinates(mob, drop);
        }
    }

    private float StructMul(EntityUid target)
    {
        if (TryComp<StrategicEmbrittledComponent>(target, out var embrittled) && _timing.CurTime < embrittled.Until)
            return 1f + embrittled.Bonus;
        return 1f;
    }

    private void FireJet(MapCoordinates pos, Vector2 dir, StrategicProjectileComponent component, EntityUid ignore, EntityUid? shooter)
    {
        var hit = new HashSet<EntityUid>();
        var layers = 0;
        for (var s = -0.3f; s <= component.JetLength && layers < component.JetLayers; s += 0.7f)
        {
            var p = new MapCoordinates(pos.Position + dir * s, pos.MapId);
            foreach (var t in _lookup.GetEntitiesInRange<DamageableComponent>(p, 0.55f))
            {
                if (t.Owner == ignore || !hit.Add(t.Owner))
                    continue;

                var spec = new DamageSpecifier();
                if (HasComp<MobStateComponent>(t.Owner))
                {
                    if (_proto.TryIndex<Content.Shared.Damage.Prototypes.DamageTypePrototype>("Piercing", out var piercing))
                        spec = new DamageSpecifier(piercing, component.JetDamage * 0.2f);
                }
                else
                {
                    if (_proto.TryIndex<Content.Shared.Damage.Prototypes.DamageTypePrototype>("Structural", out var structural))
                        spec = new DamageSpecifier(structural, component.JetDamage * StructMul(t.Owner));
                    if (TryComp<PhysicsComponent>(t, out var pb) && pb.Hard)
                        layers++;
                }

                if (spec.GetTotal() > 0f)
                    _damageable.TryChangeDamage((t.Owner, t.Comp), spec, false, origin: shooter);
            }
        }
    }

    private void ApplyAreaDamage(MapCoordinates coords, StrategicProjectileComponent component, EntityUid uid, EntityUid? shooter, EntityUid? directTarget, float bonus = 1f)
    {
        foreach (var ent in _lookup.GetEntitiesInRange(coords, component.AreaDamageRadius))
        {
            if (ent == uid)
                continue;

            if (!TryComp<DamageableComponent>(ent, out var dmg))
                continue;

            var dist = Vector2.Distance(_xform.GetWorldPosition(ent), coords.Position);
            var falloff = component.AreaDamageRadius <= 0f ? 1f : Math.Clamp(1f - dist / component.AreaDamageRadius, 0.25f, 1f);

            if (component.AreaExplosiveDamage > 0f)
            {
                var amount = component.AreaExplosiveDamage * bonus * falloff;
                DamageEntity(ent, dmg, "Blunt", amount * 0.6f, shooter ?? uid, component.IgnoreShields);
                if (TryComp<DamageableComponent>(ent, out dmg))
                    DamageEntity(ent, dmg, "Heat", amount * 0.4f, shooter ?? uid, component.IgnoreShields);
            }

            if (component.AreaStructuralDamage > 0f)
            {
                if (TryComp<DamageableComponent>(ent, out dmg))
                    DamageEntity(ent, dmg, "Structural", component.AreaStructuralDamage * bonus * StructMul(ent) * (bonus > 1f ? 1f : 1f), shooter ?? uid, component.IgnoreShields);
            }
        }
    }

    private void DamageEntity(EntityUid target, DamageableComponent damageable, string type, float amount, EntityUid? origin, bool ignoreShields = false)
    {
        if (amount <= 0f)
            return;

        if (!_proto.TryIndex<Content.Shared.Damage.Prototypes.DamageTypePrototype>(type, out var damageType))
            return;

        // IgnoreShields warheads bypass armour / shield resistance modifiers.
        var spec = new DamageSpecifier(damageType, amount);
        _damageable.TryChangeDamage((target, damageable), spec, ignoreShields, origin: origin);
    }

    private void SpawnSubmunitions(EntProtoId proto, MapCoordinates coords, StrategicProjectileComponent component, EntityUid? shooter)
    {
        var coordsConverted = _xform.ToCoordinates(coords);
        var count = component.SubmunitionCount;
        var baseAngle = _random.NextAngle();

        for (var i = 0; i < count; i++)
        {
            var sub = Spawn(proto, coordsConverted);
            if (TryComp<ProjectileComponent>(sub, out var projectile) && shooter != null)
                projectile.Shooter = shooter;

            var fraction = (float) i / MathF.Max(1, count - 1);
            var angle = baseAngle + Angle.FromDegrees((fraction - 0.5f) * component.SubmunitionSpread + _random.NextFloat(-4f, 4f));
            var dir = angle.ToVec();

            if (TryComp<PhysicsComponent>(sub, out var body))
            {
                _physics.SetLinearVelocity(sub, dir * component.SubmunitionSpeed);
                _physics.SetBodyStatus(sub, body, BodyStatus.InAir);
            }
            _xform.SetWorldRotation(sub, angle);

            // Give each submunition a short lifetime so stray ones clean themselves up.
            if (!HasComp<TimedDespawnComponent>(sub))
                EnsureComp<TimedDespawnComponent>(sub).Lifetime = 12f;
        }
    }

    private void OpenTiles(MapCoordinates coords, float radius)
    {
        // Breach tiles with a concentrated structural explosion.
        if (radius <= 0f)
            return;

        _explosion.QueueExplosion(coords, "Default", radius * 8f, 8f, 40f, null, 1f, 30, true);
    }
}
