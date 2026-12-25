// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Client.Graphics;
using Robust.Shared.Configuration;

namespace Content.Goobstation.Client.Cinematic;

public sealed partial class CinematicSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IOverlayManager _overlays = default!;

    private CinematicOverlay? _post;

    public override void Initialize()
    {
        base.Initialize();
        Subs.CVar(_cfg, CinematicCVars.Enabled, SetEnabled, true);
    }

    public override void Shutdown()
    {
        base.Shutdown();
        SetEnabled(false);
    }

    private void SetEnabled(bool on)
    {
        if (on && _post == null)
        {
            _post = new CinematicOverlay();
            _overlays.AddOverlay(_post);
        }
        else if (!on && _post != null)
        {
            _overlays.RemoveOverlay(_post);
            _post.Dispose();
            _post = null;
        }
    }
}