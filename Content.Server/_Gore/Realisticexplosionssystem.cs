using System.Numerics;
using Content.Server._Stains;
using Content.Shared._Funkystation.WallStains;
using Content.Shared._Gore;
using Content.Shared._Shitmed.Medical.Surgery.Wounds.Components;
using Content.Shared._Shitmed.Medical.Surgery.Wounds.Systems;
using Content.Shared._Stains;
using Content.Shared.Body.Components;
using Content.Shared.Body.Part;
using Content.Shared.Body.Systems;
using Content.Shared.Camera;
using Content.Shared.Chemistry.Components;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Gibbing.Events;
using Content.Shared.Gibbing.Systems;
using Content.Shared.Popups;
using Content.Shared.Stunnable;
using Content.Shared.Throwing;
using Robust.Server.GameObjects;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Events;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Player;
using Robust.Shared.Random;
using Content.Shared.GameTicking;
using Robust.Shared.Timing;

namespace Content.Server._Gore;

/// <summary>
/// Tracks an entity violently launched by a blast so slamming into walls or mobs deals secondary crush damage.
/// </summary>
[RegisterComponent]
public sealed partial class BlastThrownComponent : Component
{
    public float Power;
    public TimeSpan ExpiresAt;
    public bool HitWall;
    public bool HitMob;
    public bool IsHeavyProp;
}

/// <summary>
/// Raised by ExplosionSystem.QueueExplosion / TriggerExplosive to trigger realistic shockwave physics and flash.
/// </summary>
[ByRefEvent]
public readonly record struct RealisticBlastEvent(EntityCoordinates Origin, float TotalIntensity, float Slope, EntityUid? Source = null);

