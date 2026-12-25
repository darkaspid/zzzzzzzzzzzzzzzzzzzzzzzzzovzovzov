// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.DrawDepth;
using Robust.Client.Graphics;
using Robust.Shared.Enums;

using DrawDepth = Content.Shared.DrawDepth.DrawDepth;

namespace Content.Goobstation.Client.Graphics.Reflections;

/// <summary>
/// Renders planar glass reflections onto directional windows after Mobs-depth sprites are drawn.
/// </summary>
public sealed partial class DirectionalWindowReflectionOverlay : Overlay
{
    [Dependency] private IOverlayManager _overlayManager = default!;

    public override OverlaySpace Space => OverlaySpace.WorldSpaceEntities;

    public DirectionalWindowReflectionOverlay()
    {
        IoCManager.InjectDependencies(this);
        ZIndex = (int) DrawDepth.Mobs + 1;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (!_overlayManager.TryGetOverlay<PuddleReflectionOverlay>(out var puddleOverlay))
            return;

        puddleOverlay.Renderer.DrawHighWindows(in args);
    }
}
