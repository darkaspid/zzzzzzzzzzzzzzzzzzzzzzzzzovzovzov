// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using System.Threading;
using Content.Server.Destructible;
using Content.Server.NPC.Pathfinding;
using Content.Shared.Damage;
using Content.Shared.Doors.Components;
using Content.Goobstation.Maths.FixedPoint;
using Content.Shared.Physics;
using Robust.Shared.Map;
using Robust.Shared.Physics;

namespace Content.Goobstation.Server.Zombies.Smart;

public sealed partial class SmartZombieSystem
{
    private const int BarrierCrowd = 3;
    private const float BarrierSearchRange = 9f;

    private readonly Dictionary<EntityUid, int> _barrierClaims = new();

    /// <summary>Ближайшая ломаемая преграда по прямой к цели.</summary>
    private (EntityUid Uid, float Distance)? Raycast(SmartZombieComponent comp, EntityUid self, MapCoordinates goal)
    {
        var origin = _transform.GetMapCoordinates(self);
        var delta = goal.Position - origin.Position;
        var length = delta.Length();

        if (origin.MapId != goal.MapId || length < 0.1f || length > BarrierSearchRange)
            return null;

        var mask = (int) (CollisionGroup.Impassable | CollisionGroup.InteractImpassable);
        var ray = new CollisionRay(origin.Position, delta / length, mask);

        (EntityUid, float)? best = null;
        var wall = float.MaxValue;
        foreach (var hit in _physics.IntersectRay(origin.MapId, ray, length, self, false))
        {
            if (IsBreakable(comp, hit.HitEntity))
            {
                if (best is not { } current || hit.Distance < current.Item2)
                    best = (hit.HitEntity, hit.Distance);
            }
            else if (Transform(hit.HitEntity).Anchored && IsOpaque(hit.HitEntity))
            {
                wall = Math.Min(wall, hit.Distance);
            }
        }

        // Стена ближе преграды: долбить бесполезно, обходим.
        return best is { } found && found.Item2 < wall ? found : null;
    }

    private bool IsOpaque(EntityUid uid)
    {
        return TryComp<OccluderComponent>(uid, out var occluder) && occluder.Enabled;
    }

    private bool IsBreakable(SmartZombieComponent comp, EntityUid uid)
    {
        if (!HasComp<DestructibleComponent>(uid)
            || comp.Avoid.TryGetValue(uid, out var until) && until > _timing.CurTime)
            return false;

        if (TryComp<DoorComponent>(uid, out var door))
            return door.State != DoorState.Open;

        // Окна, решётки, баррикады. Глухие стены зомби не ковыряет.
        return Transform(uid).Anchored && !IsOpaque(uid);
    }

    /// <summary>
    /// Если перед нами окно толпой, распределяемся: не больше трёх на секцию,
    /// лишние берут соседнюю.
    /// </summary>
    private EntityUid Spread(Entity<SmartZombieComponent> ent, EntityUid barrier, MapCoordinates goal)
    {
        if (ent.Comp.Barrier == barrier || _barrierClaims.GetValueOrDefault(barrier) < BarrierCrowd)
            return barrier;

        var front = _transform.GetMapCoordinates(barrier);
        var direction = goal.Position - _transform.GetMapCoordinates(ent).Position;
        if (direction.LengthSquared() < 0.01f)
            return barrier;

        var side = Vector2.Normalize(new Vector2(-direction.Y, direction.X));

        foreach (var offset in new[] { 1f, -1f, 2f, -2f })
        {
            var point = new MapCoordinates(front.Position + side * offset, front.MapId);
            foreach (var other in _lookup.GetEntitiesInRange(point, 0.3f))
            {
                if (other != barrier
                    && IsBreakable(ent.Comp, other)
                    && _barrierClaims.GetValueOrDefault(other) < BarrierCrowd)
                    return other;
            }
        }

        return barrier;
    }

    /// <summary>
    /// Умный зомби не бьёт окно, если рядом открытая дверь: спрашиваем у навигации,
    /// есть ли короткий обход без взлома.
    /// </summary>
    private bool OpenRouteExists(Entity<SmartZombieComponent> ent, EntityUid target, TimeSpan now)
    {
        var comp = ent.Comp;

        if (comp.RouteTarget == target)
        {
            if (comp.RouteTask is { IsCompleted: true } task)
            {
                comp.RouteTask = null;
                comp.RouteIsOpen = task.IsCompletedSuccessfully && IsShortRoute(ent, target, task.GetAwaiter().GetResult());
                comp.RouteValidUntil = now + TimeSpan.FromSeconds(5);
            }

            if (comp.RouteTask != null || comp.RouteValidUntil > now)
                return comp.RouteIsOpen;
        }

        comp.RouteCancel?.Cancel();
        comp.RouteCancel = new CancellationTokenSource();
        // При перепроверке той же цели держимся старого ответа, чтобы не дёргаться.
        if (comp.RouteTarget != target)
            comp.RouteIsOpen = false;

        comp.RouteTarget = target;
        comp.RouteTask = _pathfinding.GetPath(ent, target, 1f, comp.RouteCancel.Token,
            PathFlags.Interact | PathFlags.Climbing);

        return comp.RouteIsOpen;
    }

    private bool IsShortRoute(EntityUid self, EntityUid target, PathResultEvent result)
    {
        if (result.Result != PathResult.Path || result.Path.Count == 0 || TerminatingOrDeleted(target))
            return false;

        var start = _transform.GetMapCoordinates(self).Position;
        var end = _transform.GetMapCoordinates(target).Position;
        var previous = start;
        var length = 0f;

        foreach (var poly in result.Path)
        {
            var next = _transform.ToMapCoordinates(poly.Coordinates).Position;
            length += (next - previous).Length();
            previous = next;
        }

        length += (end - previous).Length();
        return length <= (end - start).Length() * 1.7f + 4f;
    }

    /// <summary>Напор толпы: чем больше тел давит на преграду, тем быстрее она сдаётся.</summary>
    private void ApplyPressure(EntityUid zombie, EntityUid barrier)
    {
        var extra = Math.Min(_barrierClaims.GetValueOrDefault(barrier) - 1, 5) * _pressureDamage;
        if (extra <= 0 || TerminatingOrDeleted(barrier))
            return;

        var damage = new DamageSpecifier();
        damage.DamageDict["Structural"] = FixedPoint2.New(extra);
        _damageable.TryChangeDamage(barrier, damage, origin: zombie);
    }
}
