using System.Numerics;
using Content.Shared._Goobstation.PhaseBlade;
using Content.Shared.Actions;
using Content.Shared.CombatMode;
using Content.Shared.Damage.Systems;
using Content.Shared.Hands;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Item.ItemToggle;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Popups;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Melee.Events;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Goobstation.PhaseBlade;

public sealed partial class PhaseBladeSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly SharedActionsSystem _actions = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedCombatModeSystem _combat = default!;
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly DamageableSystem _damageable = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly SharedMeleeWeaponSystem _melee = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly PullingSystem _pulling = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly ItemToggleSystem _toggle = default!;

    private const string ContainerId = "phaseblade";
    private bool _sideFlip;

    private readonly record struct Echo(TimeSpan At, MapCoordinates Pos, EntityUid Owner, EntityUid Blade);
    private readonly List<Echo> _echoes = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PhaseBladeComponent, GetItemActionsEvent>(OnGetActions);
        SubscribeLocalEvent<PhaseBladeComponent, MeleeHitEvent>(OnMeleeHit);
        SubscribeLocalEvent<PhaseBladeComponent, PhaseBladeBlinkEvent>(OnBlink);
        SubscribeLocalEvent<PhaseBladeComponent, PhaseBladeThrowEvent>(OnThrow);
        SubscribeLocalEvent<PhaseBladeComponent, PhaseBladeSpiralEvent>(OnSpiral);
        SubscribeLocalEvent<PhaseBladeFlightComponent, EntityTerminatingEvent>(OnFlightTerminating);
        SubscribeLocalEvent<PhaseMarkComponent, ComponentShutdown>(OnMarkShutdown);
        SubscribeLocalEvent<MobStateChangedEvent>(OnMobStateChanged);
    }

    #region Предмет

    private void OnGetActions(Entity<PhaseBladeComponent> ent, ref GetItemActionsEvent args)
    {
        if (!args.InHands)
            return;

        args.AddAction(ref ent.Comp.BlinkAction, ent.Comp.BlinkActionId);
        args.AddAction(ref ent.Comp.ThrowAction, ent.Comp.ThrowActionId);
        args.AddAction(ref ent.Comp.SpiralAction, ent.Comp.SpiralActionId);
    }

    private void OnMeleeHit(Entity<PhaseBladeComponent> ent, ref MeleeHitEvent args)
    {
        if (!args.IsHit)
            return;

        foreach (var hit in args.HitEntities)
        {
            if (TryComp<MobStateComponent>(hit, out var mob) && mob.CurrentState != MobState.Dead)
                MarkHit(ent.Comp, hit);
        }
    }

    private void MarkHit(PhaseBladeComponent blade, EntityUid target)
    {
        blade.LastHit = target;
        blade.LastHitTime = _timing.CurTime;
    }

    private void OnMobStateChanged(MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Dead)
            return;

        var query = EntityQueryEnumerator<PhaseBladeComponent>();
        while (query.MoveNext(out _, out var blade))
        {
            if (blade.LastHit == args.Target && _timing.CurTime - blade.LastHitTime < TimeSpan.FromSeconds(1))
                blade.PendingReset = true; // сброс на следующем тике, после выставления КД способности
        }
    }

    private void ResetCooldowns(Entity<PhaseBladeComponent> ent)
    {
        ent.Comp.PendingReset = false;
        ent.Comp.LastHit = null;

        if (TryComp<MeleeWeaponComponent>(ent, out var melee))
            ResetSwing(ent, melee);

        if (ent.Comp.BlinkAction is { } blink)
            _actions.ClearCooldown(blink);
        if (ent.Comp.ThrowAction is { } thrown)
            _actions.ClearCooldown(thrown);
        if (ent.Comp.SpiralAction is { } spiral)
            _actions.ClearCooldown(spiral);

        Spawn("EffectPhaseBladeSpark", _transform.GetMapCoordinates(ent));
    }

    private void ResetSwing(EntityUid uid, MeleeWeaponComponent melee)
    {
#pragma warning disable RA0002
        melee.NextAttack = _timing.CurTime;
#pragma warning restore RA0002
        DirtyField(uid, melee, nameof(MeleeWeaponComponent.NextAttack));
    }

    private bool CanUse(Entity<PhaseBladeComponent> ent, EntityUid user)
    {
        if (!_hands.IsHolding(user, ent.Owner))
            return false;

        if (_toggle.IsActivated(ent.Owner))
            return true;

        _popup.PopupEntity(Loc.GetString("phase-blade-inactive"), user, user);
        return false;
    }

    #endregion

    #region Метки

    private void ApplyMark(EntityUid target, PhaseBladeComponent blade)
    {
        var mark = EnsureComp<PhaseMarkComponent>(target);
        mark.Expires = _timing.CurTime + TimeSpan.FromSeconds(blade.MarkDuration);
        if (mark.Visual == null || TerminatingOrDeleted(mark.Visual.Value))
            mark.Visual = SpawnAttachedTo("EffectPhaseBladeMark", new EntityCoordinates(target, Vector2.Zero));
    }

    private void OnMarkShutdown(Entity<PhaseMarkComponent> ent, ref ComponentShutdown args)
    {
        QueueDel(ent.Comp.Visual);
    }

    private void UpdateMarks()
    {
        var query = EntityQueryEnumerator<PhaseMarkComponent, MobStateComponent>();
        while (query.MoveNext(out var uid, out var mark, out var mob))
        {
            if (mark.Expires <= _timing.CurTime || mob.CurrentState == MobState.Dead)
                RemCompDeferred<PhaseMarkComponent>(uid);
        }
    }

    #endregion

    #region Фазовый рывок

    private void OnBlink(Entity<PhaseBladeComponent> ent, ref PhaseBladeBlinkEvent args)
    {
        var user = args.Performer;
        if (args.Handled || !CanUse(ent, user) || !TryComp<MeleeWeaponComponent>(ent, out var melee))
            return;

        var origin = _transform.GetMapCoordinates(user);
        if (FindBlinkTarget(origin, ent.Comp.BlinkRange, user) is not { } target)
        {
            _popup.PopupEntity(Loc.GetString("phase-blade-no-target"), user, user);
            return;
        }

        var targetPos = _transform.GetMapCoordinates(target);
        var facing = _transform.GetWorldRotation(target).ToWorldVec();

        // Сначала строго за спину, затем с боков, в крайнем случае перед целью.
        Vector2[] offsets = { -facing, new(-facing.Y, facing.X), new(facing.Y, -facing.X), facing };
        MapCoordinates? destination = null;
        foreach (var offset in offsets)
        {
            var point = new MapCoordinates(targetPos.Position + offset * 0.9f, targetPos.MapId);
            if (!_interaction.InRangeUnobstructed(point, target, 1.5f))
                continue;

            destination = point;
            break;
        }

        if (destination is not { } dest)
        {
            _popup.PopupEntity(Loc.GetString("phase-blade-blocked"), user, user);
            return;
        }

        if (TryComp<PullableComponent>(user, out var pullable) && pullable.BeingPulled)
            _pulling.TryStopPull(user, pullable);

        var wasMarked = HasComp<PhaseMarkComponent>(target);

        // Эхо остаётся в точке отправления и бьёт через долю секунды.
        _echoes.Add(new Echo(_timing.CurTime + TimeSpan.FromSeconds(ent.Comp.EchoDelay), origin, user, ent));
        Spawn("EffectPhaseBladeBlink", origin);

        _transform.SetMapCoordinates(user, dest);
        _transform.SetWorldRotation(user, (targetPos.Position - dest.Position).ToWorldAngle());
        Spawn("EffectPhaseBladeBlink", dest);
        _audio.PlayPvs(new SoundPathSpecifier("/Audio/_Goobstation/PhaseBlade/pswordteleport.ogg"), user);
        RaiseNetworkEvent(new PhaseBladeBlinkVisualEvent(GetNetEntity(user), origin.Position, dest.Position),
            Filter.Pvs(user, entityManager: EntityManager));

        // Удар в тот же тик.
        _combat.SetInCombatMode(user, true);
        ResetSwing(ent, melee);
        if (_melee.AttemptLightAttack(user, ent, melee, target))
            Spawn("EffectPhaseBladeSlash", targetPos);

        // «Разрыв»: рывок в помеченную цель снимает метку и бьёт ещё раз.
        if (wasMarked && !TerminatingOrDeleted(target))
        {
            RemCompDeferred<PhaseMarkComponent>(target);
            Spawn("EffectPhaseBladeEcho", targetPos);
            _audio.PlayPvs(new SoundCollectionSpecifier("PhaseBladeHit"), target);
            _damageable.TryChangeDamage(target, melee.Damage * ent.Comp.RendMultiplier, origin: user);
        }

        args.Handled = true;
    }

    /// <summary>Помеченные цели в приоритете, иначе ближайшая.</summary>
    private EntityUid? FindBlinkTarget(MapCoordinates center, float range, EntityUid user)
    {
        EntityUid? best = null;
        var bestScore = float.MaxValue;
        foreach (var mob in _lookup.GetEntitiesInRange<MobStateComponent>(center, range))
        {
            if (!IsValidTarget(mob, user, user))
                continue;

            var score = (_transform.GetWorldPosition(mob) - center.Position).LengthSquared();
            if (HasComp<PhaseMarkComponent>(mob))
                score -= 10000f;

            if (score >= bestScore)
                continue;

            best = mob;
            bestScore = score;
        }

        return best;
    }

    private bool IsValidTarget(Entity<MobStateComponent> mob, EntityUid ignore, EntityUid viewer)
    {
        return mob.Owner != ignore
            && mob.Comp.CurrentState != MobState.Dead
            && !_containers.IsEntityInContainer(mob)
            && _interaction.InRangeUnobstructed(viewer, mob.Owner, 16f);
    }

    private EntityUid? FindNearest(MapCoordinates center, float range, EntityUid user)
    {
        EntityUid? best = null;
        var bestDistance = float.MaxValue;
        foreach (var mob in _lookup.GetEntitiesInRange<MobStateComponent>(center, range))
        {
            if (!IsValidTarget(mob, user, user))
                continue;

            var distance = (_transform.GetWorldPosition(mob) - center.Position).LengthSquared();
            if (distance >= bestDistance)
                continue;

            best = mob;
            bestDistance = distance;
        }

        return best;
    }

    private void UpdateEchoes()
    {
        for (var i = _echoes.Count - 1; i >= 0; i--)
        {
            var echo = _echoes[i];
            if (echo.At > _timing.CurTime)
                continue;

            _echoes.RemoveAt(i);
            if (TerminatingOrDeleted(echo.Blade) || !TryComp<MeleeWeaponComponent>(echo.Blade, out var melee)
                || !TryComp<PhaseBladeComponent>(echo.Blade, out var blade))
                continue;

            Spawn("EffectPhaseBladeEcho", echo.Pos);
            _audio.PlayPvs(new SoundCollectionSpecifier("PhaseBladeHit"), _transform.ToCoordinates(echo.Pos));
            foreach (var mob in _lookup.GetEntitiesInRange<MobStateComponent>(echo.Pos, blade.EchoRadius))
            {
                if (mob.Owner == echo.Owner || mob.Comp.CurrentState == MobState.Dead)
                    continue;

                _damageable.TryChangeDamage(mob.Owner, melee.Damage * blade.EchoMultiplier, origin: echo.Owner);
            }
        }
    }

    #endregion

    #region Броски

    private void OnThrow(Entity<PhaseBladeComponent> ent, ref PhaseBladeThrowEvent args)
    {
        var user = args.Performer;
        if (args.Handled || !CanUse(ent, user))
            return;

        var origin = _transform.GetMapCoordinates(user);
        var cursor = _transform.ToMapCoordinates(args.Target);
        if (cursor.MapId != origin.MapId)
            return;

        var destination = cursor.Position;
        if (FindNearest(cursor, ent.Comp.CursorSnapRadius, user) is { } target)
        {
            var position = _transform.GetWorldPosition(target);
            var velocity = CompOrNull<Robust.Shared.Physics.Components.PhysicsComponent>(target)?.LinearVelocity ?? Vector2.Zero;
            destination = position;
            // Итеративное упреждение: время полёта зависит от самой точки встречи.
            for (var i = 0; i < 3; i++)
                destination = position + velocity * (EstimateFlight(origin.Position, destination, ent.Comp) / ent.Comp.ThrowSpeed);
        }

        var delta = destination - origin.Position;
        if (delta.LengthSquared() < 0.01f)
            return;

        if (delta.Length() > ent.Comp.ThrowRange)
            destination = origin.Position + Vector2.Normalize(delta) * ent.Comp.ThrowRange;

        if (Launch(ent, user, origin) is not { } flight)
            return;

        flight.State = PhaseBladeFlightState.Outbound;
        SetVisual(GetProjectile(flight), 34f, 0.5f);

        // Дуга: серединная точка уходит вбок, поэтому клинок летит по изогнутой кривой.
        var chord = destination - origin.Position;
        var dir = Vector2.Normalize(chord);
        var perp = new Vector2(-dir.Y, dir.X);
        var mid = (origin.Position + destination) * 0.5f + perp * flight.Side * chord.Length() * ent.Comp.ArcBend;
        flight.Start = origin.Position;
        flight.End = destination;
        flight.Control = 2f * mid - (flight.Start + flight.End) * 0.5f;
        flight.PathLength = EstimateFlight(flight.Start, flight.End, ent.Comp, flight.Control);
        args.Handled = true;
    }

    private static float EstimateFlight(Vector2 from, Vector2 to, PhaseBladeComponent blade, Vector2? control = null)
    {
        var chord = (to - from).Length();
        var bend = chord * blade.ArcBend;
        // Длина дуги приблизительно по трём точкам.
        var c = control ?? (from + to) * 0.5f;
        return MathF.Max(0.5f, (2f * chord + (c - from).Length() + (to - c).Length() + bend * 0.2f) / 3f);
    }

    private void OnSpiral(Entity<PhaseBladeComponent> ent, ref PhaseBladeSpiralEvent args)
    {
        var user = args.Performer;
        if (args.Handled || !CanUse(ent, user))
            return;

        if (Launch(ent, user, _transform.GetMapCoordinates(user)) is not { } flight)
            return;

        var facing = _transform.GetWorldRotation(user).ToWorldVec();
        flight.State = PhaseBladeFlightState.Spiral;
        flight.Phase = MathF.Atan2(facing.Y, facing.X);
        SetVisual(GetProjectile(flight), 30f, 0.95f);
        args.Handled = true;
    }

    private PhaseBladeFlightComponent? Launch(Entity<PhaseBladeComponent> ent, EntityUid user, MapCoordinates origin)
    {
        var projectile = Spawn(ent.Comp.FlyingId, origin);
        var flight = EnsureComp<PhaseBladeFlightComponent>(projectile);
        flight.Owner = user;
        flight.Blade = ent;
        flight.Side = (_sideFlip = !_sideFlip) ? 1f : -1f;
        flight.Container = _containers.EnsureContainer<Container>(projectile, ContainerId);

        if (!_hands.TryDrop(user, ent.Owner, checkActionBlocker: false)
            || !_containers.Insert(ent.Owner, flight.Container))
        {
            QueueDel(projectile);
            return null;
        }

        _audio.PlayPvs(new SoundCollectionSpecifier("PhaseBladeMiss"), projectile);
        return flight;
    }

    private EntityUid GetProjectile(PhaseBladeFlightComponent flight) => flight.Container.Owner;

    private void SetVisual(EntityUid uid, float spin, float life)
    {
        if (!TryComp<PhaseBladeFlyingComponent>(uid, out var flying))
            return;

        flying.SpinSpeed = spin;
        flying.TrailLifetime = life;
        Dirty(uid, flying);
    }

    #endregion

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var blades = EntityQueryEnumerator<PhaseBladeComponent>();
        while (blades.MoveNext(out var uid, out var blade))
        {
            if (blade.PendingReset)
                ResetCooldowns((uid, blade));
        }

        UpdateMarks();
        UpdateEchoes();
        UpdateFlights(frameTime);
    }
}
