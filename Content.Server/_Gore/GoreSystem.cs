using System.Numerics;
using Content.Server._Stains;
using Content.Shared._Funkystation.WallStains;
using Content.Shared._Gore;
using Content.Shared._Stains;
using Content.Shared.Body.Components;
using Content.Shared.Body.Organ;
using Content.Shared.Body.Part;
using Content.Shared.Camera;
using Content.Shared.Chemistry.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Fluids;
using Content.Shared.Popups;
using Robust.Server.GameObjects;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Gore;

/// <summary>Remembers the last blow, so that limbs fly away from whoever cut them off.</summary>
[RegisterComponent]
public sealed partial class GoreImpactComponent : Component
{
    public Vector2 Direction;
    public float Force;
    public TimeSpan Time;
}

/// <summary>Server side of a flight that the client does not need to know about.</summary>
[RegisterComponent]
public sealed partial class GoreBodyComponent : Component
{
    public GoreKind Kind;
    public EntityUid? Source;
    public Vector2 Velocity;
    public float BloodLeft;
    public string Blood = "Blood";
    public Color Color = Color.FromHex("#800000");
    public TimeSpan NextTrail;
    public TimeSpan Expires;
    public readonly HashSet<EntityUid> Hit = new();
}

public enum GoreKind : byte { Head, Arm, Leg, Small, Organ, Other }

public sealed partial class GoreSystem : EntitySystem
{
    [Dependency] IGameTiming _timing = default!;
    [Dependency] IPrototypeManager _proto = default!;
    [Dependency] IRobustRandom _random = default!;
    [Dependency] EntityLookupSystem _lookup = default!;
    [Dependency] SharedAudioSystem _audio = default!;
    [Dependency] SharedCameraRecoilSystem _recoil = default!;
    [Dependency] SharedContainerSystem _containers = default!;
    [Dependency] SharedPhysicsSystem _physics = default!;
    [Dependency] SharedPopupSystem _popup = default!;
    [Dependency] SharedPuddleSystem _puddle = default!;
    [Dependency] TransformSystem _transform = default!;
    [Dependency] StainSystem _stains = default!;

    /// <summary>
    /// Speed (tiles/s), vertical speed, restitution, spin (rad/s), ground friction, blood trail.
    /// High blood reserves so limbs keep painting the floor, walls and furniture across bounces.
    /// </summary>
    private readonly record struct Profile(float Speed, float Lift, float Bounce, float Spin, float Friction, float Blood);

    private static readonly Dictionary<GoreKind, Profile> Profiles = new()
    {
        { GoreKind.Head, new(5.4f, 4.1f, 0.44f, 12f, 1.8f, 18f) },
        { GoreKind.Arm, new(4.8f, 3.6f, 0.30f, 16f, 4.2f, 15f) },
        { GoreKind.Leg, new(3.6f, 2.7f, 0.22f, 9f, 5.2f, 20f) },
        { GoreKind.Small, new(6.0f, 3.9f, 0.36f, 20f, 4.2f, 10f) },
        { GoreKind.Organ, new(4.0f, 3.2f, 0.12f, 7f, 9.5f, 12f) },
        { GoreKind.Other, new(3.8f, 2.8f, 0.22f, 9f, 5.2f, 0f) },
    };

