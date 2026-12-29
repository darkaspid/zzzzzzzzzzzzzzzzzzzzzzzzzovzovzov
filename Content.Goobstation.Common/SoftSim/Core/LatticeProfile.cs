// SPDX-FileCopyrightText: 2026 SoftSim contributors
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;

namespace Content.Goobstation.Common.SoftSim.Core;

public enum SoftSimKind : byte
{
    Item,
    Furniture,
    SoftBag,
    Flag,
    Curtain,
    Banner,
    Cloth,
}

/// <summary>Material of a <see cref="SoftLattice"/>.</summary>
/// <param name="Frequency">Natural frequency, Hz.</param>
/// <param name="Damping">Damping ratio.</param>
/// <param name="Inertia">Pixels of lag per tile/s² of acceleration.</param>
/// <param name="WindScale">Pixels of deflection in a full gale.</param>
/// <param name="Ripple">Flutter amplitude in pixels.</param>
/// <param name="Coupling">Strength of neighbor smoothing.</param>
/// <param name="VolumePreservation">0..1.</param>
/// <param name="MaxOffset">Hard limit, keeps the image inside the post-shader padding.</param>
/// <param name="Rows">Weight of bottom, middle and top rows (x, y, z).</param>
/// <param name="CenterBoost">Extra weight of the middle column.</param>
public readonly record struct LatticeProfile(
    float Frequency,
    float Damping,
    float Inertia,
    float WindScale,
    float Ripple,
    float Coupling,
    float VolumePreservation,
    float MaxOffset,
    Vector3 Rows,
    float CenterBoost = 0f)
{
    public float Weight(int i)
    {
        var row = i / 3;
        var weight = row == 0 ? Rows.X : row == 1 ? Rows.Y : Rows.Z;
        return i % 3 == 1 && weight > 0f ? weight + CenterBoost : weight;
    }

    public static LatticeProfile For(SoftSimKind kind) => kind switch
    {
        // Small, stiff: a quick tilt and settle.
        SoftSimKind.Item => new(5.5f, 0.35f, 0.18f, 1.6f, 0.5f, 40f, 0.6f, 3.8f, new(0.25f, 0.6f, 1f)),
        // Heavy and rigid: feet stay planted, the top sways.
        SoftSimKind.Furniture => new(4.5f, 0.4f, 0.13f, 0f, 0f, 120f, 0.25f, 3.5f, new(0f, 0.45f, 1f)),
        // Loose sack: slow, wobbly, bulges.
        SoftSimKind.SoftBag => new(2.8f, 0.18f, 0.32f, 1.2f, 0.4f, 90f, 0.9f, 3.9f, new(0.7f, 0.8f, 0.7f), 0.3f),
        // Hung from the top edge.
        SoftSimKind.Flag => new(2.2f, 0.20f, 0.10f, 3.8f, 1.8f, 50f, 0f, 3.9f, new(1f, 0.55f, 0f)),
        // Heavy drape on a rail: the middle billows the most.
        SoftSimKind.Curtain => new(1.6f, 0.30f, 0.09f, 3.8f, 1.2f, 70f, 0f, 3.9f, new(0.85f, 0.7f, 0f), 0.2f),
        // Cross-bar on a pole: only the fabric in between moves.
        SoftSimKind.Banner => new(2f, 0.25f, 0.08f, 3.6f, 1.5f, 45f, 0f, 3.8f, new(0.25f, 1f, 0f)),
        _ => new(2.6f, 0.35f, 0.12f, 3f, 0.9f, 0f, 0f, 3.5f, new(1f, 0.5f, 0f)),
    };
}
