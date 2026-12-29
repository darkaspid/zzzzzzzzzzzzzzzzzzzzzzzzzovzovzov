// SPDX-FileCopyrightText: 2026 SoftSim contributors
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Numerics;
using Content.Goobstation.Shared.SoftSim;
using Robust.Shared.Map.Components;
using Robust.Shared.Timing;

namespace Content.Goobstation.Client.SoftSim;

public sealed partial class SoftSimWindClientSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedMapSystem _map = default!;

    private static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(0.5);
    private readonly Dictionary<(EntityUid, Vector2i), (Vector2 Wind, TimeSpan Until)> _tiles = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeNetworkEvent<SoftSimWindEvent>(OnWind);
    }

    private void OnWind(SoftSimWindEvent ev)
    {
        // Real time: unaffected by prediction rewinding the game clock.
        var until = _timing.RealTime + Lifetime;
        foreach (var sample in ev.Samples)
        {
            if (TryGetEntity(sample.Grid, out var grid))
                _tiles[(grid.Value, sample.Tile)] = (sample.Wind, until);
        }

        if (_tiles.Count > 4096)
            _tiles.Clear();
    }

    /// <summary>Grid-local wind at the entity, zero in still air.</summary>
    public Vector2 GetWind(TransformComponent xform)
    {
        if (xform.GridUid is not { } grid || !TryComp<MapGridComponent>(grid, out var gridComp))
            return Vector2.Zero;

        var tile = _map.TileIndicesFor(grid, gridComp, xform.Coordinates);
        return _tiles.TryGetValue((grid, tile), out var entry) && entry.Until > _timing.RealTime
            ? entry.Wind
            : Vector2.Zero;
    }
}
