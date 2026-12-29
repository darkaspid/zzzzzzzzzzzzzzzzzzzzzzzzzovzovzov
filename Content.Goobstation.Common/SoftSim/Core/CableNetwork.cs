// SPDX-FileCopyrightText: 2026 SoftSim contributors
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Numerics;

namespace Content.Goobstation.Common.SoftSim.Core;

/// <summary>
/// A tensioned cable spanning many tiles. Snagged points are held where the object is, pinned ends stay put,
/// and everything in between forms straight taut runs. Units: grid-local pixels (tile = 32).
/// Directions are IconSmooth flags: N=1, S=2, E=4, W=8.
/// </summary>
public sealed class CableNetwork
{
    public const int Segments = 4;
    public const float MaxPull = 96f; // three tiles

    public sealed class Node
    {
        public Vector2 Rest;
        public Vector2 Offset;
        public Vector2 Position => Rest + Offset;
        internal Vector2 Velocity;
        internal Vector2 Target;
        internal int Tiles;       // how many tiles share this node
        internal bool Edge;       // lies on a tile border
        internal bool Held;
        internal float Distance;  // along the cable to the closest snag
        public readonly List<Node> Links = new();

        /// <summary>A border node with no tile on the other side is where the cable is fastened.</summary>
        public bool Pinned => Edge && Tiles < 2;
    }

    private readonly Dictionary<(int, int), Node> _edges = new();
    private readonly Dictionary<(int X, int Y), List<Node[]>> _tiles = new();
    private readonly List<(Node Node, Vector2 Pull)> _snags = new();
    private readonly Queue<Node> _queue = new();
    private readonly List<Node> _all = new();
    private float _accumulator;
    private const int SettleFrames = 30;
    private readonly List<(Node Node, Vector2 Pull)> _solved = new();
    private int _dirty;

    public int TileCount => _tiles.Count;
    public IEnumerable<(int X, int Y)> Tiles => _tiles.Keys;

    /// <summary>Rest geometry of one arm: from the junction to the tile border.</summary>
    public static Vector2 RestPoint(int x, int y, int direction, float rail, int index)
    {
        var center = new Vector2(x * 32 + 16, y * 32 + 16);
        var junction = new Vector2(rail, -rail);
        var end = direction switch
        {
            1 => new Vector2(rail, 16f),
            2 => new Vector2(rail, -16f),
            4 => new Vector2(16f, -rail),
            _ => new Vector2(-16f, -rail),
        };
        return center + Vector2.Lerp(junction, end, index / (float) Segments);
    }

    public void AddTile(int x, int y, int mask, float rail, bool posts = false)
    {
        if (_tiles.ContainsKey((x, y)))
            return;

        var arms = new List<Node[]>();
        var junction = new Node { Rest = RestPoint(x, y, 1, rail, 0), Tiles = 1 };
        // With posts, the wire is fastened wherever it ends, turns or branches.
        junction.Edge = posts && NeedsPost(mask);
        _all.Add(junction);

        for (var direction = 1; direction <= 8; direction *= 2)
        {
            if ((mask & direction) == 0)
                continue;

            var arm = new Node[Segments + 1];
            arm[0] = junction;
            for (var i = 1; i <= Segments; i++)
            {
                Node node;
                if (i == Segments)
                {
                    var rest = RestPoint(x, y, direction, rail, i);
                    var key = ((int) MathF.Round(rest.X * 2), (int) MathF.Round(rest.Y * 2));
                    if (!_edges.TryGetValue(key, out node!))
                    {
                        _edges[key] = node = new Node { Rest = rest, Edge = true };
                        _all.Add(node);
                    }

                    node.Tiles++;
                }
                else
                {
                    node = new Node { Rest = RestPoint(x, y, direction, rail, i), Tiles = 1 };
                    _all.Add(node);
                }

                arm[i] = node;
                node.Links.Add(arm[i - 1]);
                arm[i - 1].Links.Add(node);
            }

            arms.Add(arm);
        }

        _tiles[(x, y)] = arms;
        _dirty = SettleFrames;
    }

