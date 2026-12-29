// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.GameStates;

namespace Content.Goobstation.Common.SpaceZone;

/// <summary>
/// Сетевое состояние эффектов вакуума: тишина, туман и глухота.
/// Сервер пишет, клиент читает (камера, оверлей, звук).
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class SpaceStatusComponent : Component
{
    /// <summary>В вакууме все звуки глушатся.</summary>
    [AutoNetworkedField] public bool Silenced;
    /// <summary>Баротравма ушей: до этого момента глухота + звон.</summary>
    [AutoNetworkedField] public TimeSpan DeafUntil;
    /// <summary>Адиабатический туман: до этого момента обзор 1 тайл.</summary>
    [AutoNetworkedField] public TimeSpan FogUntil;
}

/// <summary>Накопленная доза облучения (мЗв). Только сервер.</summary>
[RegisterComponent]
public sealed partial class SpaceDoseComponent : Component
{
    [DataField] public float DoseMsv;
    [DataField] public float NextEffectAt;
    [DataField] public float NextNoisePopupAt;
}

/// <summary>Свинцовая защита одежды. Множитель дозы (меньше = лучше). Голова и верхняя одежда перемножаются.</summary>
[RegisterComponent]
public sealed partial class SpaceRadiationShieldComponent : Component
{
    [DataField] public float Multiplier = 0.2f;
}

/// <summary>Затвор приварен вакуумной сваркой — оружие не стреляет (дубина).</summary>
[RegisterComponent]
public sealed partial class GunColdWeldedComponent : Component;

/// <summary>Оружие обработано вакуумной смазкой — иммунитет к холодной сварке.</summary>
[RegisterComponent]
public sealed partial class VacuumLubricatedComponent : Component;

/// <summary>Предмет-смазка. Использовать на оружии.</summary>
[RegisterComponent]
public sealed partial class VacuumLubricantComponent : Component
{
    [DataField] public int Uses = 3;
}

/// <summary>Створки шлюза сварились навечно.</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class ColdWeldedDoorComponent : Component;

/// <summary>Объект на орбите вокруг станции (мусор с памятью).</summary>
[RegisterComponent]
public sealed partial class OrbitalDebrisComponent : Component
{
    [ViewVariables] public TimeSpan Born;
}

/// <summary>Моб прижат давлением к пробоине (эффект пробки).</summary>
[RegisterComponent]
public sealed partial class BreachPluggedComponent : Component
{
    [ViewVariables] public EntityUid Plug;
    [ViewVariables] public EntityUid Grid;
    [ViewVariables] public Vector2i Tile;
    [ViewVariables] public float NextDamage;
    [ViewVariables] public float NextCheck;
}

/// <summary>Машина греется в вакууме без конвекции.</summary>
[RegisterComponent]
public sealed partial class VacuumHeatComponent : Component
{
    [DataField] public float Heat;
    [DataField] public float BurnAt;
}

