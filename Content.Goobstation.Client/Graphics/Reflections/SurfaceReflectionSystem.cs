// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.CCVar;
using Robust.Client.Graphics;
using Robust.Shared.Configuration;

namespace Content.Goobstation.Client.Graphics.Reflections;

/// <summary>
/// Manages real-time planar reflections on liquid puddles and glass windows.
/// </summary>
public sealed partial class SurfaceReflectionSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IOverlayManager _overlayManager = default!;

    private bool _enabled;

    public override void Initialize()
    {
        base.Initialize();

        _cfg.OnValueChanged(CCVars.SurfaceReflections, OnReflectionsToggle, true);
    }

    private void OnReflectionsToggle(bool enabled)
    {
        if (_enabled == enabled)
            return;

        _enabled = enabled;

        if (enabled)
        {
            _overlayManager.AddOverlay(new PuddleReflectionOverlay());
            _overlayManager.AddOverlay(new WindowReflectionOverlay());
            _overlayManager.AddOverlay(new DirectionalWindowReflectionOverlay());
        }
        else
        {
            RemoveOverlays();
        }
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _cfg.UnsubValueChanged(CCVars.SurfaceReflections, OnReflectionsToggle);
        RemoveOverlays();
        _enabled = false;
    }

    private void RemoveOverlays()
    {
        _overlayManager.RemoveOverlay<PuddleReflectionOverlay>();
        _overlayManager.RemoveOverlay<WindowReflectionOverlay>();
        _overlayManager.RemoveOverlay<DirectionalWindowReflectionOverlay>();
    }
}