    /// <summary>Everything except a straight run (N+S or E+W).</summary>
    public static bool NeedsPost(int mask) => mask != 3 && mask != 12;

    public bool HasTile(int x, int y) => _tiles.ContainsKey((x, y));

    public IReadOnlyList<Node[]> Arms(int x, int y) => _tiles[(x, y)];

    public void ClearSnags() => _snags.Clear();

    /// <summary>Holds a node at an offset from rest, never further than three tiles.</summary>
    public void Snag(Node node, Vector2 pull)
    {
        if (!node.Pinned)
            _snags.Add((node, SoftMath.ClampLength(pull, MaxPull)));
    }

    public void Update(float dt)
    {
        // The equilibrium only moves when a snag does, so a resting cable costs next to nothing.
        if (SnagsChanged())
            _dirty = SettleFrames;

        if (_dirty > 0)
        {
            _dirty--;
            Solve();
        }

        _accumulator += Math.Clamp(dt, 0f, SoftMath.MaxFrame);
        while (_accumulator >= SoftMath.Step)
        {
            _accumulator -= SoftMath.Step;
            foreach (var node in _all)
            {
                if (node.Pinned)
                    node.Offset = node.Velocity = Vector2.Zero;
                else if (node.Held)
                {
                    node.Offset = node.Target;
                    node.Velocity = Vector2.Zero;
                }
                else
                {
                    SoftMath.Spring(ref node.Offset, ref node.Velocity, node.Target, 7f, 0.4f, SoftMath.Step);
                    node.Offset = SoftMath.ClampLength(node.Offset, MaxPull);
                }
            }
        }
    }

    private bool SnagsChanged()
    {
        var changed = _snags.Count != _solved.Count;
        for (var i = 0; !changed && i < _snags.Count; i++)
        {
            changed = _snags[i].Node != _solved[i].Node
                      || Vector2.DistanceSquared(_snags[i].Pull, _solved[i].Pull) > 0.0025f;
        }

        if (changed)
        {
            _solved.Clear();
            _solved.AddRange(_snags);
        }

        return changed;
    }

    /// <summary>Static equilibrium of a tensioned network (successive over-relaxation, warm started).</summary>
    private void Solve()
    {
        _queue.Clear();
        var reach = 0f;
        foreach (var node in _all)
        {
            node.Held = false;
            node.Distance = float.MaxValue;
        }

        foreach (var (node, pull) in _snags)
        {
            node.Held = true;
            node.Target = pull;
            node.Distance = 0f;
            reach = MathF.Max(reach, 96f + pull.Length());
            _queue.Enqueue(node);
        }

        while (_queue.TryDequeue(out var node))
        {
            foreach (var next in node.Links)
            {
                var distance = node.Distance + Vector2.Distance(node.Rest, next.Rest);
                if (distance >= next.Distance || distance > reach)
                    continue;

                next.Distance = distance;
                _queue.Enqueue(next);
            }
        }

        foreach (var node in _all)
        {
            if (node.Pinned || node.Distance == float.MaxValue)
                node.Target = Vector2.Zero;
        }

        if (_snags.Count == 0)
        {
            foreach (var node in _all)
                node.Target = Vector2.Zero;
            return;
        }

        for (var iteration = 0; iteration < 60; iteration++)
        {
            foreach (var node in _all)
            {
                if (node.Held || node.Pinned || node.Distance == float.MaxValue)
                    continue;

                var sum = Vector2.Zero;
                var total = 0f;
                foreach (var next in node.Links)
                {
                    var weight = 1f / MathF.Max(1f, Vector2.Distance(node.Rest, next.Rest));
                    sum += next.Target * weight;
                    total += weight;
                }

                if (total > 0f)
                    node.Target += (sum / total - node.Target) * 1.85f;
            }
        }
    }

    public bool IsTileAtRest(int x, int y)
    {
        foreach (var arm in _tiles[(x, y)])
        {
            foreach (var node in arm)
            {
                if (node.Offset.LengthSquared() > 0.16f || node.Target.LengthSquared() > 0.16f
                    || node.Velocity.LengthSquared() > 4f)
                    return false;
            }
        }

        return true;
    }
}
