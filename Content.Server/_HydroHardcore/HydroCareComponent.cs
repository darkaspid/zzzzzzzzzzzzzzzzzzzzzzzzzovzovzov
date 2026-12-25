namespace Content.Server._HydroHardcore;

public enum HydroDisease : byte { None, RootRot, PowderyMildew, GrayMold, Rust, Blight }
public enum HydroPest : byte { None, Aphids, SpiderMites, Whitefly, Thrips }

/// <summary>Расширенное состояние лотка. Вешается системой на каждый PlantHolder.</summary>
[RegisterComponent]
public sealed partial class HydroCareComponent : Component
{
    // Среда корней. Переживает смену растения.
    [DataField] public float Ph = 6.3f;
    [DataField] public float Nitrogen = 70f;
    [DataField] public float Phosphorus = 70f;
    [DataField] public float Potassium = 70f;
    [DataField] public float Micro = 70f;
    [DataField] public float Salinity = 10f;
    [DataField] public float Oxygen = 90f;
    [DataField] public float Humidity = 60f;

    // Здоровье растения.
    [DataField] public HydroDisease Disease;
    [DataField] public float DiseaseLevel;
    [DataField] public HydroPest Pest;
    [DataField] public float PestSeverity;
    [DataField] public float FungicideResistance;
    [DataField] public float InsecticideResistance;

    // Агротехника.
    [DataField] public float Overgrowth;
    [DataField] public bool Trellis;
    [DataField] public bool Pollinated;
    [DataField] public float StickyTrap;
    [DataField] public float Stress;
    [DataField] public float Fatigue;
    [DataField] public string? PlantedSpecies;
    [DataField] public string? PreviousSpecies;

    [ViewVariables] public float LastLight;
    [ViewVariables] public float LastWater;
    [ViewVariables] public bool WasHarvestReady;
    [ViewVariables] public TimeSpan NextPoll;
    [ViewVariables] public TimeSpan NextCycle;
    [ViewVariables] public TimeSpan NextToolUse;
}
