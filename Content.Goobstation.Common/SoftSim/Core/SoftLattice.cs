// SPDX-FileCopyrightText: 2026 SoftSim contributors
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Numerics;

namespace Content.Goobstation.Common.SoftSim.Core;

/// <summary>
/// 3x3 spring lattice over a sprite. Index = row * 3 + column, row 0 is the bottom.
/// Each node stores a displacement from rest in sprite pixels.
/// </summary>
public sealed class SoftLattice
{
    public const int Count = 9;

    public readonly Vector2[] Offset = new Vector2[Count];
    private readonly Vector2[] _velocity = new Vector2[Count];
    private readonly Vector2[] _next = new Vector2[Count];
    private float _accumulator;
    private float _phase;

    /// <summary>
    /// Advances the simulation.
    /// </summary>
    /// <param name="p">Material description.</param>
    /// <param name="dt">Frame time in seconds.</param>
    /// <param name="acceleration">Acceleration of the body in screen space, tiles/s².</param>
    /// <param name="wind">Normalized wind in screen space.</param>
    public void Update(in LatticeProfile p, float dt, Vector2 acceleration, Vector2 wind)
    {
        dt = Math.Clamp(dt, 0f, SoftMath.MaxFrame);
        _accumulator += dt;
        _phase = (_phase + dt * (4f + 8f * wind.Length())) % (MathF.Tau * 100f);

        while (_accumulator >= SoftMath.Step)
        {
            _accumulator -= SoftMath.Step;
            Substep(p, acceleration, wind);
        }
    }

    private void Substep(in LatticeProfile p, Vector2 acceleration, Vector2 wind)
    {
        var strength = wind.Length();

        for (var i = 0; i < Count; i++)
        {
            var weight = p.Weight(i);
            if (weight <= 0f)
            {
                Offset[i] = Vector2.Zero;
                _velocity[i] = Vector2.Zero;
                continue;
            }

            // Steady state for a constant load: inertia lags behind, wind pushes along.
            var target = (-acceleration * p.Inertia + wind * p.WindScale) * weight;

            // Travelling wave: cloth in a stream never holds still.
            if (strength > 0.02f && p.Ripple > 0f)
            {
                var wave = MathF.Sin(_phase - i % 3 * 1.7f + i / 3 * 1.1f) * p.Ripple * strength * weight;
                var across = new Vector2(-wind.Y, wind.X) / strength;
                target += across * wave;
            }

            // Neighbor coupling spreads a local poke through the material.
            var average = Vector2.Zero;
            var neighbors = 0;
            var col = i % 3;
            var row = i / 3;
            if (col > 0) { average += Offset[i - 1]; neighbors++; }
            if (col < 2) { average += Offset[i + 1]; neighbors++; }
            if (row > 0) { average += Offset[i - 3]; neighbors++; }
            if (row < 2) { average += Offset[i + 3]; neighbors++; }
            _velocity[i] += (average / neighbors - Offset[i]) * p.Coupling * SoftMath.Step;

            var pos = Offset[i];
            SoftMath.Spring(ref pos, ref _velocity[i], target, p.Frequency, p.Damping, SoftMath.Step);
            _next[i] = SoftMath.ClampLength(pos, p.MaxOffset);
        }

        for (var i = 0; i < Count; i++)
        {
            if (p.Weight(i) > 0f)
                Offset[i] = _next[i];
        }
    }

    /// <summary>Adds velocity (px/s) to every node, scaled by the material weights.</summary>
    public void Impulse(in LatticeProfile p, Vector2 velocity)
    {
        for (var i = 0; i < Count; i++)
            _velocity[i] += velocity * p.Weight(i);
    }

    /// <summary>Local push, e.g. a foot on a body bag. <paramref name="point"/> is in 0..1 sprite space.</summary>
    public void Poke(in LatticeProfile p, Vector2 point, Vector2 velocity)
    {
        for (var i = 0; i < Count; i++)
        {
            var node = new Vector2(i % 3, i / 3) * 0.5f;
            var falloff = MathF.Max(0f, 1f - Vector2.Distance(node, point) * 1.6f);
            _velocity[i] += velocity * falloff * p.Weight(i);
        }
    }

    /// <summary>
    /// Offsets to render: soft bodies keep their volume, so horizontal stretch squeezes vertically and vice versa.
    /// </summary>
    public void Resolve(in LatticeProfile p, Vector2[] output)
    {
        Array.Copy(Offset, output, Count);
        if (p.VolumePreservation <= 0f)
            return;

        var stretchX = (Offset[5].X - Offset[3].X) * p.VolumePreservation;
        var stretchY = (Offset[7].Y - Offset[1].Y) * p.VolumePreservation;
        for (var i = 0; i < Count; i++)
        {
            var side = new Vector2(i % 3 - 1, i / 3 - 1);
            output[i] -= new Vector2(side.X * stretchY, side.Y * stretchX) * 0.5f;
            output[i] = SoftMath.ClampLength(output[i], p.MaxOffset);
        }
    }

    public bool IsAtRest()
    {
        for (var i = 0; i < Count; i++)
        {
            if (Offset[i].LengthSquared() > 0.01f || _velocity[i].LengthSquared() > 0.25f)
                return false;
        }

        return true;
    }

    public void Reset()
    {
        Array.Clear(Offset);
        Array.Clear(_velocity);
        _accumulator = 0f;
    }
}
