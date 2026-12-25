// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.DrawDepth;
using Robust.Client.Graphics;
using Robust.Shared.Enums;

using DrawDepth = Content.Shared.DrawDepth.DrawDepth;

namespace Content.Goobstation.Client.Graphics.Reflections;

/// <summary>
/// Renders planar liquid reflections onto puddles immediately after puddle sprites are drawn.
/// </summary>
public sealed class PuddleReflectionOverlay : Overlay
{
    private readonly SurfaceReflectionRenderer _renderer;

    internal SurfaceReflectionRenderer Renderer => _renderer;

    public override OverlaySpace Space => OverlaySpace.WorldSpaceEntities;

    public PuddleReflectionOverlay()
    {
        ZIndex = (int) DrawDepth.Puddles + 1;
        _renderer = new SurfaceReflectionRenderer();
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        _renderer.DrawPuddles(in args);
    }

    protected override void DisposeBehavior()
    {
        _renderer.Dispose();
        base.DisposeBehavior();
    }
}
