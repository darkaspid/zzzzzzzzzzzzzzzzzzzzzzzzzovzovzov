// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Client.Parallax;
using Content.Client.Weather;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;

namespace Content.Client.Overlays;

public sealed partial class StencilOverlaySystem : EntitySystem
{
    [Dependency] IOverlayManager _overlay = default!;
    [Dependency] ParallaxSystem _parallax = default!;
    [Dependency] SharedTransformSystem _transform = default!;
    [Dependency] SharedMapSystem _map = default!;
    [Dependency] SpriteSystem _sprite = default!;
    [Dependency] WeatherSystem _weather = default!;

    public override void Initialize()
    {
        base.Initialize();
        _overlay.AddOverlay(new StencilOverlay(_parallax, _transform, _map, _sprite, _weather));
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _overlay.RemoveOverlay<StencilOverlay>();
    }
}