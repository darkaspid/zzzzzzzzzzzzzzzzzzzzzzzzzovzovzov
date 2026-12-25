using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._Goobstation.Ussp;

/// <summary>Владелец умеет создавать сталиниум и возводить стены. Выдаётся через "Покарать".</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class StaliniumCreatorComponent : Component
{
    [DataField]
    public EntProtoId CreateAction = "ActionCreateStalinium";

    [DataField]
    public EntProtoId WallAction = "ActionRaiseStaliniumWall";

    [DataField]
    public EntityUid? CreateActionEntity;

    [DataField]
    public EntityUid? WallActionEntity;

    [DataField]
    public EntProtoId SheetPrototype = "SheetStalinium1";

    [DataField]
    public EntProtoId WallPrototype = "WallStalinium";

    /// <summary>Сколько листов за одно использование.</summary>
    [DataField]
    public int Amount = 5;

    /// <summary>Сколько листов возвращается при разборе стены.</summary>
    [DataField]
    public int Refund = 2;
}

[RegisterComponent, NetworkedComponent]
public sealed partial class StaliniumWallComponent : Component;

/// <summary>Маркер формы СССП (комбинезон или шинель).</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class UsspUniformComponent : Component;

/// <summary>Источник боевого духа.</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class UsspBannerComponent : Component
{
    [DataField]
    public float Radius = 4f;
}

[RegisterComponent, NetworkedComponent]
public sealed partial class UsspDeployableFlagComponent : Component
{
    [DataField]
    public EntProtoId Planted = "FlagUSSPPlanted";
}

[RegisterComponent, NetworkedComponent]
public sealed partial class UsspPlantedFlagComponent : Component
{
    [DataField]
    public EntProtoId Item = "FlagUSSP";
}

/// <summary>Временный бонус скорости рядом с флагом.</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class UsspMoraleComponent : Component
{
    public const float SpeedModifier = 1.15f;

    [ViewVariables]
    public TimeSpan ExpiresAt;
}
