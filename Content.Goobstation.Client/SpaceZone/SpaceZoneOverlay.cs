// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Goobstation.Common.SpaceZone;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.Enums;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Goobstation.Client.SpaceZone;

/// <summary>Туман разгерма (обзор 1 тайл) + красно-чёрная пелена G-LOC.</summary>
public sealed partial class SpaceZoneOverlay : Overlay
{
    [Dependency] private IEntityManager _entMan = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private IPrototypeManager _proto = default!;

    public override OverlaySpace Space => OverlaySpace.WorldSpace;
    public override bool RequestScreenTexture => true;

    private readonly ShaderInstance _shader;
    private float _fog;

    public SpaceZoneOverlay()
    {
        IoCManager.InjectDependencies(this);
        _shader = _proto.Index<ShaderPrototype>("SpaceZoneOverlay").InstanceUnique();
    }

    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        if (_player.LocalEntity is not { } uid || !_entMan.TryGetComponent(uid, out SpaceStatusComponent? s))
            return false;
        return _timing.CurTime < s.FogUntil || s.GLoc > 0.01f || _fog > 0.01f;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (ScreenTexture == null || _player.LocalEntity is not { } uid ||
            !_entMan.TryGetComponent(uid, out SpaceStatusComponent? s))
            return;

        // плавный вход/выход тумана
        var target = _timing.CurTime < s.FogUntil ? 1f : 0f;
        _fog += (target - _fog) * Math.Min(1f, 4f * (float) _timing.FrameTime.TotalSeconds);

        _shader.SetParameter("SCREEN_TEXTURE", ScreenTexture);
        _shader.SetParameter("fog", _fog);
        _shader.SetParameter("gloc", s.GLoc);

        var h = args.WorldHandle;
        h.UseShader(_shader);
        h.DrawRect(args.WorldBounds, Color.White);
        h.UseShader(null);
    }
}
