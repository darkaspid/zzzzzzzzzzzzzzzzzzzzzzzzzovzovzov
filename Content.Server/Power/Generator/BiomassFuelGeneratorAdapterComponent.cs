// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Materials;
using Robust.Shared.Prototypes;

namespace Content.Server.Power.Generator;

/// <summary>
/// Wood-and-rice gasifier. Wood planks go through MaterialStorage, rice bushels into a separate hopper.
/// One fuel unit equals one wood plank.
/// </summary>
[RegisterComponent, Access(typeof(BiomassGeneratorSystem))]
public sealed partial class BiomassFuelGeneratorAdapterComponent : Component
{
    [DataField] public ProtoId<MaterialPrototype> WoodMaterial = "Wood";
    /// <summary>Material units in one plank.</summary>
    [DataField] public int UnitsPerPlank = 100;

    /// <summary>Fuel units given by one unit of the Rice reagent (a bushel holds 10u).</summary>
    [DataField] public float FuelPerRiceReagent = 0.04f;
    [DataField] public float MaxRice = 12f;
    [DataField] public float Rice;
    /// <summary>Burnable remainder of the plank currently in the firebox.</summary>
    [DataField] public float WoodBuffer;

    /// <summary>Ash pan fill, 0-100. At 100 the gasifier chokes.</summary>
    [DataField] public float Ash;
    [DataField] public float AshPerWood = 4f;
    [DataField] public float AshPerRice = 14f;

    [DataField] public float Temperature = 20f;
    [DataField] public float HeatTime = 18f;
    [DataField] public float CoolTime = 60f;

    [DataField] public float ColdStartChance = 0.35f;
    [DataField] public float HotStartChance = 0.75f;
    [DataField] public TimeSpan CleanTime = TimeSpan.FromSeconds(4);
}
