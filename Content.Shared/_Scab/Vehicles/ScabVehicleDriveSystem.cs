using System.Numerics;
using Content.Shared.Gravity;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Controllers;
using Robust.Shared.Physics.Systems;

namespace Content.Shared._Scab.Vehicles;

/// <summary>
/// Аркадное управление: W/S - газ/тормоз/задний ход, A/D - руль (зависит от скорости),
/// плавный руль, занос, накат. Предсказывается клиентом.
/// Без сцепления (нет гравитации / космос / дыра в полу) тяга и руль отключены - летим по инерции.
/// </summary>
public sealed partial class ScabVehicleDriveSystem : VirtualController
{
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedGravitySystem _gravity = default!;
    [Dependency] private SharedMapSystem _map = default!;

    private EntityQuery<InputMoverComponent> _input;

    public override void Initialize()
    {
        base.Initialize();
        _input = GetEntityQuery<InputMoverComponent>();
    }

    public override void UpdateBeforeSolve(bool prediction, float frameTime)
    {
        base.UpdateBeforeSolve(prediction, frameTime);

        var query = EntityQueryEnumerator<ScabVehicleDriveComponent, PhysicsComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var drive, out var body, out var xform))
        {
            Drive(uid, drive, body, xform, frameTime);
        }
    }

    private bool HasTraction(EntityUid uid, TransformComponent xform)
    {
        if (_gravity.IsWeightless(uid))
            return false;

        if (xform.GridUid is not { } grid || !TryComp<MapGridComponent>(grid, out var mapGrid))
            return false;

        if (_map.TryGetTileRef(grid, mapGrid, xform.Coordinates, out var tile) && tile.Tile.IsEmpty)
            return false;

        return true;
    }

    private void Drive(EntityUid uid, ScabVehicleDriveComponent drive, PhysicsComponent body,
        TransformComponent xform, float dt)
    {
        var throttle = 0f;
        var steerInput = 0f;

        if (drive.Driver is { } driver && !TerminatingOrDeleted(driver) && _input.TryComp(driver, out var input))
        {
            var b = input.HeldMoveButtons;
            if ((b & MoveButtons.Up) != 0) throttle += 1f;
            if ((b & MoveButtons.Down) != 0) throttle -= 1f;
            if ((b & MoveButtons.Left) != 0) steerInput += 1f;
            if ((b & MoveButtons.Right) != 0) steerInput -= 1f;
        }

        if (!HasTraction(uid, xform))
        {
            drive.SmoothSteer = 0f;
            drive.Momentum = 0f;
            if (body.AngularVelocity != 0f)
                _physics.SetAngularVelocity(uid, 0f, body: body);
            return;
        }

        // Страховка: с FixedRotation физика не даёт телу вращаться вообще - тогда руль «не работает».
        if (body.FixedRotation)
            _physics.SetFixedRotation(uid, false, body: body);

        var rot = _transform.GetWorldRotation(xform);
        var forward = rot.RotateVec(Vector2.UnitY);
        var right = rot.RotateVec(Vector2.UnitX);

        var vel = body.LinearVelocity;
        var vF = Vector2.Dot(vel, forward);
        var vL = Vector2.Dot(vel, right);

        var eff = Math.Clamp(drive.Efficiency, 0f, 1f);
        if (eff < 0.02f)
            throttle = 0f;

        var maxF = drive.MaxSpeed * eff;
        var maxR = drive.MaxReverseSpeed * eff;
        var accel = drive.Acceleration * eff;

        if (throttle > 0f)
        {
            vF += (vF < 0f ? drive.BrakeDecel : accel) * dt;
            vF = MathF.Min(vF, MathF.Max(maxF, vF > maxF ? vF - drive.RollingDrag * dt : 0f));
        }
        else if (throttle < 0f)
        {
            vF -= (vF > 0f ? drive.BrakeDecel : accel * 0.7f) * dt;
            vF = MathF.Max(vF, -maxR);
        }
        else
        {
            var drag = drive.RollingDrag * dt;
            vF = MathF.Abs(vF) <= drag ? 0f : vF - MathF.Sign(vF) * drag;
        }

        vL *= MathF.Exp(-drive.Grip * dt);

        drive.SmoothSteer += (steerInput - drive.SmoothSteer) * MathF.Min(1f, drive.SteerResponse * dt);

        var speedFactor = Math.Clamp(MathF.Abs(vF) / MathF.Max(drive.SteerSpeedRef, 0.1f), 0f, 1f);
        var highSpeed = 1f - 0.45f * Math.Clamp(MathF.Abs(vF) / MathF.Max(drive.MaxSpeed, 0.1f), 0f, 1f);
        // у самой остановки знак руля не должен прыгать между + и -
        var dirSign = vF < -0.4f ? -1f : 1f;
        // Колёсные поворачивают и с места (MinSteer - доля руля на нулевой скорости), дальше authority растёт до 1.
        // Гусеничные (PivotRate > 0) вертятся на месте за счёт PivotRate, ниже.
        var authority = drive.PivotRate > 0f ? speedFactor : drive.MinSteer + (1f - drive.MinSteer) * speedFactor;
        var angular = drive.SmoothSteer * drive.SteerRate * drive.SteerEfficiency * authority * highSpeed * dirSign;

        var absF = MathF.Abs(vF);
        if (absF >= drive.Momentum)
        {
            drive.Momentum = absF;
            drive.MomentumDir = vF >= 0f ? 1f : -1f;
        }
        else
        {
            drive.Momentum = MathF.Max(0f, drive.Momentum - 6f * dt);
        }

        if (drive.PivotRate > 0f)
        {
            // гусеницы: на малой скорости крутимся на месте, плавно переходя в обычный поворот
            angular += drive.SmoothSteer * drive.PivotRate * drive.SteerEfficiency * (1f - speedFactor);
        }

        _physics.SetLinearVelocity(uid, forward * vF + right * vL, body: body);
        _physics.SetAngularVelocity(uid, angular, body: body);
    }
}