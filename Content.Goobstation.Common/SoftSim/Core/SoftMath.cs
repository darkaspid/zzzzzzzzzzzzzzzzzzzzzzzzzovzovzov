// SPDX-FileCopyrightText: 2026 SoftSim contributors
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Numerics;

namespace Content.Goobstation.Common.SoftSim.Core;

/// <summary>Engine-independent helpers. Units: sprite pixels and seconds unless noted.</summary>
public static class SoftMath
{
    public const float Step = 1f / 120f;
    public const float MaxFrame = 0.1f;

    public static Vector2 ClampLength(Vector2 v, float max)
    {
        var len = v.Length();
        return len > max && len > 0f ? v * (max / len) : v;
    }

    /// <summary>Frame-rate independent exponential smoothing factor.</summary>
    public static float Smoothing(float rate, float dt) => 1f - MathF.Exp(-rate * dt);

    /// <summary>
    /// Damped harmonic oscillator, semi-implicit Euler. <paramref name="freq"/> is in Hz,
    /// <paramref name="ratio"/> is the damping ratio (1 = critical).
    /// </summary>
    public static void Spring(ref Vector2 pos, ref Vector2 vel, Vector2 target, float freq, float ratio, float dt)
    {
        var w = MathF.Tau * freq;
        vel += (w * w * (target - pos) - 2f * ratio * w * vel) * dt;
        pos += vel * dt;
    }

    /// <summary>
    /// Air pressure gradient to a normalized wind vector (length 0..1). Neighbor order: N, S, E, W.
    /// A null neighbor is a blocked side. <paramref name="previous"/> is the tile pressure on the last sample:
    /// a sudden change produces a gust even after monstermos has already equalized the neighbors.
    /// </summary>
    public static Vector2 Wind(float center, float? n, float? s, float? e, float? w, float? previous, Vector2 lastDir)
    {
        var grad = new Vector2(
            (e is { } ep ? center - ep : 0f) - (w is { } wp ? center - wp : 0f),
            (n is { } np ? center - np : 0f) - (s is { } sp ? center - sp : 0f));

        const float deadZone = 0.5f; // kPa, numerical noise
        const float full = 40f;      // kPa difference that counts as a full gale

        var magnitude = grad.Length();
        var wind = magnitude > deadZone ? grad / magnitude * MathF.Min(1f, magnitude / full) : Vector2.Zero;

        if (previous is { } prev && MathF.Abs(center - prev) > 2f && lastDir != Vector2.Zero)
        {
            var gust = MathF.Min(1f, MathF.Abs(center - prev) / full);
            if (gust > wind.Length())
                wind = Vector2.Normalize(lastDir) * gust;
        }

        return wind;
    }
}
