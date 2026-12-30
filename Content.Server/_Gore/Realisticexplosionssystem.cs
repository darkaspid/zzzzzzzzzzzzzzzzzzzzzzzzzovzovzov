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
using Content.Shared.Explosion.Components;
using Content.Shared.Explosion.EntitySystems;
using Content.Shared.Gibbing.Events;
using Content.Shared.Gibbing.Systems;
using Content.Shared.Item;
using Content.Shared.Popups;
using Content.Shared.Stunnable;
using Content.Shared.Throwing;
using Robust.Server.GameObjects;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Collision.Shapes;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Events;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Gore;

/// <summary>
/// Tracks an entity violently launched by a blast so slamming into a wall deals extra crushing damage.
/// </summary>
[RegisterComponent]
public sealed partial class BlastThrownComponent : Component
{
    public float Power;
    public TimeSpan ExpiresAt;
    public bool HitWall;
}

/// <summary>
/// Raised by ExplosionSystem.QueueExplosion / TriggerExplosive to trigger realistic shockwave physics and gore.
/// </summary>
[ByRefEvent]
public readonly record struct RealisticBlastEvent(EntityCoordinates Origin, float TotalIntensity, float Slope, EntityUid? Source = null);

/// <summary>
/// Overhauls explosion physics and lethality:
/// - True radial shockwave throwing mobs, furniture, crates and items with inverse-distance falloff
/// - Raycast wall occlusion (walls absorb blast, close hits still hurt/slam)
/// - Secondary blunt/crush damage when thrown victims smash into walls
/// - Limb dismemberment / pulverization integrated with GoreSystem & StainSystem
/// - Heavy shrapnel, barotrauma, burns, knockdown and camera recoil
/// </summary>
public sealed partial class RealisticExplosionsSystem : EntitySystem
{
    [Dependency] IGameTiming _timing = default!;
    [Dependency] IRobustRandom _random = default!;
    [Dependency] EntityLookupSystem _lookup = default!;
    [Dependency] SharedAudioSystem _audio = default!;
    [Dependency] SharedBodySystem _body = default!;
    [Dependency] SharedCameraRecoilSystem _recoil = default!;
    [Dependency] SharedContainerSystem _containers = default!;
    [Dependency] DamageableSystem _damageable = default!;
    [Dependency] GibbingSystem _gibbing = default!;
    [Dependency] SharedPhysicsSystem _physics = default!;
    [Dependency] SharedPopupSystem _popup = default!;
    [Dependency] SharedStunSystem _stun = default!;
    [Dependency] ThrowingSystem _throwing = default!;
    [Dependency] TransformSystem _transform = default!;
    [Dependency] WoundSystem _wounds = default!;
    [Dependency] StainSystem _stains = default!;

    /// <summary>Global tuning multipliers.</summary>
    private const float BlastRadiusMultiplier = 2.1f;
    private const float MinRadius = 5.0f;
    private const float MaxRadius = 22.0f;
    private const float ImpulseMultiplier = 4.5f;
    private const float DamageMultiplier = 3.8f;

    private static readonly SoundSpecifier WallSlamSound = new SoundPathSpecifier("/Audio/Effects/bodyfall1.ogg");
    private static readonly SoundSpecifier FleshTearSound = new SoundPathSpecifier("/Audio/Effects/Fluids/splat.ogg");

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<RealisticBlastEvent>(OnManualBlast);
        SubscribeLocalEvent<BlastThrownComponent, StartCollideEvent>(OnBlastSlam);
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

        // Effective shockwave radius derived from intensity/slope.
        var radius = Math.Clamp(MathF.Sqrt(totalIntensity / MathF.Max(slope, 0.5f)) * BlastRadiusMultiplier, MinRadius, MaxRadius);
        var powerScale = Math.Clamp(MathF.Sqrt(totalIntensity / 8f), 1.0f, 4.5f);

        // Collect first so gibbing/dismemberment/component adds don't invalidate enumeration.
        var targets = new List<EntityUid>();
        foreach (var ent in _lookup.GetEntitiesInRange(origin, radius))
        {
            if (ent == source || TerminatingOrDeleted(ent) || _containers.IsEntityInContainer(ent))
                continue;
            targets.Add(ent);
        }

        var now = _timing.CurTime;

