// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Client.SubFloor;
using Content.Goobstation.Shared.PipeCrawl;
using Content.Shared._Starlight.VentCrawling;
using Content.Shared.SubFloor;
using Robust.Client.GameObjects;
using Robust.Client.Player;
using Robust.Shared.Utility;

namespace Content.Goobstation.Client.PipeCrawl;

/// <summary>
/// Draws holes in cut pipes and shows the pipe network to whoever is crawling in it.
/// </summary>
public sealed partial class PipeCrawlVisualsSystem : EntitySystem
{
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private SharedAppearanceSystem _appearance = default!;
    [Dependency] private SpriteSystem _sprite = default!;
    [Dependency] private SubFloorHideSystem _subFloor = default!;

    private const string LayerKey = "pipecrawl-breach";

    private static readonly SpriteSpecifier Breach =
        new SpriteSpecifier.Rsi(new ResPath("/Textures/_Goobstation/PipeCrawl/breach.rsi"), "breach");

    private bool _revealing;

    public override void Initialize()
    {
        base.Initialize();

        // After SubFloorHide, which toggles the visibility of every layer including ours.
        SubscribeLocalEvent<PipeCrawlAccessComponent, AppearanceChangeEvent>(OnAppearanceChange,
            after: [typeof(SubFloorHideSystem)]);
    }

    private void OnAppearanceChange(Entity<PipeCrawlAccessComponent> ent, ref AppearanceChangeEvent args)
    {
        if (args.Sprite is not { } sprite)
            return;

        _appearance.TryGetData<bool>(ent, PipeCrawlVisuals.Breached, out var breached, args.Component);
        _appearance.TryGetData<bool>(ent, SubFloorVisuals.Covered, out var covered, args.Component);

        if (!_sprite.LayerMapTryGet((ent.Owner, sprite), LayerKey, out var layer, false))
        {
            if (!breached)
                return;

            layer = _sprite.AddLayer((ent.Owner, sprite), Breach);
            _sprite.LayerMapSet((ent.Owner, sprite), LayerKey, layer);
        }

        _sprite.LayerSetVisible((ent.Owner, sprite), layer, breached && (!covered || _subFloor.ShowAll || _subFloor.ShowVentPipe));
    }

    public override void Update(float frameTime)
    {
        // Vent crawling creatures are already handled by the vent crawling system.
        var crawling = _player.LocalEntity is { } player
                       && HasComp<PipeCrawlingComponent>(player)
                       && !HasComp<VentCrawlerComponent>(player);

        if (crawling)
            _subFloor.ShowVentPipe = _revealing = true;
        else if (_revealing)
            _subFloor.ShowVentPipe = _revealing = false;
    }
}
