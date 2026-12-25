using System;
using System.Collections.Generic;
using Robust.Shared.Maths;

namespace Content.Client._Local.RobustBot;

/// <summary>
/// Простой A* по тайлам (8 направлений, без срезания углов).
/// У клиента нет серверного PathfindingSystem, поэтому считаем сами.
/// </summary>
public static class GridAStar
{
    private static readonly Vector2i[] Neighbours =
    {
        new(1, 0), new(-1, 0), new(0, 1), new(0, -1),
        new(1, 1), new(1, -1), new(-1, 1), new(-1, -1),
    };

    // Используем SortedSet вместо PriorityQueue (блокируется sandbox)
    private class PathNodeComparer : IComparer<(Vector2i pos, float priority)>
    {
        public int Compare((Vector2i pos, float priority) x, (Vector2i pos, float priority) y)
        {
            var cmp = x.priority.CompareTo(y.priority);
            if (cmp != 0) return cmp;
            // Tie-breaker по координатам для стабильности
            var cmpX = x.pos.X.CompareTo(y.pos.X);
            if (cmpX != 0) return cmpX;
            return x.pos.Y.CompareTo(y.pos.Y);
        }
    }

    public static List<Vector2i>? FindPath(Vector2i start, Vector2i goal, Func<Vector2i, bool> isBlocked, int maxNodes = 1500)
    {
        if (start == goal)
            return new List<Vector2i>();

        var open = new SortedSet<(Vector2i pos, float priority)>(new PathNodeComparer());
        var cameFrom = new Dictionary<Vector2i, Vector2i>();
        var cost = new Dictionary<Vector2i, float> { [start] = 0f };
        open.Add((start, 0f));

        var expanded = 0;
        while (open.Count > 0)
        {
            var (current, _) = open.Min;
            open.Remove(open.Min);

            if (current == goal)
                return Reconstruct(cameFrom, current, start);

            if (++expanded > maxNodes)
                break;

            foreach (var d in Neighbours)
            {
                var next = current + d;
                // Цель может быть "занята" самим мобом, её пропускаем.
                if (next != goal && isBlocked(next))
                    continue;

                // Не режем углы по диагонали.
                if (d.X != 0 && d.Y != 0 &&
                    (isBlocked(current + new Vector2i(d.X, 0)) || isBlocked(current + new Vector2i(0, d.Y))))
                    continue;

                var step = d.X != 0 && d.Y != 0 ? 1.4142f : 1f;
                var newCost = cost[current] + step;
                if (cost.TryGetValue(next, out var old) && newCost >= old)
                    continue;

                cost[next] = newCost;
                cameFrom[next] = current;
                open.Add((next, newCost + Heuristic(next, goal)));
            }
        }

        return null;
    }

    private static float Heuristic(Vector2i a, Vector2i b)
    {
        // Octile distance
        var dx = Math.Abs(a.X - b.X);
        var dy = Math.Abs(a.Y - b.Y);
        return (dx + dy) + (1.4142f - 2f) * Math.Min(dx, dy);
    }

    private static List<Vector2i> Reconstruct(Dictionary<Vector2i, Vector2i> cameFrom, Vector2i end, Vector2i start)
    {
        var path = new List<Vector2i> { end };
        var cur = end;
        while (cameFrom.TryGetValue(cur, out var prev) && prev != start)
        {
            path.Add(prev);
            cur = prev;
        }

        path.Reverse();
        return path; // без стартового тайла
    }
}
