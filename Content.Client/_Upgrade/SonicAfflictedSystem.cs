using Content.Shared._Upgrade;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.Audio.Components;
using Robust.Shared.Enums;
using Robust.Shared.IoC;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._Upgrade;

public sealed partial class FisheyeOverlay : Overlay
{
    [Dependency] IPrototypeManager _proto = default!;
    [Dependency] IGameTiming _timing = default!;

    private readonly ShaderInstance _shader;
    public float Strength;

    public override OverlaySpace Space => OverlaySpace.WorldSpace;
    public override bool RequestScreenTexture => true;

    public FisheyeOverlay()
    {
        IoCManager.InjectDependencies(this);
        _shader = _proto.Index<ShaderPrototype>("SonicFisheye").InstanceUnique();
    }

    protected override bool BeforeDraw(in OverlayDrawArgs args) => Strength > 0.01f;

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (ScreenTexture == null) return;
        var h = args.WorldHandle;
        _shader.SetParameter("SCREEN_TEXTURE", ScreenTexture);
        _shader.SetParameter("strength", Strength);
        _shader.SetParameter("time", (float) _timing.RealTime.TotalSeconds);
        h.UseShader(_shader);
        h.DrawRect(args.WorldBounds, Color.White);
        h.UseShader(null);
    }
}

/// <summary>Для локального игрока: рыбий глаз пока FisheyeUntil, полная тишина пока MuteUntil.</summary>
public sealed partial class SonicAfflictedSystem : EntitySystem
{
    [Dependency] IOverlayManager _overlays = default!;
    [Dependency] IPlayerManager _player = default!;
    [Dependency] IGameTiming _timing = default!;
    private FisheyeOverlay _fisheye = default!;
    public override void Initialize()
    {
        _fisheye = new FisheyeOverlay();
    }

    public override void FrameUpdate(float frameTime)
    {
        var now = _timing.CurTime;
        TryComp<SonicAfflictedComponent>(_player.LocalEntity, out var aff);

        var wantFish = aff != null && now < aff.FisheyeUntil;
        if (wantFish)
        {
            var left = (float) (aff!.FisheyeUntil - now).TotalSeconds;
            _fisheye.Strength = Math.Min(1f, left / 3f);
            if (!_overlays.HasOverlay<FisheyeOverlay>()) _overlays.AddOverlay(_fisheye);
        }
        else if (_overlays.HasOverlay<FisheyeOverlay>())
        {
            _overlays.RemoveOverlay(_fisheye);
        }

        var wantMute = aff != null && now < aff.MuteUntil;
        var audio = AllEntityQuery<AudioComponent>();
        while (audio.MoveNext(out var uid, out var component))
        {
            var protectedFireSound = HasComp<SonicFireAudioComponent>(uid);
            if (wantMute && !protectedFireSound)
                component.Gain = 0f;
            else if (!wantMute)
                component.Volume = component.Params.Volume;
        }
    }

    public override void Shutdown()
    {
        if (_overlays.HasOverlay<FisheyeOverlay>()) _overlays.RemoveOverlay(_fisheye);
    }
}
