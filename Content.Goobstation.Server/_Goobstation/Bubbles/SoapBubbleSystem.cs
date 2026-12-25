using System.Numerics;
using Content.Server.Atmos.EntitySystems;
using Content.Shared._Goobstation.Bubbles;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Components;
using Content.Shared.Popups;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Events;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Goobstation.Bubbles;

public sealed partial class SoapBubbleSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private AtmosphereSystem _atmos = default!;

    private static readonly TimeSpan AirCheckInterval = TimeSpan.FromSeconds(0.5);

    // Deferred work: never spawn/delete bubbles while enumerating them.
    private readonly List<(EntityUid Uid, SoapBubbleComponent Comp)> _popQueue = new();
    private readonly List<(EntityUid Uid, SoapBubbleComponent Comp)> _glintQueue = new();
    private readonly HashSet<Entity<SoapBubbleComponent>> _nearby = new();

    public override void Initialize()
    {
        SubscribeLocalEvent<SoapBubbleComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<SoapBubbleComponent, StartCollideEvent>(OnStartCollide);
        SubscribeLocalEvent<SoapBubbleComponent, InteractHandEvent>(OnInteractHand);
        SubscribeLocalEvent<SoapBubbleComponent, DamageChangedEvent>(OnDamageChanged);
    }

    /// <summary>Spawns a bubble and launches it. Shared by wands and machines.</summary>
    public EntityUid SpawnBubble(EntProtoId proto, MapCoordinates pos, Vector2 velocity, EntityUid? owner = null)
    {
        var bubble = Spawn(proto, pos);
        if (TryComp<SoapBubbleComponent>(bubble, out var sb))
            sb.Owner = owner;
        _physics.SetLinearVelocity(bubble, velocity);
        return bubble;
    }

    private void OnMapInit(EntityUid uid, SoapBubbleComponent comp, ref MapInitEvent args)
    {
        var now = _timing.CurTime;
        comp.SpawnedAt = now;
        comp.ExpireAt = now + TimeSpan.FromSeconds(_random.NextFloat(comp.MinLifetime, comp.MaxLifetime));
        comp.NextDrift = now + TimeSpan.FromSeconds(_random.NextFloat(0.1f, 0.5f));
        comp.NextAirCheck = now + TimeSpan.FromSeconds(0.2);
        comp.NextGlint = now + TimeSpan.FromSeconds(_random.NextFloat(0.3f, comp.MaxGlintInterval));
        comp.WobblePhase = _random.NextFloat(0f, MathF.Tau);
        Dirty(uid, comp);
    }

    private void OnStartCollide(EntityUid uid, SoapBubbleComponent comp, ref StartCollideEvent args)
    {
        var other = args.OtherEntity;
        if (HasComp<SoapBubbleComponent>(other))
            return;

        // The blower's own body must not instantly pop the stream.
        if (other == comp.Owner && _timing.CurTime < comp.SpawnedAt + TimeSpan.FromSeconds(comp.OwnerGrace))
            return;

        Pop(uid, comp, other);
    }

    private void OnInteractHand(EntityUid uid, SoapBubbleComponent comp, InteractHandEvent args)
    {
        if (args.Handled)
            return;

        Pop(uid, comp, args.User);
        args.Handled = true;
    }

    private void OnDamageChanged(EntityUid uid, SoapBubbleComponent comp, DamageChangedEvent args)
    {
        if (args.DamageIncreased)
            Pop(uid, comp);
    }

    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<SoapBubbleComponent, PhysicsComponent>();
        while (query.MoveNext(out var uid, out var bubble, out var phys))
        {
            if (bubble.Popped)
                continue;

            if (now >= bubble.ExpireAt)
            {
                _popQueue.Add((uid, bubble));
                continue;
            }

            if (now >= bubble.NextAirCheck)
            {
                bubble.NextAirCheck = now + AirCheckInterval;
                if (!IsAirSafe(uid, bubble))
                {
                    _popQueue.Add((uid, bubble));
                    continue;
                }
            }

            if (now >= bubble.NextDrift)
            {
                bubble.NextDrift = now + TimeSpan.FromSeconds(_random.NextFloat(0.35f, 0.9f));

                // Lazy random air currents; only while slow, so a strong draught (MovedByPressure) is not fought.
                if (phys.LinearVelocity.Length() < bubble.DriftSpeed)
                {
                    var nudge = new Vector2(_random.NextFloat(-1f, 1f), _random.NextFloat(-1f, 1f)) * bubble.DriftImpulse;
                    _physics.SetLinearVelocity(uid, phys.LinearVelocity + nudge, body: phys);
                }
            }

            if (bubble.GlintEffect != null && now >= bubble.NextGlint)
            {
                bubble.NextGlint = now + TimeSpan.FromSeconds(_random.NextFloat(bubble.MinGlintInterval, bubble.MaxGlintInterval));
                _glintQueue.Add((uid, bubble));
            }
        }

        foreach (var (uid, bubble) in _glintQueue)
        {
            if (TerminatingOrDeleted(uid) || bubble.GlintEffect is not { } glint)
                continue;

            var offset = new Vector2(_random.NextFloat(-0.14f, 0.14f), _random.NextFloat(-0.14f, 0.14f));
            Spawn(glint, Transform(uid).Coordinates.Offset(offset));
        }
        _glintQueue.Clear();

        foreach (var (uid, bubble) in _popQueue)
            Pop(uid, bubble);
        _popQueue.Clear();
    }

    private bool IsAirSafe(EntityUid uid, SoapBubbleComponent bubble)
    {
        var mixture = _atmos.GetContainingMixture(uid);
        if (mixture == null)
            return false; // open space: the film boils away

        return mixture.Pressure >= bubble.MinPressure && mixture.Temperature <= bubble.MaxTemperature;
    }

    public void Pop(EntityUid uid, SoapBubbleComponent? bubble = null, EntityUid? popper = null)
    {
        if (!Resolve(uid, ref bubble, false) || bubble.Popped || TerminatingOrDeleted(uid))
            return;

        bubble.Popped = true;

        var now = _timing.CurTime;
        var coords = Transform(uid).Coordinates;
        var mapPos = _transform.GetMapCoordinates(uid);

        Spawn(bubble.PopEffect, coords);
        _audio.PlayPvs(bubble.PopSound, coords);

        // Burst on a creature: a little flavour.
        if (popper is { } mob && HasComp<MobStateComponent>(mob) && _random.Prob(bubble.SplashChance))
            _popup.PopupEntity(Loc.GetString($"bubble-pop-face-{_random.Next(1, 4)}"), mob, mob);

        // Daughter bubbles scatter out of the burst.
        if (bubble.ReleaseProto is { } release && bubble.MaxReleased > 0)
        {
            var count = _random.Next(bubble.MinReleased, bubble.MaxReleased + 1);
            for (var i = 0; i < count; i++)
            {
                var angle = _random.NextAngle();
                var dir = angle.ToVec();
                var pos = new MapCoordinates(mapPos.Position + dir * 0.15f, mapPos.MapId);
                SpawnBubble(release, pos, dir * bubble.ReleaseSpeed * _random.NextFloat(0.6f, 1.3f), popper ?? bubble.Owner);
            }
        }

        // Chain reaction: shock of the burst pops neighbours a moment later -> a rippling wave.
        if (bubble.ChainChance > 0f)
        {
            _nearby.Clear();
            _lookup.GetEntitiesInRange(mapPos, bubble.ChainRadius, _nearby);
            foreach (var other in _nearby)
            {
                if (other.Owner == uid || other.Comp.Popped || !_random.Prob(bubble.ChainChance))
                    continue;

                var at = now + TimeSpan.FromSeconds(_random.NextFloat(0.06f, 0.22f));
                if (at < other.Comp.ExpireAt)
                    other.Comp.ExpireAt = at;
            }
            _nearby.Clear();
        }

        QueueDel(uid);
    }
}
