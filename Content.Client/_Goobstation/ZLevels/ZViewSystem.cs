using System.Numerics;
using Content.Shared._Goobstation.ZLevels;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Timing;

namespace Content.Client._Goobstation.ZLevels;

public sealed partial class ZViewSystem : EntitySystem
{
    [Dependency] IOverlayManager _overlays = default!;
    private ZLowerViewOverlay? _overlay;

    public override void Initialize()
    {
        _overlay = new ZLowerViewOverlay();
        _overlays.AddOverlay(_overlay);
    }

    public override void FrameUpdate(float frameTime)
    {
        _overlay?.Tick();
    }

    public override void Shutdown()
    {
        if (_overlay == null) return;
        _overlays.RemoveOverlay(_overlay);
        _overlay.Cleanup();
        _overlay = null;
    }
}

/// <summary>Анимация «упал сверху»: спрайт появляется увеличенным и быстро садится до нормального размера.</summary>
public sealed partial class ZFallVisualsSystem : EntitySystem
{
    [Dependency] SpriteSystem _sprite = default!;
    [Dependency] IGameTiming _timing = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<ZFallingComponent, ComponentShutdown>(OnShutdown);
    }

    private void OnShutdown(EntityUid uid, ZFallingComponent comp, ComponentShutdown args)
    {
        if (TryComp(uid, out SpriteComponent? sprite)) _sprite.SetScale((uid, sprite), Vector2.One);
    }

    public override void FrameUpdate(float frameTime)
    {
        var now = _timing.CurTime;
        var q = EntityQueryEnumerator<ZFallingComponent, SpriteComponent>();
        while (q.MoveNext(out var uid, out var fall, out var sprite))
        {
            var t = (float) ((now - fall.Start).TotalSeconds / ZConfig.FallFxTime.TotalSeconds);
            var k = t >= 1f || t < 0f ? 1f : 1f + 0.9f * (1f - t) * (1f - t) * Math.Min(fall.Levels, 3);
            _sprite.SetScale((uid, sprite), new Vector2(k, k));
        }
    }
}
