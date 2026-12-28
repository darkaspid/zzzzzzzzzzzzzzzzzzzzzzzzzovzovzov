// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Shared.DoAfter;
using Robust.Shared.Serialization;

namespace Content.Shared.Power.Generator;

/// <summary>Cosmetic description of a generator's control panel.</summary>
[RegisterComponent]
public sealed partial class GeneratorPanelComponent : Component
{
    [DataField] public string Model = "P.A.C.M.A.N.";
    [DataField] public Color Paint = Color.FromHex("#4a4f55");
    [DataField] public Color Accent = Color.FromHex("#ff9a2e");
    /// <summary>0-1: how rusty the panel looks.</summary>
    [DataField] public float Wear;
}

public enum GeneratorEffectStyle : byte
{
    Plasma,
    Radiation,
    Combustion,
    Biomass,
}

/// <summary>Client-side running effects: smoke, fire, sparks, arcs, glow, vibration.</summary>
[RegisterComponent]
public sealed partial class GeneratorEffectsComponent : Component
{
    [DataField] public GeneratorEffectStyle Style = GeneratorEffectStyle.Combustion;
    /// <summary>Exhaust position relative to the sprite centre, in tiles, screen-aligned.</summary>
    [DataField] public Vector2 Exhaust = new(-0.32f, -0.25f);
    [DataField] public Color SmokeColor = Color.Gray;
    [DataField] public float SmokeRate = 4f;
    [DataField] public Color SparkColor = Color.Orange;
    [DataField] public float SparkRate;
    [DataField] public float HuskRate;
    [DataField] public float Shake = 0.02f;
    [DataField] public float LightEnergy = 1f;
    /// <summary>Average backfires per second.</summary>
    [DataField] public float BackfireRate;

    // Runtime only.
    public float SmokeAcc, SparkAcc, HuskAcc;
    public bool WasRunning;
}

[Serializable, NetSerializable]
public sealed class PortableGeneratorCleanAshMessage : BoundUserInterfaceMessage;

[Serializable, NetSerializable]
public sealed partial class GeneratorCleanAshDoAfterEvent : SimpleDoAfterEvent;
