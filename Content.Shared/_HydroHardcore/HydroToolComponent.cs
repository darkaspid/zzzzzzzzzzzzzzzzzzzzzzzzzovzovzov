namespace Content.Shared._HydroHardcore;

public enum HydroToolKind : byte
{
    Analyzer, PollinationBrush, Secateurs, Aerator, Trellis, StickyTrap, Ladybugs, PredatoryMites
}

/// <summary>Инструмент гидропоники. Лежит в Shared, чтобы клиент знал компонент из YAML.</summary>
[RegisterComponent]
public sealed partial class HydroToolComponent : Component
{
    [DataField(required: true)]
    public HydroToolKind Kind;

    [DataField]
    public bool Consumable;

    /// <summary>Болезнь, налипшая на лезвия секатора.</summary>
    [ViewVariables]
    public byte Contamination;
}
