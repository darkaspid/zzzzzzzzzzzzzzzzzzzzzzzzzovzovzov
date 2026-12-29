// SPDX-FileCopyrightText: 2026 SoftSim contributors
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Numerics;
using Content.Goobstation.Common.SoftSim;
using Content.Goobstation.Common.SoftSim.Core;
using Content.Goobstation.Shared.SoftSim;
using Content.Shared.Ghost;
using Content.Shared.Item;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Pulling.Components;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Configuration;
using Robust.Shared.Graphics.RSI;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics.Components;

namespace Content.Goobstation.Client.SoftSim;

public sealed class SoftSimCableTile
{
    public EntityUid Uid;
    public int Mask;
    public string Type = string.Empty;
    public string State = string.Empty;
    public float Rail;
    public int Left;
    public int Right;
    public Color Color;
    public Texture Vertical = default!;
    public Texture Horizontal = default!;
    public bool Drawn;
}

/// <summary>One cable type on one grid, only around places where something is snagged.</summary>
public sealed class SoftSimCableNet
{
    public EntityUid Grid;
    public string Type = string.Empty;
    public readonly CableNetwork Network = new();
    public readonly Dictionary<(int X, int Y), SoftSimCableTile> Tiles = new();
}

/// <summary>
/// Furniture and feet snag exposed power cables and drag them up to three tiles. The cable stays taut
/// while the object stays there and springs back once it leaves, is lifted or pulls too far.
/// </summary>
public sealed partial class SoftSimCableSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IEyeManager _eye = default!;
    [Dependency] private IOverlayManager _overlays = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SpriteSystem _sprite = default!;

    private const float MobPull = 24f;
    private const float TripPull = 8f;
    private const string TripType = "tripcable";
    private const int Spread = 5; // tiles of slack on each side of a snag

    private sealed class Grab
    {
        public CableNetwork.Node Node = default!;
        public Vector2 Side;
        public Vector2 Position;
        public float Limit;
    }

    public readonly Dictionary<(EntityUid Grid, string Type), SoftSimCableNet> Nets = new();
    private readonly Dictionary<(EntityUid Mover, EntityUid Grid, string Type), Grab> _grabs = new();
    private Dictionary<EntityUid, (EntityUid Grid, Vector2 Pos)> _last = new();
    private Dictionary<EntityUid, (EntityUid Grid, Vector2 Pos)> _now = new();
    private readonly List<(EntityUid, EntityUid, string)> _released = new();
    private readonly List<(EntityUid, string)> _dead = new();
    private readonly List<SoftSimCableTile> _found = new();

    public override void Initialize()
    {
        base.Initialize();
        _overlays.AddOverlay(new SoftSimCableOverlay(EntityManager, this));
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _overlays.RemoveOverlay<SoftSimCableOverlay>();
        Clear();
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        if (!_cfg.GetCVar(SoftSimCVars.Cables))
        {
            Clear();
            return;
        }

        UpdateGrabs();
        Snag();
        Simulate(frameTime);
        (_last, _now) = (_now, _last);
    }

    /// <param name="limit">How far it can drag a power cable; zero if it can't at all. Anything snags tripwires.</param>
    private bool TryGetMover(EntityUid uid, out EntityUid grid, out Vector2 position, out float limit)
    {
        grid = default;
        position = default;
        limit = 0f;

        if (!TryComp(uid, out TransformComponent? xform) || xform.Anchored
            || xform.GridUid is not { } found || xform.ParentUid != found // picked up or inside something
            || (MetaData(uid).Flags & MetaDataFlags.Detached) != 0
            || HasComp<GhostComponent>(uid)
            || !TryComp<PhysicsComponent>(uid, out var body))
            return false;

        grid = found;
        position = xform.LocalPosition * EyeManager.PixelsPerMeter;

        var mob = HasComp<MobStateComponent>(uid);
        var pulled = TryComp<PullableComponent>(uid, out var pullable) && pullable.BeingPulled;
        if (body.BodyStatus == BodyStatus.OnGround
            && (mob || HasComp<SoftSimBodyComponent>(uid) && (!HasComp<ItemComponent>(uid) || pulled)))
            limit = mob && !pulled ? MobPull : CableNetwork.MaxPull;

        return true;
    }

    private static float LimitFor(string type, float limit) => type == TripType ? TripPull : limit;

    private void UpdateGrabs()
    {
        _released.Clear();
        foreach (var (key, grab) in _grabs)
        {
            if (!TryGetMover(key.Mover, out var grid, out var position, out var limit) || grid != key.Grid)
            {
                _released.Add(key);
                continue;
            }

            limit = LimitFor(key.Type, limit);
            var pull = position - grab.Node.Rest;
            // Slips off when stretched too far; lets go when the object backs away to the other side.
            if (pull.Length() > limit || Vector2.Dot(pull, grab.Side) < -6f)
                _released.Add(key);

            grab.Position = position;
            grab.Limit = limit;
        }

        foreach (var key in _released)
            _grabs.Remove(key);
    }

    private void Snag()
    {
        _now.Clear();
        var bounds = _eye.GetWorldViewport().Enlarged(3f);
        var map = _eye.CurrentEye.Position.MapId;

        foreach (var uid in _lookup.GetEntitiesIntersecting(map, bounds, LookupFlags.Dynamic | LookupFlags.Sundries))
        {
            if (!TryGetMover(uid, out var grid, out var position, out var limit))
                continue;

            _now[uid] = (grid, position);
            if (!_last.TryGetValue(uid, out var last) || last.Grid != grid)
                continue;

            var motion = position - last.Pos;
            if (motion.LengthSquared() < 0.01f || motion.LengthSquared() > 48f * 48f
                || !TryComp<MapGridComponent>(grid, out var gridComp))
                continue;

            CrossActive(uid, grid, last.Pos, position, limit);
            CrossResting(uid, grid, gridComp, last.Pos, position, limit);
        }
    }

    private void CrossActive(EntityUid mover, EntityUid grid, Vector2 from, Vector2 to, float limit)
    {
        foreach (var ((netGrid, type), net) in Nets)
        {
            if (netGrid != grid || LimitFor(type, limit) <= 0f || _grabs.ContainsKey((mover, grid, type)))
                continue;

            foreach (var (x, y) in net.Network.Tiles)
            {
                if (TryCrossTile(net, x, y, from, to, out var node, out var side))
                {
                    AddGrab(mover, net, node, side, to, LimitFor(type, limit));
                    break;
                }
            }
        }
    }

    private void CrossResting(EntityUid mover, EntityUid grid, MapGridComponent gridComp, Vector2 from, Vector2 to,
        float limit)
    {
        var cx = (int) MathF.Floor(to.X / 32f);
        var cy = (int) MathF.Floor(to.Y / 32f);

        for (var x = cx - 1; x <= cx + 1; x++)
        {
            for (var y = cy - 1; y <= cy + 1; y++)
            {
                FindCables(grid, gridComp, new Vector2i(x, y));
                for (var i = 0; i < _found.Count; i++)
                {
                    var tile = _found[i];
                    if (LimitFor(tile.Type, limit) <= 0f || _grabs.ContainsKey((mover, grid, tile.Type))
                        || Nets.TryGetValue((grid, tile.Type), out var existing) && existing.Network.HasTile(x, y)
                        || !CrossesRest(x, y, tile, from, to))
                        continue;

                    var net = Activate(grid, gridComp, x, y, tile.Type);
                    if (net != null && TryCrossTile(net, x, y, from, to, out var node, out var side))
                        AddGrab(mover, net, node, side, to, LimitFor(tile.Type, limit));

                    FindCables(grid, gridComp, new Vector2i(x, y)); // Activate reused the list
                }
            }
        }
    }

    private void AddGrab(EntityUid mover, SoftSimCableNet net, CableNetwork.Node node, Vector2 side, Vector2 position,
        float limit)
    {
        _grabs[(mover, net.Grid, net.Type)] = new Grab { Node = node, Side = side, Position = position, Limit = limit };
    }

    private static bool CrossesRest(int x, int y, SoftSimCableTile tile, Vector2 from, Vector2 to)
    {
        if (tile.Type != TripType && (tile.Mask & (tile.Mask - 1)) == 0)
            return false; // cable dead ends are fastened to their terminal

        for (var direction = 1; direction <= 8; direction *= 2)
        {
            if ((tile.Mask & direction) != 0
                && Intersects(from, to, CableNetwork.RestPoint(x, y, direction, tile.Rail, 0),
                    CableNetwork.RestPoint(x, y, direction, tile.Rail, CableNetwork.Segments)))
                return true;
        }

        return false;
    }

    private static bool TryCrossTile(SoftSimCableNet net, int x, int y, Vector2 from, Vector2 to,
        out CableNetwork.Node node, out Vector2 side)
    {
        foreach (var arm in net.Network.Arms(x, y))
        {
            for (var i = 0; i < CableNetwork.Segments; i++)
            {
                var a = arm[i].Position;
                var b = arm[i + 1].Position;
                if (!Intersects(from, to, a, b))
                    continue;

                node = Vector2.DistanceSquared(to, a) < Vector2.DistanceSquared(to, b) ? arm[i] : arm[i + 1];
                if (node.Pinned)
                    node = node == arm[i] ? arm[i + 1] : arm[i];

                var along = Vector2.Normalize(b - a);
                side = new Vector2(-along.Y, along.X);
                if (Vector2.Dot(side, to - from) < 0f)
                    side = -side;
                return !node.Pinned;
            }
        }

        node = default!;
        side = default;
        return false;
    }

    private static bool Intersects(Vector2 p, Vector2 p2, Vector2 q, Vector2 q2)
    {
        var r = p2 - p;
        var s = q2 - q;
        var cross = r.X * s.Y - r.Y * s.X;
        if (MathF.Abs(cross) < 0.0001f)
            return false;

        var t = ((q.X - p.X) * s.Y - (q.Y - p.Y) * s.X) / cross;
        var u = ((q.X - p.X) * r.Y - (q.Y - p.Y) * r.X) / cross;
        return t is >= 0f and <= 1f && u is >= 0f and <= 1f;
    }

    /// <summary>Adds the connected run of cable around a tile to the simulation.</summary>
    private SoftSimCableNet? Activate(EntityUid grid, MapGridComponent gridComp, int startX, int startY, string type)
    {
        var queue = new Queue<(int X, int Y, int Depth)>();
        var seen = new HashSet<(int, int)> { (startX, startY) };
        queue.Enqueue((startX, startY, 0));
        SoftSimCableNet? net = null;

        while (queue.TryDequeue(out var next))
        {
            FindCables(grid, gridComp, new Vector2i(next.X, next.Y));
            SoftSimCableTile? tile = null;
            foreach (var found in _found)
            {
                if (found.Type == type)
                    tile = found;
            }

            // Single-connection tiles stay as sprites: their neighbor's border node is then pinned.
            if (tile == null || type != TripType && (tile.Mask & (tile.Mask - 1)) == 0)
                continue;

            if (net == null && !Nets.TryGetValue((grid, type), out net))
                Nets[(grid, type)] = net = new SoftSimCableNet { Grid = grid, Type = type };

            if (!net.Tiles.ContainsKey((next.X, next.Y)))
            {
                net.Tiles[(next.X, next.Y)] = tile;
                net.Network.AddTile(next.X, next.Y, tile.Mask, tile.Rail, type == TripType);
            }

            if (next.Depth >= Spread)
                continue;

            for (var direction = 1; direction <= 8; direction *= 2)
            {
                if ((tile.Mask & direction) == 0)
                    continue;

                var x = next.X + (direction == 4 ? 1 : direction == 8 ? -1 : 0);
                var y = next.Y + (direction == 1 ? 1 : direction == 2 ? -1 : 0);
                if (seen.Add((x, y)))
                    queue.Enqueue((x, y, next.Depth + 1));
            }
        }

        return net;
    }

    private void FindCables(EntityUid grid, MapGridComponent gridComp, Vector2i indices)
    {
        _found.Clear();
        var anchored = _map.GetAnchoredEntitiesEnumerator(grid, gridComp, indices);
        while (anchored.MoveNext(out var uid))
        {
            if (TryDescribe(uid.Value, out var tile))
                _found.Add(tile);
        }
    }

    /// <summary>Exposed cables have IconSmooth states like "hvcable_5".</summary>
    private bool TryDescribe(EntityUid uid, out SoftSimCableTile tile)
    {
        tile = default!;
        if (!TryComp<SpriteComponent>(uid, out var sprite) || !sprite.Visible || !TryReadState(sprite, out var state, out var tint))
            return false;

        var split = state.LastIndexOf('_');
        if (split < 0 || !int.TryParse(state.Substring(split + 1), out var mask) || mask == 0)
            return false;

        var type = state.Substring(0, split);
        // Pixel strip of the straight segment, and the rail offset from the tile center.
        (int Left, int Right, float Rail)? layout = type switch
        {
            "hvcable" => (15, 21, 2f),
            "mvcable" => (11, 14, -3.5f),
            "lvcable" => (9, 11, -6f),
            TripType => (15, 17, 0f),
            _ => null,
        };

        if (layout is not { } l || sprite.BaseRSI is not { } rsi
            || !rsi.TryGetState($"{type}_3", out var vertical)
            || !rsi.TryGetState($"{type}_12", out var horizontal))
            return false;

        tile = new SoftSimCableTile
        {
            Uid = uid,
            Mask = mask,
            Type = type,
            State = state,
            Rail = l.Rail,
            Left = l.Left,
            Right = l.Right,
            Color = tint,
            Vertical = vertical.GetFrame(RsiDirection.South, 0),
            Horizontal = horizontal.GetFrame(RsiDirection.South, 0),
        };
        return true;
    }

    private static bool TryReadState(SpriteComponent sprite, out string state, out Color tint)
    {
        state = string.Empty;
        tint = sprite.Color;

        foreach (var layer in sprite.AllLayers)
        {
            if (layer.RsiState.Name is not { } name || !name.Contains("cable_", StringComparison.Ordinal))
                continue;

            state = name;
            tint *= layer.Color;
            return true;
        }

        return false;
    }

    private void Simulate(float frameTime)
    {
        _dead.Clear();
        foreach (var (key, net) in Nets)
        {
            var broken = false;
            foreach (var tile in net.Tiles.Values)
            {
                // Covered, cut, unanchored or reconnected: drop the whole run.
                if (!TryComp<SpriteComponent>(tile.Uid, out var sprite) || !sprite.Visible
                    || !Transform(tile.Uid).Anchored
                    || !TryReadState(sprite, out var state, out var tint) || state != tile.State)
                {
                    broken = true;
                    break;
                }

                tile.Color = tint;
            }

            if (broken)
            {
                _dead.Add(key);
                continue;
            }

            var held = false;
            net.Network.ClearSnags();
            foreach (var (grabKey, grab) in _grabs)
            {
                if (grabKey.Grid != net.Grid || grabKey.Type != net.Type)
                    continue;

                held = true;
                net.Network.Snag(grab.Node, grab.Position - grab.Node.Rest);
            }

            net.Network.Update(frameTime);

            var moving = false;
            foreach (var ((x, y), tile) in net.Tiles)
            {
                // Tiles at rest show the untouched original sprite.
                var drawn = !net.Network.IsTileAtRest(x, y);
                moving |= drawn;
                if (drawn == tile.Drawn)
                    continue;

                tile.Drawn = drawn;
                if (TryComp<SpriteComponent>(tile.Uid, out var sprite))
                    SetHidden((tile.Uid, sprite), tile, drawn);
            }

            if (!held && !moving)
                _dead.Add(key);
        }

        foreach (var key in _dead)
            Remove(key);
    }

    /// <summary>Tripwires only hide the wire layer: posts, device and lamp stay where they are.</summary>
    private void SetHidden(Entity<SpriteComponent> ent, SoftSimCableTile tile, bool hidden)
    {
        if (tile.Type == TripType)
            _sprite.LayerSetVisible(ent.AsNullable(), 0, !hidden);
        else
            _sprite.SetContainerOccluded((ent.Owner, ent.Comp), hidden);
    }

    private void Remove((EntityUid Grid, string Type) key)
    {
        foreach (var tile in Nets[key].Tiles.Values)
        {
            if (tile.Drawn && TryComp<SpriteComponent>(tile.Uid, out var sprite))
                SetHidden((tile.Uid, sprite), tile, false);
        }

        Nets.Remove(key);

        _released.Clear();
        foreach (var grab in _grabs.Keys)
        {
            if (grab.Grid == key.Grid && grab.Type == key.Type)
                _released.Add(grab);
        }

        foreach (var grab in _released)
            _grabs.Remove(grab);
    }

    private void Clear()
    {
        _dead.Clear();
        _dead.AddRange(Nets.Keys);
        foreach (var key in _dead)
            Remove(key);
    }
}
