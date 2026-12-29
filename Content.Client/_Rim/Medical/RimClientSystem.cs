using Content.Shared._Rim.Medical;
using Robust.Client.Audio;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared;
using Robust.Shared.Configuration;
using Robust.Shared.Enums;
using Robust.Shared.Timing;

namespace Content.Client._Rim.Medical;

public sealed partial class RimClientSystem : EntitySystem
{
    [Dependency] private IOverlayManager _overlays = default!;
    [Dependency] private IAudioManager _audioManager = default!;
    [Dependency] private IConfigurationManager _config = default!;
    [Dependency] private IPlayerManager _player = default!;

    private float _muffle = 1;

    private RimHealthWindow? _window;
    private RimOverlay _overlay = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeNetworkEvent<RimHealthStateEvent>(OnState);
        _overlay = new RimOverlay();
        _overlays.AddOverlay(_overlay);
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _overlays.RemoveOverlay(_overlay);
        _window?.Close();
        Muffle(1);
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);
        // повреждённые уши глушат весь звук, без них не слышно почти ничего
        var target = _player.LocalEntity is { } uid && TryComp<RimBodyComponent>(uid, out var body)
            ? Math.Clamp(0.08f + body.Hearing * 0.92f, 0, 1)
            : 1;
        if (MathF.Abs(target - _muffle) > 0.02f)
            Muffle(target);
    }

    private void Muffle(float factor)
    {
        _muffle = factor;
        _audioManager.SetMasterGain(_config.GetCVar(CVars.AudioMasterVolume) * factor);
    }

    private void OnState(RimHealthStateEvent msg)
    {
        if (_window == null)
        {
            if (!msg.Open)
                return;

            var window = new RimHealthWindow();
            window.OnPriority += (patient, id) => RaiseNetworkEvent(new RimPriorityEvent { Patient = patient, Injury = id });
            window.OnPlan += (patient, id, procedure) =>
                RaiseNetworkEvent(new RimPlanEvent { Patient = patient, Injury = id, Procedure = procedure });
            window.OnTourniquetOff += (patient, region) =>
                RaiseNetworkEvent(new RimTourniquetOffEvent { Patient = patient, Region = region });
            window.OnClose += () =>
            {
                RaiseNetworkEvent(new RimCloseEvent { Patient = window.Patient });
                _window = null;
            };
            _window = window;
            window.OpenCentered();
        }

        _window.Update(msg);
    }
}

/// <summary>Боль краснит края, потеря сознания и зрения гасят экран.</summary>
public sealed partial class RimOverlay : Overlay
{
    [Dependency] private IEntityManager _entities = default!;
    [Dependency] private IPlayerManager _player = default!;
    public override OverlaySpace Space => OverlaySpace.ScreenSpace;

    public RimOverlay()
    {
        IoCManager.InjectDependencies(this);
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (_player.LocalEntity is not { } player || !_entities.TryGetComponent(player, out RimBodyComponent? body))
            return;

        var screen = args.ScreenHandle;
        var bounds = args.ViewportBounds;

        var dark = Math.Max(0, 0.6f - body.Consciousness) * 1.4f + (1 - body.Sight) * 0.5f;
        if (body.Sight < 0.05f)
            dark = 0.97f;
        if (dark > 0.01f)
            screen.DrawRect(bounds, Color.Black.WithAlpha(Math.Min(dark, 0.97f)));

    }
}