/// <summary>
/// Overhauls explosion physics, propagation, and optical/barotrauma realism:
/// - Instantaneous blinding flash & real-time shadow-casting light broadcast to clients
/// - Physical supersonic wavefront propagation (light arrives first, shockwave strikes with distance delay)
/// - Negative-pressure vacuum pullback phase for light loose debris
/// - Confined-space Mach reflection amplification in narrow corridors/rooms
/// - Material-aware occlusion (opaque solid walls vs glass/grilles/furniture)
/// - Secondary crush impacts against walls AND flying heavy props slamming into mobs
/// </summary>
public sealed partial class RealisticExplosionsSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedBodySystem _body = default!;
    [Dependency] private readonly SharedCameraRecoilSystem _recoil = default!;
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly DamageableSystem _damageable = default!;
    [Dependency] private readonly GibbingSystem _gibbing = default!;
    [Dependency] private readonly SharedPhysicsSystem _physics = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly SharedStunSystem _stun = default!;
    [Dependency] private readonly ThrowingSystem _throwing = default!;
    [Dependency] private readonly TransformSystem _transform = default!;
    [Dependency] private readonly WoundSystem _wounds = default!;
    [Dependency] private readonly StainSystem _stains = default!;

    private const float BlastRadiusMultiplier = 2.15f;
    private const float MinRadius = 5.5f;
    private const float MaxRadius = 24.0f;
    private const float ImpulseMultiplier = 4.6f;
    private const float DamageMultiplier = 3.8f;
    private const float ConfinementProbeDist = 4.5f;

    private static readonly Vector2[] ConfinementDirs =
    {
        new(1f, 0f),
        new(-1f, 0f),
        new(0f, 1f),
        new(0f, -1f),
        Vector2.Normalize(new Vector2(1f, 1f)),
        Vector2.Normalize(new Vector2(-1f, 1f)),
        Vector2.Normalize(new Vector2(1f, -1f)),
        Vector2.Normalize(new Vector2(-1f, -1f))
    };

    private static readonly SoundSpecifier WallSlamSound = new SoundPathSpecifier("/Audio/Effects/bodyfall1.ogg");
    private static readonly SoundSpecifier FleshTearSound = new SoundPathSpecifier("/Audio/Effects/Fluids/splat.ogg");

    private readonly List<PendingWaveHit> _pendingHits = new(128);
    private readonly List<PendingPullback> _pendingPullbacks = new(64);
    private readonly List<EntityUid> _expiredThrown = new(32);

    private readonly record struct PendingWaveHit(
        TimeSpan TriggerAt,
        EntityUid Target,
        EntityUid? Source,
        MapCoordinates Origin,
        Vector2 Direction,
        float Distance,
        float EffectiveFalloff,
        float EffectiveShock,
        float ThermalExposure,
        float PowerScale,
        float Confinement);

    private readonly record struct PendingPullback(
        TimeSpan TriggerAt,
        EntityUid Target,
        MapCoordinates Origin,
        float Strength);

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<RealisticBlastEvent>(OnManualBlast);
        SubscribeLocalEvent<BlastThrownComponent, StartCollideEvent>(OnBlastSlam);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestart);
    }

    private void OnRoundRestart(RoundRestartCleanupEvent ev)
    {
        _pendingHits.Clear();
        _pendingPullbacks.Clear();
        _expiredThrown.Clear();
    }

    private void OnManualBlast(ref RealisticBlastEvent args)
    {
        TriggerBlast(args.Origin, args.TotalIntensity, MathF.Max(args.Slope, 0.5f), args.Source);
    }

    public void TriggerBlast(EntityCoordinates origin, float totalIntensity, float slope, EntityUid? source = null)
    {
        if (totalIntensity <= 1f)
            return;

        var mapOrigin = _transform.ToMapCoordinates(origin);
        if (mapOrigin.MapId == MapId.Nullspace)
            return;

        var radius = Math.Clamp(MathF.Sqrt(totalIntensity / MathF.Max(slope, 0.5f)) * BlastRadiusMultiplier, MinRadius, MaxRadius);
        var powerScale = Math.Clamp(MathF.Sqrt(totalIntensity / 8f), 1.0f, 4.8f);

        // Measure room enclosure: tight corridors reflect the shockwave and amplify overpressure.
        var confinement = MeasureConfinement(mapOrigin, source);
        var confinedPower = powerScale * (1f + confinement * 0.42f);

        // Supersonic shockwave front speed in tiles/sec (stronger blasts travel faster).
        var waveSpeed = Math.Clamp(28f + powerScale * 4.5f, 30f, 48f);

        // Broadcast instant blinding flash, dynamic shadow light, and expanding visual shockwave to clients.
                var visualRadius = Math.Clamp(MathF.Sqrt(totalIntensity / MathF.Max(slope, 0.5f)) * 2.65f, MinRadius, 95.0f);
        var visualPower = Math.Clamp(MathF.Sqrt(totalIntensity / 8f), 1.0f, 12.0f);
        var visualWaveSpeed = Math.Clamp(28f + visualPower * 3.8f, 30f, 62f);

        var visualEv = new RealisticBlastVisualEvent(
            mapOrigin.Position,
            mapOrigin.MapId,
            visualPower,
            visualRadius,
            visualWaveSpeed,
            confinement);
        RaiseNetworkEvent(visualEv, Filter.BroadcastMap(mapOrigin.MapId));

        var targets = new List<EntityUid>(64);
        foreach (var ent in _lookup.GetEntitiesInRange(origin, radius))
        {
            if (ent == source || TerminatingOrDeleted(ent) || _containers.IsEntityInContainer(ent))
                continue;
            targets.Add(ent);
        }

        var now = _timing.CurTime;

        for (var i = 0; i < targets.Count; i++)
        {
            var target = targets[i];
            if (TerminatingOrDeleted(target) || _containers.IsEntityInContainer(target))
                continue;

            var targetMap = _transform.GetMapCoordinates(target);
            if (targetMap.MapId != mapOrigin.MapId)
                continue;

            var delta = targetMap.Position - mapOrigin.Position;
            var dist = delta.Length();
            if (dist > radius)
                continue;

            var dir = dist > 0.05f ? delta / dist : _random.NextAngle().ToVec();
            var falloff = Math.Clamp(1f - dist / (radius + 0.4f), 0.06f, 1f);
            var shock = falloff * falloff;

            var (blastOcclusion, thermalOcclusion) = ComputeOcclusion(mapOrigin, dir, dist, source, target);
            var effectiveShock = shock * blastOcclusion;
            var effectiveFalloff = falloff * blastOcclusion;
            var thermalExposure = falloff * falloff * falloff * thermalOcclusion;

            if (effectiveFalloff < 0.045f && thermalExposure < 0.04f)
                continue;

            // Point-blank zone (< 1.6 tiles) is struck immediately; outer zones wait for the physical Mach front.
            var delaySec = dist < 1.6f ? 0f : Math.Clamp((dist - 1.2f) / waveSpeed, 0f, 0.75f);
            var hit = new PendingWaveHit(
                now + TimeSpan.FromSeconds(delaySec),
                target,
                source,
                mapOrigin,
                dir,
                dist,
                effectiveFalloff,
                effectiveShock,
                thermalExposure,
                confinedPower,
                confinement);

            if (delaySec <= 0.015f)
            {
                ExecuteWaveHit(hit, now);
            }
            else
            {
                _pendingHits.Add(hit);
            }
        }
    }

    private void ExecuteWaveHit(in PendingWaveHit hit, TimeSpan now)
    {
        var target = hit.Target;
        if (TerminatingOrDeleted(target) || _containers.IsEntityInContainer(target))
            return;

        // 1) Mob effects: barotrauma, thermal flash burns, shrapnel, knockdown, launch, camera punch.
        if (HasComp<DamageableComponent>(target) && HasComp<BloodstreamComponent>(target))
        {
            ApplyMobBlast(
                target,
                hit.Origin,
                hit.Direction,
                hit.Distance,
                hit.EffectiveFalloff,
                hit.EffectiveShock,
                hit.ThermalExposure,
                hit.PowerScale,
                hit.Confinement,
                now);
            return;
        }

        // 2) Loose objects, furniture, crates, chairs, items: flung outward + delayed vacuum pullback.
        if (TryComp<PhysicsComponent>(target, out var phys) && phys.BodyType != BodyType.Static)
        {
            var mass = MathF.Max(phys.Mass, 0.4f);
            var massFactor = Math.Clamp(1.65f / MathF.Sqrt(mass), 0.32f, 2.3f);
            var throwSpeed = 12.8f * hit.EffectiveFalloff * hit.PowerScale * massFactor * ImpulseMultiplier * 0.55f;
            var throwDist = Math.Clamp(throwSpeed * 0.92f, 2.5f, 24f);
            var jitterDir = new Angle(_random.NextFloat(-0.24f, 0.24f)).RotateVec(hit.Direction);

            _throwing.TryThrow(target, jitterDir * throwDist, throwSpeed, hit.Source, pushbackRatio: 0f);
            _physics.SetAngularVelocity(target, _random.NextFloat(-20f, 20f) * hit.EffectiveFalloff);

            var thrown = EnsureComp<BlastThrownComponent>(target);
            thrown.Power = hit.EffectiveFalloff * hit.PowerScale;
            thrown.ExpiresAt = now + TimeSpan.FromSeconds(1.9);
            thrown.HitWall = false;
            thrown.HitMob = false;
            thrown.IsHeavyProp = mass >= 12f;

            // Negative-pressure vacuum pullback for light debris once the overpressure wave passes.
            if (mass < 16f && hit.Distance > 2.2f && hit.EffectiveFalloff > 0.14f)
            {
                var pullDelay = TimeSpan.FromSeconds(_random.NextFloat(0.36f, 0.54f));
                _pendingPullbacks.Add(new PendingPullback(
                    now + pullDelay,
                    target,
                    hit.Origin,
                    hit.EffectiveFalloff * hit.PowerScale * 0.35f));
            }
        }

        // 3) Structural blast damage (walls, doors, windows, tables, lockers).
        if (HasComp<DamageableComponent>(target) && hit.EffectiveShock > 0.06f)
        {
            var structDmg = new DamageSpecifier();
            var baseVal = (58f + 205f * hit.EffectiveShock) * hit.PowerScale;
            structDmg.DamageDict["Structural"] = baseVal;
            structDmg.DamageDict["Heat"] = baseVal * (0.22f + hit.ThermalExposure * 0.55f);
            _damageable.TryChangeDamage(target, structDmg, ignoreResistances: hit.Distance < 1.35f, origin: hit.Source);
        }
    }

    private void ApplyMobBlast(
        EntityUid mob,
        MapCoordinates origin,
        Vector2 dir,
        float dist,
        float falloff,
        float shock,
        float thermal,
        float powerScale,
        float confinement,
        TimeSpan now)
    {
        var coords = Transform(mob).Coordinates;

        // Sharp directional camera kick synchronized with shockwave arrival.
        var kickPower = Math.Clamp((falloff * 1.5f + confinement * 0.35f) * powerScale, 0.3f, 2.1f);
        _recoil.KickCamera(mob, dir * kickPower);

        // Physically separated blast damage components:
        // - Barotrauma (Blunt): driven by overpressure + room confinement
        // - Shrapnel (Piercing/Slash): high-velocity randomized fragments
        // - Thermal Flash (Heat): intense near fireball, strongly blocked by opaque cover
        var shrapnelVariance = _random.NextFloat(0.75f, 1.30f);
        var dmg = new DamageSpecifier();
        var blunt = (18f + 92f * shock) * powerScale * DamageMultiplier * 0.62f;
        var pierce = (10f + 54f * falloff) * powerScale * DamageMultiplier * 0.52f * shrapnelVariance;
        var slash = (7f + 38f * shock) * powerScale * DamageMultiplier * 0.44f * shrapnelVariance;
        var heat = (8f + 95f * thermal + 25f * shock) * powerScale * DamageMultiplier * 0.48f;

        dmg.DamageDict["Blunt"] = blunt;
        dmg.DamageDict["Piercing"] = pierce;
        dmg.DamageDict["Slash"] = slash;
        dmg.DamageDict["Heat"] = heat;

        _damageable.TryChangeDamage(mob, dmg, origin: null);

        // Knockdown + barotrauma concussion feedback.
        if (falloff > 0.20f)
        {
            var stunTime = TimeSpan.FromSeconds(Math.Clamp(2.2f + 6.5f * falloff * powerScale, 1.8f, 10.5f));
            _stun.TryKnockdown(mob, stunTime, refresh: true);

            if (falloff > 0.45f)
                _popup.PopupEntity("Вас оглушило ударной волной!", mob, mob, PopupType.LargeCaution);
        }

        // Launch the body violently outward and track secondary wall collisions.
        var throwSpeed = Math.Clamp(10.5f * falloff * powerScale * ImpulseMultiplier * 0.65f, 6.5f, 38f);
        var throwDist = Math.Clamp(throwSpeed * 0.85f, 3.0f, 18.5f);
        var scatterDir = new Angle(_random.NextFloat(-0.18f, 0.18f)).RotateVec(dir);

        _throwing.TryThrow(mob, scatterDir * throwDist, throwSpeed, pushbackRatio: 0f);

        var thrown = EnsureComp<BlastThrownComponent>(mob);
        thrown.Power = falloff * powerScale;
        thrown.ExpiresAt = now + TimeSpan.FromSeconds(2.1);
        thrown.HitWall = false;
        thrown.HitMob = false;
        thrown.IsHeavyProp = false;

        // Integration with existing GoreSystem & StainSystem.
        var burst = new GoreBurstEvent(mob);
        if (dist < 2.0f && powerScale >= 1.0f)
        {
            RaiseLocalEvent(ref burst);
            _audio.PlayPvs(FleshTearSound, coords, AudioParams.Default.WithPitchScale(_random.NextFloat(0.85f, 1.15f)));
            _stains.StainNearbySurfaces(coords, "Blood", 4.5f, 2.6f);

            if (powerScale >= 1.25f && _random.Prob(0.85f))
            {
                _gibbing.TryGibEntity(mob, mob, GibType.Gib, GibContentsOption.Drop, out _);
                return;
            }

            RipRandomLimbs(mob, _random.Next(3, 5), destroy: _random.Prob(0.65f));
        }
        else if (dist < 4.5f && falloff > 0.25f)
        {
            var limbCount = _random.Prob(0.6f) ? 3 : 2;
            RaiseLocalEvent(ref burst);
            _stains.StainNearbySurfaces(coords, "Blood", 2.8f, 1.9f);
            RipRandomLimbs(mob, limbCount, destroy: _random.Prob(0.4f));
        }
        else if (dist < 7.0f && falloff > 0.2f && _random.Prob(0.55f))
        {
            RaiseLocalEvent(ref burst);
            RipRandomLimbs(mob, 1, destroy: false);
        }
        else if (falloff > 0.25f)
        {
            _stains.Cover(mob, StainZone.Torso, "Blood", 4f * falloff);
            _stains.Cover(mob, StainZone.Head, "Blood", 2.5f * falloff);
        }
    }

    private void RipRandomLimbs(EntityUid mob, int count, bool destroy)
    {
        if (!TryComp<BodyComponent>(mob, out var body))
            return;

        EntityUid? chestUid = null;
        var candidates = new List<(EntityUid Parent, EntityUid Part)>();

        foreach (var (partId, partComp) in _body.GetBodyChildren(mob, body))
        {
            if (partComp.PartType == BodyPartType.Chest)
                chestUid = partId;
        }

        foreach (var (partId, partComp) in _body.GetBodyChildren(mob, body))
        {
            if (partComp.PartType is BodyPartType.Chest or BodyPartType.Groin)
                continue;
            if (!TryComp<WoundableComponent>(partId, out var woundable) || !woundable.CanRemove)
                continue;

            EntityUid parent = EntityUid.Invalid;
            if (TryComp<TransformComponent>(partId, out var xform) && xform.ParentUid.Valid && HasComp<BodyPartComponent>(xform.ParentUid))
                parent = xform.ParentUid;
            else if (chestUid is { } chest && chest != partId)
                parent = chest;

            if (parent.Valid)
                candidates.Add((parent, partId));
        }

        _random.Shuffle(candidates);

        var ripped = 0;
        foreach (var (parent, part) in candidates)
        {
            if (ripped >= count)
                break;

            if (TerminatingOrDeleted(part) || TerminatingOrDeleted(parent))
                continue;

            if (!HasComp<BodyPartComponent>(parent) || !TryComp<WoundableComponent>(part, out var wComp))
                continue;

            if (destroy)
                _wounds.DestroyWoundable(parent, part, wComp);
            else
                _wounds.AmputateWoundable(parent, part, wComp);

            ripped++;
        }
    }

    /// <summary>
    /// Probes 8 directions around the epicenter to detect tight corridors/rooms that reflect blast waves.
    /// </summary>
    private float MeasureConfinement(MapCoordinates origin, EntityUid? source)
    {
        var score = 0f;

        for (var i = 0; i < ConfinementDirs.Length; i++)
        {
            var ray = new CollisionRay(origin.Position, ConfinementDirs[i], (int) Content.Shared.Physics.CollisionGroup.Impassable);
            foreach (var hit in _physics.IntersectRay(origin.MapId, ray, ConfinementProbeDist, source, returnOnFirstHit: true))
            {
                if (TryComp<OccluderComponent>(hit.HitEntity, out var occ) && occ.Enabled)
                {
                    // Closer solid walls reflect more overpressure back into the room.
                    score += 1f - hit.Distance / ConfinementProbeDist;
                }
                break;
            }
        }

        return Math.Clamp(score / 4.5f, 0f, 1f);
    }

    /// <summary>
    /// Material-aware raycast occlusion:
    /// - Solid opaque walls absorb ~62% of shockwave and ~85% of thermal flash
    /// - Windows, grilles, and static furniture absorb ~22% of shockwave and ~15% of thermal flash
    /// </summary>
    private (float BlastFactor, float ThermalFactor) ComputeOcclusion(
        MapCoordinates origin,
        Vector2 dir,
        float dist,
        EntityUid? source,
        EntityUid target)
    {
        if (dist < 0.8f)
            return (1f, 1f);

        var ray = new CollisionRay(origin.Position, Vector2.Normalize(dir), (int) Content.Shared.Physics.CollisionGroup.Impassable);
        var hits = _physics.IntersectRay(origin.MapId, ray, dist - 0.1f, source, returnOnFirstHit: false);

        var blast = 1f;
        var thermal = 1f;

        foreach (var hit in hits)
        {
            if (hit.HitEntity == target || hit.HitEntity == source)
                continue;

            if (!TryComp<PhysicsComponent>(hit.HitEntity, out var phys) || phys.BodyType != BodyType.Static || !phys.Hard)
                continue;

            var isOpaqueWall = TryComp<OccluderComponent>(hit.HitEntity, out var occ) && occ.Enabled;
            if (isOpaqueWall)
            {
                blast *= 0.38f;
                thermal *= 0.15f;
            }
            else
            {
                blast *= 0.78f;
                thermal *= 0.85f;
            }

            if (blast < 0.08f)
                return (0.08f, thermal);
        }

        return (blast, thermal);
    }

    private void OnBlastSlam(Entity<BlastThrownComponent> ent, ref StartCollideEvent args)
    {
        var comp = ent.Comp;
        if (_timing.CurTime > comp.ExpiresAt)
        {
            RemComp<BlastThrownComponent>(ent);
            return;
        }

        var other = args.OtherEntity;
        var speed = args.OurBody.LinearVelocity.Length();
        if (speed < 3.5f)
            return;

        // Case A: Heavy blast-launched furniture/crate slams into a mob.
        if (comp.IsHeavyProp && !comp.HitMob && HasComp<BloodstreamComponent>(other) && HasComp<DamageableComponent>(other))
        {
            comp.HitMob = true;
            var propDmg = new DamageSpecifier();
            propDmg.DamageDict["Blunt"] = Math.Clamp(speed * 4.5f * MathF.Max(comp.Power, 0.8f), 14f, 95f);
            _damageable.TryChangeDamage(other, propDmg, origin: ent.Owner);
            _stun.TryKnockdown(other, TimeSpan.FromSeconds(Math.Clamp(speed * 0.22f, 1.2f, 4.0f)), refresh: true);
            _recoil.KickCamera(other, Vector2.Normalize(args.OurBody.LinearVelocity) * 0.9f);
            _audio.PlayPvs(WallSlamSound, Transform(other).Coordinates, AudioParams.Default.WithVolume(Math.Clamp(speed * 0.45f - 4f, -4f, 3f)));
            _popup.PopupEntity("Вас сбило летящим обломком!", other, other, PopupType.LargeCaution);
            return;
        }

        // Case B: Thrown mob or object slams violently into a solid static wall.
        if (comp.HitWall)
            return;

        if (!TryComp<PhysicsComponent>(other, out var otherPhys) || otherPhys.BodyType != BodyType.Static || !otherPhys.Hard)
            return;

        comp.HitWall = true;

        var coords = Transform(ent).Coordinates;
        _audio.PlayPvs(
            WallSlamSound,
            coords,
            AudioParams.Default
                .WithVolume(Math.Clamp(speed * 0.6f - 4f, -4f, 4.5f))
                .WithPitchScale(_random.NextFloat(0.88f, 1.12f)));

        if (HasComp<DamageableComponent>(ent))
        {
            var slamDmg = new DamageSpecifier();
            var blunt = Math.Clamp(speed * 8.2f * MathF.Max(comp.Power, 0.9f), 28f, 225f);
            slamDmg.DamageDict["Blunt"] = blunt;
            _damageable.TryChangeDamage(ent.Owner, slamDmg);

            if (HasComp<BloodstreamComponent>(ent))
            {
                _recoil.KickCamera(ent.Owner, -Vector2.Normalize(args.OurBody.LinearVelocity) * 1.25f);
                _stun.TryKnockdown(ent.Owner, TimeSpan.FromSeconds(Math.Clamp(speed * 0.35f, 1.5f, 5.2f)), refresh: true);
                var splash = new SplashOnWallEvent(Transform(other).Coordinates, new Solution("Blood", MathF.Min(speed * 0.85f, 6.5f)));
                RaiseLocalEvent(ref splash);
                _stains.StainNearbySurfaces(coords, "Blood", 2.2f, 0.95f);
                _popup.PopupEntity("Вас впечатало в стену!", ent.Owner, ent.Owner, PopupType.LargeCaution);
            }
        }

        RemComp<BlastThrownComponent>(ent);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;

        // 1. Dispatch propagating shockwave hits as the physical Mach front reaches each target.
        for (var i = _pendingHits.Count - 1; i >= 0; i--)
        {
            var hit = _pendingHits[i];
            if (now < hit.TriggerAt)
                continue;

            _pendingHits.RemoveAt(i);
            ExecuteWaveHit(hit, now);
        }

        // 2. Apply negative-pressure vacuum pullback to lightweight debris.
        for (var i = _pendingPullbacks.Count - 1; i >= 0; i--)
        {
            var pull = _pendingPullbacks[i];
            if (now < pull.TriggerAt)
                continue;

            _pendingPullbacks.RemoveAt(i);

            if (TerminatingOrDeleted(pull.Target) || _containers.IsEntityInContainer(pull.Target))
                continue;

            if (!TryComp<PhysicsComponent>(pull.Target, out var phys) || phys.BodyType == BodyType.Static)
                continue;

            var pos = _transform.GetMapCoordinates(pull.Target);
            if (pos.MapId != pull.Origin.MapId)
                continue;

            var toCenter = pull.Origin.Position - pos.Position;
            var dist = toCenter.Length();
            if (dist < 0.8f)
                continue;

            var pullDir = toCenter / dist;
            var pullImpulse = pullDir * Math.Clamp(pull.Strength * 4.2f, 1.2f, 7.5f) * MathF.Min(phys.Mass, 12f);
            _physics.ApplyLinearImpulse(pull.Target, pullImpulse, body: phys);
        }

        // 3. Clean up expired BlastThrownComponent without per-frame GC allocations.
        _expiredThrown.Clear();
        var query = EntityQueryEnumerator<BlastThrownComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (now > comp.ExpiresAt)
                _expiredThrown.Add(uid);
        }

        for (var i = 0; i < _expiredThrown.Count; i++)
            RemComp<BlastThrownComponent>(_expiredThrown[i]);
    }
}