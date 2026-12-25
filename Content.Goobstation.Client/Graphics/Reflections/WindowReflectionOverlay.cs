// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.DrawDepth;
using Robust.Client.Graphics;
using Robust.Shared.Enums;

using DrawDepth = Content.Shared.DrawDepth.DrawDepth;

namespace Content.Goobstation.Client.Graphics.Reflections;

/// <summary>
/// Renders planar glass reflections onto full-tile and diagonal windows after WallTops sprites are drawn.
/// </summary>
public sealed partial class WindowReflectionOverlay : Overlay
{
    [Dependency] private IOverlayManager _overlayManager = default!;

    public override OverlaySpace Space => OverlaySpace.WorldSpaceEntities;

    public WindowReflectionOverlay()
    {
        IoCManager.InjectDependencies(this);
        ZIndex = (int) DrawDepth.WallTops + 1;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (!_overlayManager.TryGetOverlay<PuddleReflectionOverlay>(out var puddleOverlay))
            return;

        puddleOverlay.Renderer.DrawWallTopWindows(in args);
    }
}
