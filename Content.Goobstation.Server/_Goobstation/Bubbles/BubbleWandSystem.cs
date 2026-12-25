using System.Numerics;
using Content.Shared._Goobstation.Bubbles;
using Content.Shared.Examine;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Popups;
using Content.Shared.Verbs;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Goobstation.Bubbles;

public sealed partial class BubbleWandSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedAppearanceSystem _appearance = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private SoapBubbleSystem _bubbles = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<BubbleWandComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<BubbleWandComponent, UseInHandEvent>(OnUseInHand);
        SubscribeLocalEvent<BubbleWandComponent, AfterInteractEvent>(OnAfterInteract);
        SubscribeLocalEvent<BubbleWandComponent, InteractUsingEvent>(OnInteractUsing);
        SubscribeLocalEvent<BubbleWandComponent, GetVerbsEvent<AlternativeVerb>>(OnGetVerbs);
        SubscribeLocalEvent<BubbleWandComponent, ExaminedEvent>(OnWandExamined);
        SubscribeLocalEvent<BubbleSolutionBottleComponent, ExaminedEvent>(OnBottleExamined);
    }

    private void OnMapInit(EntityUid uid, BubbleWandComponent comp, ref MapInitEvent args)
    {
        UpdateVisuals(uid, comp);
    }

    private void OnUseInHand(EntityUid uid, BubbleWandComponent comp, UseInHandEvent args)
    {
        if (args.Handled)
            return;

        var facing = _transform.GetWorldRotation(args.User).GetDir().ToVec();
        args.Handled = TryBlow(uid, comp, args.User, facing);
    }

    private void OnAfterInteract(EntityUid uid, BubbleWandComponent comp, AfterInteractEvent args)
    {
        if (args.Handled)
            return;

        if (args.Target is { } target && TryComp<BubbleSolutionBottleComponent>(target, out var bottle))
        {
            if (args.CanReach)
                args.Handled = TryDip(uid, comp, target, bottle, args.User);
            return;
        }

        var origin = _transform.GetMapCoordinates(args.User);
        var click = _transform.ToMapCoordinates(args.ClickLocation);
        if (origin.MapId != click.MapId)
            return;

        args.Handled = TryBlow(uid, comp, args.User, click.Position - origin.Position);
    }

    private void OnInteractUsing(EntityUid uid, BubbleWandComponent comp, InteractUsingEvent args)
    {
        if (args.Handled || !TryComp<BubbleSolutionBottleComponent>(args.Used, out var bottle))
            return;

        args.Handled = TryDip(uid, comp, args.Used, bottle, args.User);
    }

    private void OnGetVerbs(EntityUid uid, BubbleWandComponent comp, GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract)
            return;

        var user = args.User;
        var next = NextMode(comp.Mode);
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("bubble-wand-verb-mode", ("mode", Loc.GetString($"bubble-wand-mode-{next.ToString().ToLowerInvariant()}"))),
            Priority = 2,
            Act = () => CycleMode(uid, comp, user),
        });
    }

    private static BubbleWandMode NextMode(BubbleWandMode mode)
        => (BubbleWandMode) (((int) mode + 1) % 3);

    private void CycleMode(EntityUid uid, BubbleWandComponent comp, EntityUid user)
    {
        comp.Mode = NextMode(comp.Mode);
        _audio.PlayPvs(comp.ModeSound, uid);
        _popup.PopupEntity(Loc.GetString("bubble-wand-mode-changed",
            ("mode", Loc.GetString($"bubble-wand-mode-{comp.Mode.ToString().ToLowerInvariant()}"))), uid, user);
    }

    private bool TryDip(EntityUid wand, BubbleWandComponent comp, EntityUid bottleUid,
        BubbleSolutionBottleComponent bottle, EntityUid user)
    {
        var missing = comp.MaxFilm - comp.Film;
        if (missing < 0.5f)
        {
            _popup.PopupEntity(Loc.GetString("bubble-wand-dip-full"), wand, user);
            return true;
        }

        if (bottle.Volume <= 0f)
        {
            _popup.PopupEntity(Loc.GetString("bubble-wand-dip-empty"), bottleUid, user);
            return true;
        }

        var taken = MathF.Min(missing, bottle.Volume);
        bottle.Volume -= taken;
        comp.Film += taken;

        _audio.PlayPvs(comp.DipSound, wand);
        _popup.PopupEntity(Loc.GetString("bubble-wand-dip-success"), wand, user);
        UpdateVisuals(wand, comp);
        return true;
    }

    private bool TryBlow(EntityUid uid, BubbleWandComponent wand, EntityUid user, Vector2 direction)
    {
        if (_container.IsEntityOrParentInContainer(user))
            return false;

        var now = _timing.CurTime;
        if (now < wand.NextBlow)
            return true; // swallow the click, no spam

        if (wand.Film <= 0f)
        {
            _popup.PopupEntity(Loc.GetString("bubble-wand-dry"), uid, user);
            wand.NextBlow = now + TimeSpan.FromSeconds(0.6);
            return true;
        }

        var dir = direction.LengthSquared() > 0.04f
            ? Vector2.Normalize(direction)
            : _transform.GetWorldRotation(user).GetDir().ToVec();
        var origin = _transform.GetMapCoordinates(user);

        float cooldownMult;
        var pitch = 1f;

        if (wand.Mode == BubbleWandMode.Giant)
        {
            if (wand.Film < wand.GiantCost)
            {
                _popup.PopupEntity(Loc.GetString("bubble-wand-low"), uid, user);
                wand.NextBlow = now + TimeSpan.FromSeconds(0.6);
                return true;
            }

            wand.Film -= wand.GiantCost;
            Launch(wand.GiantBubble, origin, dir, 0.95f, 0f, 0f, wand.BlowSpeed * 0.4f, user);
            _popup.PopupEntity(Loc.GetString("bubble-wand-giant"), user, user);
            cooldownMult = 1.9f;
            pitch = 0.8f;
        }
        else
        {
            var burst = wand.Mode == BubbleWandMode.Burst;
            var count = burst
                ? _random.Next(wand.MinBurst, wand.MaxBurst + 1)
                : _random.Next(wand.MinBubbles, wand.MaxBubbles + 1);
            var spread = burst ? wand.Spread * 2.4f : wand.Spread;
            var speedMul = burst ? 1.6f : 1f;
            cooldownMult = burst ? 1.4f : 1f;
            pitch = burst ? 1.15f : 1f;

            for (var i = 0; i < count; i++)
            {
                var (proto, cost, speed) = Roll(wand, burst);
                if (wand.Film < cost)
                {
                    if (wand.Film <= 0f)
                        break;

                    proto = wand.SmallBubble;
                    speed = 1.25f;
                    cost = MathF.Min(wand.SmallCost, wand.Film);
                }

                wand.Film -= cost;

                // Centre-weighted cone, bubbles leave the loop one after another, i.e. a stream.
                var angle = (_random.NextFloat(-1f, 1f) + _random.NextFloat(-1f, 1f)) * 0.5f * spread;
                var dist = 0.55f + 0.75f * i / MathF.Max(1, count) + _random.NextFloat(0f, 0.12f);
                Launch(proto, origin, dir, dist, _random.NextFloat(-0.1f, 0.1f), angle,
                    wand.BlowSpeed * speed * speedMul * _random.NextFloat(0.6f, 1.25f), user);
            }
        }

        wand.NextBlow = now + TimeSpan.FromSeconds(wand.BlowCooldown * cooldownMult);
        _audio.PlayPvs(wand.BlowSound, user, Robust.Shared.Audio.AudioParams.Default.WithPitchScale(pitch).WithVolume(-2f));
        UpdateVisuals(uid, wand);
        return true;
    }

    private void Launch(EntProtoId proto, MapCoordinates origin, Vector2 dir, float dist, float lateral,
        float angle, float speed, EntityUid user)
    {
        var perp = new Vector2(-dir.Y, dir.X);
        var launch = new Angle(angle).RotateVec(dir);
        var pos = origin.Position + dir * dist + perp * lateral;
        _bubbles.SpawnBubble(proto, new MapCoordinates(pos, origin.MapId), launch * speed, user);
    }

    private (EntProtoId proto, float cost, float speedMult) Roll(BubbleWandComponent w, bool burst)
    {
        var r = _random.NextFloat();
        if (burst)
            return r < 0.8f ? (w.SmallBubble, w.SmallCost, 1.25f) : (w.MediumBubble, w.MediumCost, 1f);

        if (r < w.SmallChance)
            return (w.SmallBubble, w.SmallCost, 1.25f);
        if (r < w.SmallChance + w.MediumChance)
            return (w.MediumBubble, w.MediumCost, 1f);
        return (w.LargeBubble, w.LargeCost, 0.7f); // big bubbles are heavy and slow
    }

    private void UpdateVisuals(EntityUid uid, BubbleWandComponent comp)
    {
        _appearance.SetData(uid, BubbleWandVisuals.Film, comp.Film > 0f);
    }

    private void OnWandExamined(EntityUid uid, BubbleWandComponent comp, ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;

        var fill = comp.MaxFilm <= 0f ? 0f : comp.Film / comp.MaxFilm;
        var key = fill <= 0f ? "dry" : fill < 0.3f ? "low" : fill < 0.8f ? "wet" : "full";
        args.PushMarkup(Loc.GetString($"bubble-wand-examine-{key}"));
        args.PushMarkup(Loc.GetString("bubble-wand-examine-mode",
            ("mode", Loc.GetString($"bubble-wand-mode-{comp.Mode.ToString().ToLowerInvariant()}"))));
    }

    private void OnBottleExamined(EntityUid uid, BubbleSolutionBottleComponent comp, ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;

        args.PushMarkup(Loc.GetString("bubble-solution-examine",
            ("volume", (int) MathF.Ceiling(comp.Volume)),
            ("max", (int) comp.MaxVolume)));
    }
}
