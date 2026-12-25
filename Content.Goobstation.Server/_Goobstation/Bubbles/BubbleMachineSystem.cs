using System.Numerics;
using Content.Shared._Goobstation.Bubbles;
using Content.Shared.Examine;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Popups;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Goobstation.Bubbles;

public sealed partial class BubbleMachineSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedAppearanceSystem _appearance = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private SharedPointLightSystem _light = default!;
    [Dependency] private SoapBubbleSystem _bubbles = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<BubbleMachineComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<BubbleMachineComponent, ActivateInWorldEvent>(OnActivate);
        SubscribeLocalEvent<BubbleMachineComponent, UseInHandEvent>(OnUseInHand);
        SubscribeLocalEvent<BubbleMachineComponent, InteractUsingEvent>(OnInteractUsing);
        SubscribeLocalEvent<BubbleMachineComponent, ExaminedEvent>(OnExamined);
    }

    private void OnMapInit(EntityUid uid, BubbleMachineComponent comp, ref MapInitEvent args)
    {
        UpdateVisuals(uid, comp);
    }

    private void OnActivate(EntityUid uid, BubbleMachineComponent comp, ActivateInWorldEvent args)
    {
        if (args.Handled || !args.Complex)
            return;

        Toggle(uid, comp, args.User);
        args.Handled = true;
    }

    private void OnUseInHand(EntityUid uid, BubbleMachineComponent comp, UseInHandEvent args)
    {
        if (args.Handled)
            return;

        Toggle(uid, comp, args.User);
        args.Handled = true;
    }

    private void OnInteractUsing(EntityUid uid, BubbleMachineComponent comp, InteractUsingEvent args)
    {
        if (args.Handled || !TryComp<BubbleSolutionBottleComponent>(args.Used, out var bottle))
            return;

        args.Handled = true;
        var missing = comp.MaxFuel - comp.Fuel;
        if (missing < 1f)
        {
            _popup.PopupEntity(Loc.GetString("bubble-machine-full"), uid, args.User);
            return;
        }

        if (bottle.Volume <= 0f)
        {
            _popup.PopupEntity(Loc.GetString("bubble-wand-dip-empty"), args.Used, args.User);
            return;
        }

        var taken = MathF.Min(missing, bottle.Volume);
        bottle.Volume -= taken;
        comp.Fuel += taken;
        _audio.PlayPvs("/Audio/_Goobstation/Effects/Bubbles/dip.ogg", uid);
        _popup.PopupEntity(Loc.GetString("bubble-machine-refilled"), uid, args.User);
    }

    private void Toggle(EntityUid uid, BubbleMachineComponent comp, EntityUid user)
    {
        if (!comp.Enabled && comp.Fuel <= 0f)
        {
            _popup.PopupEntity(Loc.GetString("bubble-machine-empty"), uid, user);
            return;
        }

        comp.Enabled = !comp.Enabled;
        comp.NextEmit = _timing.CurTime + TimeSpan.FromSeconds(0.2);
        _audio.PlayPvs(comp.ToggleSound, uid);
        UpdateVisuals(uid, comp);
    }

    private void UpdateVisuals(EntityUid uid, BubbleMachineComponent comp)
    {
        _appearance.SetData(uid, BubbleMachineVisuals.On, comp.Enabled);
        _light.SetEnabled(uid, comp.Enabled);
    }

    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<BubbleMachineComponent>();
        while (query.MoveNext(out var uid, out var machine))
        {
            if (!machine.Enabled || now < machine.NextEmit)
                continue;

            machine.NextEmit = now + TimeSpan.FromSeconds(machine.Interval * _random.NextFloat(0.8f, 1.2f));

            if (_container.IsEntityOrParentInContainer(uid))
                continue;

            var origin = _transform.GetMapCoordinates(uid);
            var count = _random.Next(machine.MinPerEmit, machine.MaxPerEmit + 1);
            var emitted = false;

            for (var i = 0; i < count; i++)
            {
                if (machine.Fuel < machine.CostPerBubble)
                {
                    machine.Enabled = false;
                    UpdateVisuals(uid, machine);
                    break;
                }

                machine.Fuel -= machine.CostPerBubble;

                var r = _random.NextFloat();
                var proto = r < 0.55f ? machine.SmallBubble : r < 0.9f ? machine.MediumBubble : machine.LargeBubble;
                var dir = _random.NextAngle().ToVec();
                var pos = new MapCoordinates(origin.Position + dir * 0.45f, origin.MapId);
                _bubbles.SpawnBubble(proto, pos, dir * machine.EmitSpeed * _random.NextFloat(0.5f, 1.3f), uid);
                emitted = true;
            }

            if (emitted)
                _audio.PlayPvs(machine.PuffSound, uid);
        }
    }

    private void OnExamined(EntityUid uid, BubbleMachineComponent comp, ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;

        args.PushMarkup(Loc.GetString(comp.Enabled ? "bubble-machine-examine-on" : "bubble-machine-examine-off"));
        args.PushMarkup(Loc.GetString("bubble-machine-examine-fuel",
            ("percent", (int) MathF.Round(comp.MaxFuel <= 0f ? 0f : comp.Fuel / comp.MaxFuel * 100f))));
    }
}
