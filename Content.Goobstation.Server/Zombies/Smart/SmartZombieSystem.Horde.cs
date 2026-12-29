// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Robust.Shared.Map;

namespace Content.Goobstation.Server.Zombies.Smart;

public sealed partial class SmartZombieSystem
{
    private const float HordeLink = 6f;

    /// <summary>Сколько зомби охотится на каждую жертву.</summary>
    private readonly Dictionary<EntityUid, int> _targetClaims = new();

    private readonly Dictionary<EntityUid, List<EntityUid>> _attackers = new();
    private readonly Dictionary<(MapId, Vector2i), List<int>> _grid = new();
    private readonly List<MapCoordinates> _positions = new();
    private int[] _parent = Array.Empty<int>();

    /// <summary>
    /// Кластеризует зомби в орды (union-find по пространственной сетке, почти O(n))
    /// и раздаёт внутри орды знания о жертвах.
    /// </summary>
    private void UpdateHordes()
    {
        var count = _awake.Count;
        if (_parent.Length < count)
            _parent = new int[count * 2];

        _grid.Clear();
        _positions.Clear();

        for (var i = 0; i < count; i++)
        {
            _parent[i] = i;
            var pos = _transform.GetMapCoordinates(_awake[i].Uid);
            _positions.Add(pos);

            var cell = (pos.Position / HordeLink).Floored();
            for (var x = -1; x <= 1; x++)
            for (var y = -1; y <= 1; y++)
            {
                if (!_grid.TryGetValue((pos.MapId, cell + new Vector2i(x, y)), out var others))
                    continue;

                foreach (var j in others)
                {
                    if (Find(i) != Find(j)
                        && Distance(pos, _positions[j]) <= HordeLink
                        && _examine.InRangeUnOccluded(pos, _positions[j], HordeLink, null))
                        _parent[Find(i)] = Find(j);
                }
            }

            if (!_grid.TryGetValue((pos.MapId, cell), out var list))
                _grid[(pos.MapId, cell)] = list = new List<int>();

            list.Add(i);
        }

        var hordes = new Dictionary<int, List<int>>();
        for (var i = 0; i < count; i++)
        {
            var root = Find(i);
            if (!hordes.TryGetValue(root, out var members))
                hordes[root] = members = new List<int>();

            members.Add(i);
        }

        foreach (var (id, members) in hordes)
        {
            var center = Vector2.Zero;
            var shared = new Dictionary<EntityUid, PreyMemory>();
            var danger = new Dictionary<EntityUid, TimeSpan>();

            foreach (var i in members)
            {
                center += _positions[i].Position;

                foreach (var (hazard, until) in _awake[i].Comp.Avoid)
                {
                    if (until > _timing.CurTime && (!danger.TryGetValue(hazard, out var known) || until > known))
                        danger[hazard] = until;
                }

                foreach (var (prey, memory) in _awake[i].Comp.Memory)
                {
                    if (!shared.TryGetValue(prey, out var known) || memory.SeenAt > known.SeenAt)
                        shared[prey] = memory;
                }
            }

            center /= members.Count;

            foreach (var i in members)
            {
                var comp = _awake[i].Comp;
                comp.HordeId = id;
                comp.HordeSize = members.Count;
                comp.HordeCenter = center;

                // Увидели, как соседа тряхнуло: сами туда не лезем.
                foreach (var (hazard, until) in danger)
                    comp.Avoid[hazard] = until;

                foreach (var (prey, memory) in shared)
                {
                    if (comp.Memory.TryGetValue(prey, out var own) && own.SeenAt >= memory.SeenAt
                        || comp.Cleared.TryGetValue(prey, out var cleared) && cleared >= memory.SeenAt)
                        continue;

                    comp.Memory[prey] = memory with { Firsthand = false };
                }
            }
        }

        // Заодно подчищаем кэши.
        var now = _timing.CurTime;
        var expired = new List<EntityUid>();
        foreach (var (source, until) in _noiseCooldown)
        {
            if (until < now)
                expired.Add(source);
        }

        foreach (var source in expired)
            _noiseCooldown.Remove(source);
    }

    private int Find(int i)
    {
        while (_parent[i] != i)
        {
            _parent[i] = _parent[_parent[i]];
            i = _parent[i];
        }

        return i;
    }

    private void CountBarrierAttackers()
    {
        _targetClaims.Clear();
        _barrierClaims.Clear();
        _attackers.Clear();

        foreach (var (uid, comp) in _awake)
        {
            if (comp.Barrier is { } barrier)
                _barrierClaims[barrier] = _barrierClaims.GetValueOrDefault(barrier) + 1;

            if (comp.Target is not { } target)
                continue;

            _targetClaims[target] = _targetClaims.GetValueOrDefault(target) + 1;

            if (!_attackers.TryGetValue(target, out var list))
                _attackers[target] = list = new List<EntityUid>();

            list.Add(uid);
        }
    }

    /// <summary>
    /// Точка подхода: окружаем с разных сторон и режем путь бегущему.
    /// Возвращает позицию жертвы, если манёвр не нужен или невозможен.
    /// </summary>
    private Vector2 ApproachPoint(Entity<SmartZombieComponent> ent, EntityUid target, Vector2 self, Vector2 prey, Vector2 velocity)
    {
        var distance = (prey - self).Length();
        if (distance < 2.2f || !_attackers.TryGetValue(target, out var pack))
            return prey;

        var index = Math.Max(0, pack.IndexOf(ent.Owner));
        var point = prey;

        // Нечётные идут наперерез, чётные гонят следом.
        if (index % 2 == 1 && velocity.LengthSquared() > 1f)
            point += velocity * Math.Clamp(distance / 4f, 0.2f, 1.5f);

        if (pack.Count >= 3)
        {
            var angle = new Angle(Math.Tau * index / pack.Count);
            point += angle.ToVec() * Math.Min(2f, distance * 0.4f);
        }

        // Не целимся в точку за стеной.
        var map = _transform.GetMapCoordinates(target).MapId;
        return _examine.InRangeUnOccluded(new MapCoordinates(prey, map), new MapCoordinates(point, map), 12f, null)
            ? point
            : prey;
    }
}
