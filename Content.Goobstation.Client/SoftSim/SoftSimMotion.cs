// SPDX-FileCopyrightText: 2026 SoftSim contributors
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Numerics;
using Content.Goobstation.Common.SoftSim.Core;

namespace Content.Goobstation.Client.SoftSim;

/// <summary>
/// Velocity and acceleration from interpolated positions relative to the parent, so a flying shuttle
/// does not shake everything aboard and predicted and remote entities behave the same.
/// </summary>
public struct SoftSimMotion
{
    private EntityUid _parent;
    private Vector2 _position;
    public Vector2 Velocity;
    public Vector2 Acceleration;

    public void Update(TransformComponent xform, float dt)
    {
        if (dt <= 0f)
            return;

        var delta = xform.LocalPosition - _position;
        var jumped = xform.ParentUid != _parent || delta.LengthSquared() > 4f; // teleport or reparent
        _parent = xform.ParentUid;
        _position = xform.LocalPosition;

        if (jumped)
        {
            Velocity = Acceleration = Vector2.Zero;
            return;
        }

        var previous = Velocity;
        var raw = SoftMath.ClampLength(delta / dt, 20f);
        Velocity = Vector2.Lerp(Velocity, raw, SoftMath.Smoothing(18f, dt));
        if (Velocity.LengthSquared() < 0.0025f)
            Velocity = Vector2.Zero;

        Acceleration = SoftMath.ClampLength((Velocity - previous) / MathF.Max(dt, 1f / 120f), 40f);
    }
}