        foreach (var target in targets)
        {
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
            var falloff = Math.Clamp(1f - dist / (radius + 0.35f), 0.08f, 1f);
            // Steeper curve near epicenter (shockwaves decay rapidly with distance).
            var shock = falloff * falloff;

            // Check cover/wall occlusion between blast epicenter and target.
            var occlusion = ComputeOcclusion(mapOrigin, dir, dist, source, target);
            var effectiveShock = shock * occlusion;
            var effectiveFalloff = falloff * occlusion;

            if (effectiveFalloff < 0.05f)
                continue;

            // 1) Mob effects: brutal damage, dismemberment, knockdown, throw, camera shake.
            if (HasComp<DamageableComponent>(target) && HasComp<BloodstreamComponent>(target))
            {
                ApplyMobBlast(target, mapOrigin, dir, dist, effectiveFalloff, effectiveShock, powerScale, now);
                continue;
            }

            // 2) Non-mob loose objects, furniture, crates, chairs, items: fling outward like shrapnel.
            if (TryComp<PhysicsComponent>(target, out var phys) && phys.BodyType != BodyType.Static)
            {
                var massFactor = Math.Clamp(1.6f / MathF.Sqrt(MathF.Max(phys.Mass, 0.5f)), 0.35f, 2.2f);
                var throwSpeed = 12.5f * effectiveFalloff * powerScale * massFactor * ImpulseMultiplier * 0.55f;
                var throwDist = Math.Clamp(throwSpeed * 0.9f, 2.5f, 22f);
                var jitterDir = new Angle(_random.NextFloat(-0.22f, 0.22f)).RotateVec(dir);

                _throwing.TryThrow(target, jitterDir * throwDist, throwSpeed, source, pushbackRatio: 0f);
                _physics.SetAngularVelocity(target, _random.NextFloat(-18f, 18f) * effectiveFalloff);

                var thrown = EnsureComp<BlastThrownComponent>(target);
                thrown.Power = effectiveFalloff * powerScale;
                thrown.ExpiresAt = now + TimeSpan.FromSeconds(1.8);
                thrown.HitWall = false;
            }

            // 3) Structural blast damage (walls, doors, windows, tables, lockers).
            if (HasComp<DamageableComponent>(target) && effectiveShock > 0.08f)
            {
                var structDmg = new DamageSpecifier();
                var baseVal = (55f + 190f * effectiveShock) * powerScale;
                structDmg.DamageDict["Structural"] = baseVal;
                structDmg.DamageDict["Heat"] = baseVal * 0.25f;
                _damageable.TryChangeDamage(target, structDmg, ignoreResistances: dist < 1.25f, origin: source);
            }
        }
    }

    private void ApplyMobBlast(
        EntityUid mob,
        MapCoordinates origin,
        Vector2 dir,
        float dist,
        float falloff,
        float shock,
        float powerScale,
        TimeSpan now)
    {
        var coords = Transform(mob).Coordinates;

        // Violent camera shake scaled by proximity.
        _recoil.KickCamera(mob, dir * Math.Clamp(falloff * 1.4f * powerScale, 0.25f, 1.8f));

        // Realistic blast damage mix: barotrauma (Blunt), shrapnel (Piercing/Slash), flash/fire (Heat).
        var dmg = new DamageSpecifier();
        var blunt = (18f + 85f * shock) * powerScale * DamageMultiplier * 0.65f;
        var pierce = (12f + 55f * falloff) * powerScale * DamageMultiplier * 0.55f;
        var slash = (8f + 40f * shock) * powerScale * DamageMultiplier * 0.45f;
        var heat = (10f + 55f * shock) * powerScale * DamageMultiplier * 0.5f;

        dmg.DamageDict["Blunt"] = blunt;
        dmg.DamageDict["Piercing"] = pierce;
        dmg.DamageDict["Slash"] = slash;
        dmg.DamageDict["Heat"] = heat;

        _damageable.TryChangeDamage(mob, dmg, origin: null);

        // Knockdown + shockwave stagger.
        if (falloff > 0.22f)
        {
            var stunTime = TimeSpan.FromSeconds(Math.Clamp(2.5f + 6.5f * falloff * powerScale, 2f, 10f));
            _stun.TryKnockdown(mob, stunTime, refresh: true);
        }

        // Launch the body violently outward and track wall slams.
        var throwSpeed = Math.Clamp(10f * falloff * powerScale * ImpulseMultiplier * 0.65f, 6f, 38f);
        var throwDist = Math.Clamp(throwSpeed * 0.85f, 3.0f, 18f);
        var scatterDir = new Angle(_random.NextFloat(-0.18f, 0.18f)).RotateVec(dir);

        _throwing.TryThrow(mob, scatterDir * throwDist, throwSpeed, pushbackRatio: 0f);

        var thrown = EnsureComp<BlastThrownComponent>(mob);
        thrown.Power = falloff * powerScale;
        thrown.ExpiresAt = now + TimeSpan.FromSeconds(2.0);
        thrown.HitWall = false;

        // Gore, blood & dismemberment!
        var burst = new GoreBurstEvent(mob);
        if (dist < 2.0f && powerScale >= 1.0f)
        {
            // Point-blank: almost always gib or shred almost every limb.
            RaiseLocalEvent(ref burst);
            _audio.PlayPvs(FleshTearSound, coords);
            _stains.StainNearbySurfaces(coords, "Blood", 4.5f, 2.6f);

            if (powerScale >= 1.2f && _random.Prob(0.85f))
            {
                _gibbing.TryGibEntity(mob, mob, GibType.Gib, GibContentsOption.Drop, out _);
                return;
            }

            RipRandomLimbs(mob, _random.Next(3, 5), destroy: _random.Prob(0.65f));
        }
        else if (dist < 4.5f && falloff > 0.25f)
        {
            // Close range: violently rip off 2-3 limbs and send them flying with GoreSystem.
            var limbCount = _random.Prob(0.6f) ? 3 : 2;
            RaiseLocalEvent(ref burst);
            _stains.StainNearbySurfaces(coords, "Blood", 2.8f, 1.9f);
            RipRandomLimbs(mob, limbCount, destroy: _random.Prob(0.4f));
        }
        else if (dist < 7.0f && falloff > 0.2f && _random.Prob(0.55f))
        {
            // Mid range shrapnel: still a nasty chance to lose a limb.
            RaiseLocalEvent(ref burst);
            RipRandomLimbs(mob, 1, destroy: false);
        }
        else if (falloff > 0.25f)
        {
            // Shrapnel blood spray at medium range.
            _stains.Cover(mob, StainZone.Torso, "Blood", 4f * falloff);
            _stains.Cover(mob, StainZone.Head, "Blood", 2.5f * falloff);
        }
    }

    private void RipRandomLimbs(EntityUid mob, int count, bool destroy)
    {
        if (!TryComp<BodyComponent>(mob, out var body))
            return;

        var candidates = new List<(EntityUid Parent, EntityUid Part)>();
        foreach (var (partId, partComp) in _body.GetBodyChildren(mob, body))
        {
            if (partComp.PartType is BodyPartType.Chest or BodyPartType.Groin)
                continue;
            if (!TryComp<WoundableComponent>(partId, out var woundable) || !woundable.CanRemove)
                continue;
            if (!_containers.TryGetContainingContainer(mob, partId, out _))
            {
                if (TryComp<TransformComponent>(partId, out var xform) && xform.ParentUid.Valid && xform.ParentUid != mob)
                    candidates.Add((xform.ParentUid, partId));
                continue;
            }

            candidates.Add((mob, partId));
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
    /// Simple raycast occlusion check: solid walls reduce blast power behind cover.
    /// </summary>
    private float ComputeOcclusion(MapCoordinates origin, Vector2 dir, float dist, EntityUid? source, EntityUid target)
    {
        if (dist < 0.8f)
            return 1f;

        var ray = new CollisionRay(origin.Position, dir, (int) Content.Shared.Physics.CollisionGroup.Opaque);
        var hits = _physics.IntersectRay(origin.MapId, ray, dist - 0.1f, source, returnOnFirstHit: false);

        var factor = 1f;
        foreach (var hit in hits)
        {
            if (hit.HitEntity == target || hit.HitEntity == source)
                continue;

            if (!TryComp<PhysicsComponent>(hit.HitEntity, out var phys) || phys.BodyType != BodyType.Static || !phys.Hard)
                continue;

            // Each solid wall/barrier absorbs ~65% of the shockwave.
            factor *= 0.55f;
            if (factor < 0.1f)
                return 0.08f;
        }

        return factor;
    }

    private void OnBlastSlam(Entity<BlastThrownComponent> ent, ref StartCollideEvent args)
    {
        var comp = ent.Comp;
        if (comp.HitWall || _timing.CurTime > comp.ExpiresAt)
        {
            RemComp<BlastThrownComponent>(ent);
            return;
        }

        var other = args.OtherEntity;
        if (!TryComp<PhysicsComponent>(other, out var otherPhys) || otherPhys.BodyType != BodyType.Static || !otherPhys.Hard)
            return;

        var speed = args.OurBody.LinearVelocity.Length();
        if (speed < 3.5f)
            return;

        comp.HitWall = true;

        var coords = Transform(ent).Coordinates;
        _audio.PlayPvs(WallSlamSound, coords, AudioParams.Default.WithVolume(Math.Clamp(speed * 0.6f - 4f, -4f, 4f)));

        if (HasComp<DamageableComponent>(ent))
        {
            var slamDmg = new DamageSpecifier();
            var blunt = Math.Clamp(speed * 8.0f * MathF.Max(comp.Power, 0.9f), 28f, 220f);
            slamDmg.DamageDict["Blunt"] = blunt;
            _damageable.TryChangeDamage(ent.Owner, slamDmg);

            if (HasComp<BloodstreamComponent>(ent))
            {
                _recoil.KickCamera(ent.Owner, -Vector2.Normalize(args.OurBody.LinearVelocity) * 1.1f);
                _stun.TryKnockdown(ent.Owner, TimeSpan.FromSeconds(Math.Clamp(speed * 0.35f, 1.5f, 5f)), refresh: true);
                var splash = new SplashOnWallEvent(Transform(other).Coordinates, new Solution("Blood", MathF.Min(speed * 0.8f, 6f)));
                RaiseLocalEvent(ref splash);
                _stains.StainNearbySurfaces(coords, "Blood", 2.2f, 0.9f);
                _popup.PopupEntity("Вас впечатало в стену!", ent.Owner, ent.Owner, PopupType.LargeCaution);
            }
        }

        RemComp<BlastThrownComponent>(ent);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        var expired = new List<EntityUid>();
        var query = EntityQueryEnumerator<BlastThrownComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (now > comp.ExpiresAt)
                expired.Add(uid);
        }

        foreach (var uid in expired)
            RemComp<BlastThrownComponent>(uid);
    }
}