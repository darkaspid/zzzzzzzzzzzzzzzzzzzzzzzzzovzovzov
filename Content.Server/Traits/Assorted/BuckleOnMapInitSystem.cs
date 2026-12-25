// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Buckle;

namespace Content.Server.Traits.Assorted;

public sealed partial class BuckleOnMapInitSystem : EntitySystem
{
    [Dependency] SharedBuckleSystem _buckleSystem = default!;
    [Dependency] SharedTransformSystem _transform = default!; // Goobstation

    public override void Initialize()
    {
        SubscribeLocalEvent<BuckleOnMapInitComponent, MapInitEvent>(OnMapInit);
    }

    private void OnMapInit(EntityUid uid, BuckleOnMapInitComponent component, MapInitEvent args)
    {
        var buckle = Spawn(component.Prototype, _transform.GetMapCoordinates(uid)); // Goob edit
        _buckleSystem.TryBuckle(uid, uid, buckle);
    }
}