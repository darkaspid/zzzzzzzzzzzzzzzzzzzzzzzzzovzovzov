// SPDX-FileCopyrightText: 2026 SoftSim contributors
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Numerics;

namespace Content.Goobstation.Common.SoftSim.Core;

/// <summary>
/// Skeletal chain for worn cloth. Bone 0 is pinned to the shoulders, bones 1..3 go down to the hem.
/// Every bone chases its parent with its own spring, so the hem lags and overshoots.
/// </summary>
public sealed class BoneChain
{
    public const int Bones = 4;
    private const float MaxOffset = 9f;

    public readonly Vector2[] Offset = new Vector2[Bones];
    private readonly Vector2[] _velocity = new Vector2[Bones];
    private float _accumulator;

    public float Phase { get; private set; }
    public float Flare { get; private set; }
    public float Flutter { get; private set; }
    public float Lift { get; private set; }

    /// <param name="dt">Frame time.</param>
    /// <param name="velocity">Wearer velocity in screen space, tiles/s.</param>
    /// <param name="wind">Normalized wind in screen space.</param>
    public void Update(float dt, Vector2 velocity, Vector2 wind)
    {
        dt = Math.Clamp(dt, 0f, SoftMath.MaxFrame);
        var air = wind * 6f - velocity; // apparent wind
        var strength = MathF.Min(1f, air.Length() / 3.5f);

        Flare = float.Lerp(Flare, strength * 0.6f, SoftMath.Smoothing(7f, dt)); // extra width at the hem
        Flutter = float.Lerp(Flutter, strength * 2.4f, SoftMath.Smoothing(7f, dt));
        Lift = float.Lerp(Lift, strength * 3.5f, SoftMath.Smoothing(5f, dt));
        Phase = (Phase + dt * (8f + 10f * strength)) % MathF.Tau;

        // Vertical trailing is weaker: seen from above the hem mostly lifts.
        var drag = SoftMath.ClampLength(new Vector2(air.X, air.Y * 0.5f) * 2f, MaxOffset);

        _accumulator += dt;
        while (_accumulator >= SoftMath.Step)
        {
            _accumulator -= SoftMath.Step;
            for (var i = 1; i < Bones; i++)
            {
                var target = Offset[i - 1] + drag / (Bones - 1);
                SoftMath.Spring(ref Offset[i], ref _velocity[i], target, 3.2f - i * 0.45f, 0.25f, SoftMath.Step);
                Offset[i] = SoftMath.ClampLength(Offset[i], MaxOffset);
            }
        }
    }

    public bool IsAtRest()
    {
        if (Flutter > 0.1f || Flare > 0.02f || Lift > 0.2f)
            return false;

        for (var i = 1; i < Bones; i++)
        {
            if (Offset[i].LengthSquared() > 0.02f || _velocity[i].LengthSquared() > 0.25f)
                return false;
        }

        return true;
    }
}