    private static readonly SoundSpecifier Thud = new SoundPathSpecifier("/Audio/Effects/bodyfall1.ogg");
    private static readonly SoundSpecifier Wet = new SoundPathSpecifier("/Audio/Effects/Fluids/splat.ogg");

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<StainTargetComponent, BeforeDamageChangedEvent>(OnBeforeDamage);
        SubscribeLocalEvent<GoreLaunchEvent>(OnLaunch);
        SubscribeLocalEvent<GoreBurstEvent>(OnBurst);
    }

    private void OnBeforeDamage(Entity<StainTargetComponent> ent, ref BeforeDamageChangedEvent args)
    {
        var force = args.Damage.GetTotal().Float();
        if (force < 3f)
            return;

        var impact = EnsureComp<GoreImpactComponent>(ent);
        impact.Force = force;
        impact.Time = _timing.CurTime;
        impact.Direction = Vector2.Zero;

        if (args.Origin is not { } origin || origin == ent.Owner || TerminatingOrDeleted(origin))
            return;

        var from = _transform.GetMapCoordinates(origin);
        var to = _transform.GetMapCoordinates(ent.Owner);
        var delta = to.Position - from.Position;
        if (from.MapId == to.MapId && delta.LengthSquared() > 0.01f)
            impact.Direction = Vector2.Normalize(delta);
    }

    private (string Reagent, Color Color) GetBloodInfo(EntityUid? entity)
    {
        var reagentId = "Blood";
        var color = Color.FromHex("#800000");

        if (entity is { } bleeder && !TerminatingOrDeleted(bleeder)
            && TryComp<BloodstreamComponent>(bleeder, out var blood))
        {
            foreach (var quantity in blood.BloodReferenceSolution.Contents)
            {
                reagentId = quantity.Reagent.Prototype;
                break;
            }
        }

        if (_proto.TryIndex<Content.Shared.Chemistry.Reagent.ReagentPrototype>(reagentId, out var reagent))
            color = reagent.SubstanceColor;

        return (reagentId, color);
    }

    private void OnLaunch(ref GoreLaunchEvent args)
    {
        var piece = args.Piece;
        if (TerminatingOrDeleted(piece) || _containers.IsEntityInContainer(piece)
            || !TryComp<PhysicsComponent>(piece, out var body) || body.BodyType == BodyType.Static)
            return;

        args.Handled = true;

        var kind = Classify(piece);
        var profile = Profiles[kind];
        var source = args.Body;
        var direction = args.Direction;
        var force = 20f;
        var inherited = Vector2.Zero;

        if (source is { } victim && !TerminatingOrDeleted(victim))
        {
            if (TryComp<GoreImpactComponent>(victim, out var impact)
                && _timing.CurTime - impact.Time < TimeSpan.FromSeconds(1))
            {
                if (impact.Direction.LengthSquared() > 0.01f)
                    direction = impact.Direction;
                force = impact.Force;
            }

            // A running body keeps throwing its pieces forward.
            if (TryComp<PhysicsComponent>(victim, out var victimBody))
                inherited = victimBody.LinearVelocity;
        }

        // Wider cone so limbs don't all fly down a single laser line.
        var angle = direction.LengthSquared() > 0.01f
            ? new Angle(MathF.Atan2(direction.Y, direction.X) + _random.NextFloat(-0.85f, 0.85f))
            : _random.NextAngle();
        var heading = angle.ToVec();
        var power = Math.Clamp(0.65f + force / 65f, 0.7f, 1.45f);
        var velocity = heading * profile.Speed * power * _random.NextFloat(0.65f, 1.15f) + inherited * 0.75f;

        var (bloodId, bloodColor) = GetBloodInfo(source);

        var gore = EnsureComp<GoreBodyComponent>(piece);
        gore.Kind = kind;
        gore.Source = source;
        gore.Velocity = velocity;
        gore.BloodLeft = profile.Blood;
        gore.Blood = bloodId;
        gore.Color = bloodColor;
        gore.NextTrail = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(0.03f, 0.08f));
        gore.Expires = _timing.CurTime + TimeSpan.FromSeconds(15); // safety stop for flight simulation only (never deletes the piece)
        gore.Hit.Clear();

        var flight = EnsureComp<GoreFlightComponent>(piece);
        flight.ArcStart = _timing.CurTime;
        flight.ArcHeight = kind == GoreKind.Head ? 0.75f : kind == GoreKind.Leg ? 0.2f : 0.48f;
        flight.ArcVelocity = profile.Lift * power * _random.NextFloat(0.75f, 1.2f);
        flight.Bounces = 0;
        Dirty(piece, flight);

        _physics.SetBodyStatus(piece, body, BodyStatus.InAir);
        _physics.SetLinearVelocity(piece, velocity);
        _physics.SetAngularVelocity(piece, profile.Spin * _random.NextFloat(0.6f, 1.25f) * (_random.Prob(0.5f) ? 1 : -1));

        if (gore.BloodLeft <= 0f)
            return;

        var coords = Transform(piece).Coordinates;
        Spray(coords, heading, gore.Color, 85, 4.2f * power, 0.8f);
        _stains.StainNearbySurfaces(coords, gore.Blood, 1.8f, 1.4f);
        _audio.PlayPvs(Wet, coords);

        if (source is not { } stump || TerminatingOrDeleted(stump) || kind == GoreKind.Organ)
            return;

        // Heavy arterial spurts from the stump and a jolt for the owner.
        Spray(Transform(stump).Coordinates, heading, gore.Color, 24, 3.3f, 0.75f, stump, 12);
        _recoil.KickCamera(stump, -heading * 0.6f);
    }

    private void OnBurst(ref GoreBurstEvent args)
    {
        var (bloodId, color) = GetBloodInfo(args.Body);
        var coords = Transform(args.Body).Coordinates;
        Spray(coords, Vector2.Zero, color, 220, 4.8f, 0.85f);
        Spray(coords, Vector2.Zero, color, 28, 3.2f, 0.75f, args.Body, 10);
        _stains.StainNearbySurfaces(coords, bloodId, 3.2f, 1.9f);
        _audio.PlayPvs(Wet, coords);
    }

    private void Spray(EntityCoordinates coords, Vector2 direction, Color color, int count, float force,
        float height, EntityUid? follow = null, int pulses = 0)
    {
        RaiseNetworkEvent(new GoreSprayEvent
        {
            Origin = GetNetCoordinates(coords),
            Direction = direction,
            Color = color,
            Count = count,
            Force = force,
            Height = height,
            Follow = GetNetEntity(follow),
            Pulses = pulses,
        }, Filter.Pvs(coords, entityMan: EntityManager));
    }

    private GoreKind Classify(EntityUid piece)
    {
        if (HasComp<OrganComponent>(piece))
            return GoreKind.Organ;

        if (!TryComp<BodyPartComponent>(piece, out var part))
            return GoreKind.Other;

        return part.PartType switch
        {
            BodyPartType.Head => GoreKind.Head,
            BodyPartType.Arm => GoreKind.Arm,
            BodyPartType.Leg or BodyPartType.Chest or BodyPartType.Groin => GoreKind.Leg,
            _ => GoreKind.Small,
        };
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var flying = new List<Entity<GoreBodyComponent, GoreFlightComponent, PhysicsComponent>>();
        var query = EntityQueryEnumerator<GoreBodyComponent, GoreFlightComponent, PhysicsComponent>();
        while (query.MoveNext(out var uid, out var gore, out var flight, out var body))
            flying.Add((uid, gore, flight, body));

        foreach (var (uid, gore, flight, body) in flying)
        {
            if (TerminatingOrDeleted(uid))
                continue;

            // Somebody caught it or shoved it into a bag, or simulation safety timeout expired.
            if (_containers.IsEntityInContainer(uid) || _timing.CurTime > gore.Expires)
            {
                Stop(uid, body);
                continue;
            }

            Simulate((uid, gore, flight, body), frameTime);
        }
    }

    private void Simulate(Entity<GoreBodyComponent, GoreFlightComponent, PhysicsComponent> ent, float frameTime)
    {
        var (uid, gore, flight, body) = ent;
        var profile = Profiles[gore.Kind];
        var velocity = body.LinearVelocity;
        var previous = gore.Velocity;

        // Physics kills the velocity on impact; if that happened abruptly we hit something solid.
        var wallX = MathF.Abs(previous.X) > 1.2f && velocity.X * MathF.Sign(previous.X) < MathF.Abs(previous.X) * 0.45f;
        var wallY = MathF.Abs(previous.Y) > 1.2f && velocity.Y * MathF.Sign(previous.Y) < MathF.Abs(previous.Y) * 0.45f;
        if (wallX || wallY)
        {
            velocity = new Vector2(wallX ? -previous.X * 0.35f : velocity.X, wallY ? -previous.Y * 0.35f : velocity.Y);
            HitWall(uid, gore, previous);
        }

        var height = flight.HeightAt(_timing.CurTime);
        var elapsed = (float) (_timing.CurTime - flight.ArcStart).TotalSeconds;
        var grounded = flight.ArcVelocity == 0f && flight.ArcHeight == 0f;

        if (!grounded && height <= 0f && elapsed > 0.05f)
        {
            var impact = MathF.Abs(flight.ArcVelocity - GoreFlightComponent.Gravity * elapsed);
            var rebound = impact * profile.Bounce;
            grounded = rebound < 0.8f;

            flight.ArcStart = _timing.CurTime;
            flight.ArcHeight = 0f;
            flight.ArcVelocity = grounded ? 0f : rebound;
            flight.Bounces++;
            Dirty(uid, flight);

            velocity *= gore.Kind == GoreKind.Organ ? 0.3f : 0.65f;
            // Uneven shapes kick sideways and change their spin on every bounce.
            velocity = new Angle(_random.NextFloat(-0.35f, 0.35f)).RotateVec(velocity);
            _physics.SetAngularVelocity(uid, _random.NextFloat(-profile.Spin, profile.Spin) * profile.Bounce);
            Land(uid, gore, impact);
        }

        if (grounded)
        {
            velocity *= MathF.Exp(-profile.Friction * frameTime);

            // A rolling head turns as fast as it travels, everything else just stops spinning.
            var spin = gore.Kind == GoreKind.Head
                ? velocity.Length() * 3.0f * (velocity.X >= 0 ? -1 : 1)
                : velocity.Length();
            _physics.SetAngularVelocity(uid, spin);

            if (velocity.Length() < 0.25f)
            {
                Stop(uid, body);
                return;
            }
        }

        gore.Velocity = velocity;
        _physics.SetBodyStatus(uid, body, BodyStatus.InAir); // friction is handled here
        _physics.SetLinearVelocity(uid, velocity);

        Trail(uid, gore, height);
        HitMobs(uid, gore, height);
    }

    private void Land(EntityUid uid, GoreBodyComponent gore, float impact)
    {
        var coords = Transform(uid).Coordinates;
        var volume = Math.Clamp(impact * 1.6f - 8f, -12f, 2f);
        var heavy = gore.Kind is GoreKind.Head or GoreKind.Leg or GoreKind.Arm;
        _audio.PlayPvs(heavy ? Thud : Wet, coords, AudioParams.Default.WithVolume(volume).WithVariation(0.15f));

        if (gore.BloodLeft <= 0f)
            return;

        Spray(coords, gore.Velocity * 0.15f, gore.Color, (int) Math.Clamp(impact * 10f, 18f, 65f), impact * 0.5f, 0.06f);
        _stains.StainNearbySurfaces(coords, gore.Blood, MathF.Min(impact * 0.35f, 1.5f), 0.9f);
        Spill(coords, gore, MathF.Min(impact * 0.35f, 2f));
    }

    private void HitWall(EntityUid uid, GoreBodyComponent gore, Vector2 velocity)
    {
        var coords = Transform(uid).Coordinates;
        var speed = velocity.Length();
        _audio.PlayPvs(Thud, coords, AudioParams.Default.WithVolume(Math.Clamp(speed - 6f, -8f, 3f)));

        if (gore.BloodLeft <= 0f)
            return;

        var amount = MathF.Min(speed * 0.35f, gore.BloodLeft);
        gore.BloodLeft -= amount;

        var wall = coords.Offset(Vector2.Normalize(velocity) * 0.45f);
        var splash = new SplashOnWallEvent(wall, new Solution(gore.Blood, amount));
        RaiseLocalEvent(ref splash);

        // Patchy splatter on the wall/door/table/furniture directly at impact.
        _stains.StainNearbySurfaces(wall, gore.Blood, MathF.Min(speed * 0.45f, 2.5f), 0.75f);
        Spray(coords, -velocity * 0.2f, gore.Color, 70, speed * 0.45f, 0.5f);
    }

    private void Spill(EntityCoordinates coords, GoreBodyComponent gore, float amount)
    {
        amount = MathF.Min(amount, gore.BloodLeft);
        if (amount < 0.1f)
            return;

        gore.BloodLeft -= amount;
        _puddle.TrySpillAt(coords, new Solution(gore.Blood, amount), out _, false);
    }

    /// <summary>Irregular drips in the air and messy smears while sliding (no dotted-line rhythm).</summary>
    private void Trail(EntityUid uid, GoreBodyComponent gore, float height)
    {
        if (gore.BloodLeft <= 0f || _timing.CurTime < gore.NextTrail || gore.Velocity.Length() < 0.8f)
            return;

        gore.NextTrail = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(0.04f, 0.11f));
        var coords = Transform(uid).Coordinates;
        var count = _random.Next(4, 15);
        Spray(coords, gore.Velocity * 0.12f, gore.Color, count, _random.NextFloat(0.8f, 1.8f), height);
        Spill(coords, gore, 0.25f);
    }

    private void HitMobs(EntityUid uid, GoreBodyComponent gore, float height)
    {
        var speed = gore.Velocity.Length();
        if (height > 1.1f || speed < 3f || gore.Kind == GoreKind.Other)
            return;

        foreach (var mob in _lookup.GetEntitiesInRange<StainTargetComponent>(Transform(uid).Coordinates, 0.4f))
        {
            if (mob.Owner == gore.Source || !gore.Hit.Add(mob))
                continue;

            var zone = height > 0.7f ? StainZone.Head : height > 0.3f ? StainZone.Torso : StainZone.Legs;
            _stains.Cover(mob, zone, gore.Blood, speed * 0.6f);
            _recoil.KickCamera(mob, Vector2.Normalize(gore.Velocity) * 0.5f);
            _popup.PopupEntity(Loc.GetString("gore-popup-hit", ("piece", uid)), mob, mob, PopupType.MediumCaution);
            _audio.PlayPvs(Wet, mob);

            gore.Velocity *= 0.55f;
            _physics.SetLinearVelocity(uid, gore.Velocity);
        }
    }

    private void Stop(EntityUid uid, PhysicsComponent body)
    {
        if (!_containers.IsEntityInContainer(uid))
        {
            _physics.SetLinearVelocity(uid, Vector2.Zero);
            _physics.SetAngularVelocity(uid, 0f);
            _physics.SetBodyStatus(uid, body, BodyStatus.OnGround);
        }

        RemComp<GoreFlightComponent>(uid);
        RemComp<GoreBodyComponent>(uid);
    }
}