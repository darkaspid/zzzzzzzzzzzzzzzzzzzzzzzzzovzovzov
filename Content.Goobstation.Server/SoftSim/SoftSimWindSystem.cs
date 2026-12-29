// SPDX-FileCopyrightText: 2026 SoftSim contributors
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Numerics;
using Content.Goobstation.Common.SoftSim;
using Content.Goobstation.Common.SoftSim.Core;
using Content.Goobstation.Shared.SoftSim;
using Content.Server.Atmos.Components;
using Content.Server.Atmos.EntitySystems;
using Content.Shared.Atmos;
using Content.Shared.Mobs.Components;
using Robust.Server.Player;
using Robust.Shared.Configuration;
using Robust.Shared.Enums;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Goobstation.Server.SoftSim;

/// <summary>
/// Samples air movement only under mobs and cloth near players, and sends the windy tiles to each player.
/// Read-only for atmos: nothing is excited or modified.
/// </summary>
public sealed partial class SoftSimWindSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IPlayerManager _players = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private AtmosphereSystem _atmos = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private const float Interval = 0.2f;
    private const float Range = 12f;

    private static readonly AtmosDirection[] Directions =
        { AtmosDirection.North, AtmosDirection.South, AtmosDirection.East, AtmosDirection.West };

    private Dictionary<(EntityUid, Vector2i), (float Pressure, Vector2 Dir)> _history = new();
    private Dictionary<(EntityUid, Vector2i), (float Pressure, Vector2 Dir)> _current = new();
    private readonly Dictionary<(EntityUid, Vector2i), Vector2> _computed = new();
    private float _timer;

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        _timer += frameTime;
        if (_timer < Interval)
            return;

        _timer = 0f;
        if (!_cfg.GetCVar(SoftSimCVars.Wind))
            return;

        _computed.Clear();
        _current.Clear();

        foreach (var session in _players.Sessions)
        {
            if (session.Status != SessionStatus.InGame || session.AttachedEntity is not { } player)
                continue;

            var samples = new List<SoftSimWindSample>();
            var sent = new HashSet<(EntityUid, Vector2i)>();

            foreach (var uid in _lookup.GetEntitiesInRange(player, Range,
                         LookupFlags.Dynamic | LookupFlags.Static | LookupFlags.Sundries))
            {
                if (!HasComp<MobStateComponent>(uid)
                    && SoftSimRulePrototype.Find(_prototypes, MetaData(uid).EntityPrototype?.ID) == null)
                    continue;

                var xform = Transform(uid);
                if (xform.GridUid is not { } grid || !TryComp<MapGridComponent>(grid, out var gridComp))
                    continue;

                var tile = _map.TileIndicesFor(grid, gridComp, xform.Coordinates);
                if (!sent.Add((grid, tile)))
                    continue;

                var wind = Sample(grid, tile);
                if (wind.LengthSquared() > 0.0025f)
                    samples.Add(new SoftSimWindSample(GetNetEntity(grid), tile, wind));
            }

            if (samples.Count > 0)
                RaiseNetworkEvent(new SoftSimWindEvent(samples), session);
        }

        (_history, _current) = (_current, _history);
    }

    private Vector2 Sample(EntityUid grid, Vector2i tile)
    {
        if (_computed.TryGetValue((grid, tile), out var cached))
            return cached;

        if (!TryComp<GridAtmosphereComponent>(grid, out var atmos))
            return Vector2.Zero;

        var center = Pressure(grid, tile);
        Span<float?> neighbors = stackalloc float?[4];
        for (var i = 0; i < Directions.Length; i++)
        {
            var direction = Directions[i];
            var other = tile.Offset(direction);
            var blocked = _atmos.IsTileAirBlockedCached((grid, atmos), tile, direction)
                          || _atmos.IsTileAirBlockedCached((grid, atmos), other, direction.GetOpposite());
            neighbors[i] = blocked ? null : Pressure(grid, other);
        }

        var known = _history.TryGetValue((grid, tile), out var last);
        var wind = SoftMath.Wind(center, neighbors[0], neighbors[1], neighbors[2], neighbors[3],
            known ? last.Pressure : null, last.Dir);

        _current[(grid, tile)] = (center, wind == Vector2.Zero ? last.Dir : wind);
        _computed[(grid, tile)] = wind;
        return wind;
    }

    private float Pressure(EntityUid grid, Vector2i tile)
    {
        return _atmos.GetTileMixture((grid, null, null), null, tile)?.Pressure ?? 0f;
    }
}
