// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Server.Power.Components;
using Content.Server.Shuttles.Components;
using Content.Shared._Goobstation.StrategicLaunchers;
using Content.Shared.Emp;
using Content.Shared.Projectiles;
using Robust.Shared.Map;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Timing;

namespace Content.Server._Goobstation.StrategicLaunchers;

/// <summary>
/// Controls strategic guided torpedoes: waypoint routes, live cursor steering,
/// high-speed lead and autonomous fallback seeking.
/// </summary>
public sealed partial class StrategicGuidanceSystem : EntitySystem
{
    [Dependency] IGameTiming _timing = default!;
    [Dependency] SharedTransformSystem _xform = default!;
    [Dependency] SharedPhysicsSystem _physics = default!;

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<StrategicGuidedComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var guided, out var xform))
        {
            if (TerminatingOrDeleted(uid))
                continue;

            guided.CurrentLifetime += frameTime;
            if (guided.CurrentLifetime >= guided.MaxLifetime)
            {
                QueueDel(uid);
                continue;
            }

            if (guided.CurrentSpeed < guided.LaunchSpeed)
                guided.CurrentSpeed = guided.LaunchSpeed;
            guided.CurrentSpeed = MathF.Min(guided.MaxSpeed, guided.CurrentSpeed + guided.Acceleration * frameTime);

            var currentPos = _xform.GetMapCoordinates(uid, xform);
            var ownGrid = xform.GridUid;

            MapCoordinates? targetPos = null;
            EntityUid? seekTarget = null;

            // Programmed waypoints take priority over the live cursor.
            while (guided.Waypoints.Count > 0)
            {
                var waypoint = guided.Waypoints[0];
                if (waypoint.MapId != currentPos.MapId)
                {
                    guided.Waypoints.RemoveAt(0);
                    continue;
                }

                if (Vector2.Distance(currentPos.Position, waypoint.Position) <= guided.WaypointReachRadius)
                {
                    guided.Waypoints.RemoveAt(0);
                    continue;
                }

                targetPos = waypoint;
                break;
            }

            var consoleUsable = false;
            if (guided.GuidingConsole is { } consoleUid && Exists(consoleUid) &&
                TryComp<KuvConsoleComponent>(consoleUid, out var console))
            {
                var consolePowered = !TryComp<ApcPowerReceiverComponent>(consoleUid, out var receiver) || receiver.Powered;
                var consoleEmp = console.EmpDisabledUntil > _timing.CurTime ||
                                (TryComp<EmpDisabledComponent>(consoleUid, out var emp) && emp.DisabledUntil > _timing.CurTime);

                if (consolePowered && !consoleEmp && !console.PowerIndependent)
                    consoleUsable = true;
                else if (console.PowerIndependent && console.EmpDisabledUntil <= _timing.CurTime)
                    consoleUsable = true;
            }

            if (targetPos == null && consoleUsable && guided.GuidingConsole is { } activeConsole &&
                TryComp<KuvConsoleComponent>(activeConsole, out var activeComp) &&
                activeComp.CursorTarget is { } cursor)
            {
                if (cursor.MapId == currentPos.MapId)
                {
                    guided.CursorTarget = cursor;
                    targetPos = cursor;
                }
            }

            if (targetPos == null && consoleUsable && guided.Waypoints.Count == 0 && guided.CursorTarget is { } storedCursor)
            {
                if (storedCursor.MapId == currentPos.MapId)
                    targetPos = storedCursor;
            }

            if (!consoleUsable && guided.GuidingConsole != null)
            {
                guided.ControlLost = true;
            }

            // Autonomous target acquisition when requested or when the guiding console is lost.
            if (targetPos == null && (guided.AutoSeek || guided.AutoSeekOnLoss && guided.ControlLost))
            {
                if (!TryGetValidSeekTarget(guided, ownGrid, currentPos, out seekTarget))
                    seekTarget = AcquireSeekTarget(guided, ownGrid, currentPos);
            }

            if (seekTarget is { } target)
            {
                if (TryComp<TransformComponent>(target, out var targetXform))
                {
                    var targetMap = _xform.GetMapCoordinates(target, targetXform);
                    if (targetMap.MapId == currentPos.MapId)
                    {
                        // Simple lead: account for target grid velocity while the torpedo closes in.
                        var distance = Vector2.Distance(currentPos.Position, targetMap.Position);
                        var timeToIntercept = distance / MathF.Max(1f, guided.CurrentSpeed);
                        var targetVelocity = Vector2.Zero;
                        if (TryComp<PhysicsComponent>(target, out var targetBody))
                            targetVelocity = targetBody.LinearVelocity;

                        targetPos = new MapCoordinates(targetMap.Position + targetVelocity * timeToIntercept, targetMap.MapId);
                    }
                }
                else
                {
                    guided.SeekTarget = null;
                }
            }

            var desiredAngle = guided.LastDirection;
            if (targetPos is { } destination)
            {
                var delta = destination.Position - currentPos.Position;
                if (delta.LengthSquared() > 0.0001f)
                    desiredAngle = delta.ToWorldAngle();
            }

            var maxTurn = MathHelper.DegreesToRadians(guided.TurnRateDegrees) * frameTime;
            var angleDiff = Angle.ShortestDistance(guided.LastDirection, desiredAngle).Theta;
            var turn = Math.Clamp(angleDiff, -maxTurn, maxTurn);
            var newAngle = guided.LastDirection + new Angle(turn);
            guided.LastDirection = newAngle;

            if (TryComp<PhysicsComponent>(uid, out var body))
            {
                _physics.SetLinearVelocity(uid, newAngle.ToVec() * guided.CurrentSpeed, body: body);
                _physics.SetAngularVelocity(uid, 0f, body: body);
            }

            _xform.SetWorldRotation(uid, newAngle);

            if (TryComp<ProjectileComponent>(uid, out var projectile))
            {
                projectile.Angle = newAngle;
            }
        }
    }

    private bool TryGetValidSeekTarget(StrategicGuidedComponent guided, EntityUid? ownGrid, MapCoordinates currentPos, out EntityUid? target)
    {
        target = guided.SeekTarget;
        if (target is not { } uid || !Exists(uid) || !TryComp<TransformComponent>(uid, out var xform))
        {
            target = null;
            return false;
        }

        if (xform.GridUid != null && xform.GridUid == ownGrid)
        {
            target = null;
            return false;
        }

        var targetCoords = _xform.GetMapCoordinates(uid, xform);
        if (targetCoords.MapId != currentPos.MapId ||
            Vector2.Distance(targetCoords.Position, currentPos.Position) > guided.SeekRange)
        {
            target = null;
            return false;
        }

        return true;
    }

    private EntityUid? AcquireSeekTarget(StrategicGuidedComponent guided, EntityUid? ownGrid, MapCoordinates currentPos)
    {
        var bestDist = float.MaxValue;
        EntityUid? best = null;

        var query = EntityQueryEnumerator<ShuttleConsoleComponent, TransformComponent>();
        while (query.MoveNext(out var consoleUid, out _, out var consoleXform))
        {
            var actual = consoleXform.GridUid ?? consoleUid;
            if (actual == ownGrid || !Exists(actual))
                continue;

            if (!TryComp<TransformComponent>(actual, out var targetXform))
                continue;

            var targetPos = _xform.GetMapCoordinates(actual, targetXform);
            if (targetPos.MapId != currentPos.MapId)
                continue;

            var dist = Vector2.Distance(currentPos.Position, targetPos.Position);
            if (dist > guided.SeekRange || dist >= bestDist)
                continue;

            bestDist = dist;
            best = actual;
        }

        guided.SeekTarget = best;
        if (best != null)
            guided.AutoSeek = true;
        return best;
    }
}
