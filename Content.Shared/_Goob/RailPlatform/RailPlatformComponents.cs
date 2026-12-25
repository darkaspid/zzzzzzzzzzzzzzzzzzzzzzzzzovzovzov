using System.Numerics;
using Robust.Shared.GameObjects;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;
using Robust.Shared.Serialization.Manager.Attributes;

namespace Content.Shared._Goob.RailPlatform;

/// <summary>Рельс. Ось движения = поворот сущности + AxisDegrees (0 = вдоль X, 45 = диагональ NE).</summary>
[RegisterComponent]
public sealed partial class GoobRailComponent : Component
{
    [DataField] public float AxisDegrees;
}

/// <summary>Маркер станции: платформа плавно останавливается центром на этом тайле.</summary>
[RegisterComponent]
public sealed partial class GoobRailStopComponent : Component
{
    /// <summary>Название станции: показывается на консоли. Задаётся в маппере.</summary>
    [DataField] public string StationName = "Станция";
}

/// <summary>Вешается на грид платформы (дочерний грид рельсового грида).</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class GoobRailPlatformComponent : Component
{
    [DataField] public float MaxSpeed = 6f;
    [DataField] public float Accel = 1.6f;
    [DataField] public float BrakeDecel = 3.5f;
    [DataField] public float EmergencyDecel = 12f;
    /// <summary>Таран: урон за каждый м/с скорости (ушиб + структурный), порог скорости, замедление при ударе.</summary>
    [DataField] public float RamBlunt = 1000f;
    [DataField] public float RamStructural = 1000f;
    [DataField] public float RamMinSpeed = 0.5f;
    /// <summary>Обычный таран на рельсах: урон за 1 м/с скорости (с учётом массы груза). 1000/1000 - только при сходе с рельс.</summary>
    [DataField] public float RamBluntPerSpeed = 25f;
    [DataField] public float RamStructPerSpeed = 15f;

    /// <summary>Число ступеней тяги.</summary>
    public const int Notches = 5;
    /// <summary>Двигатель: нагрев за ступень тяги, охлаждение, порог возобновления, продувка.</summary>
    [DataField] public float HeatPerNotch = 1.8f;
    [DataField] public float EngineCool = 4f;
    [DataField] public float ResumeHeat = 40f;
    [DataField] public float VentRate = 25f;
    [DataField] public float VentDuration = 4f;
    [DataField] public float VentCooldown = 15f;
    /// <summary>Топливо: запас, расход за ступень тяги в секунду, заправка/ремонт на станции в секунду.</summary>
    [DataField] public float FuelMax = 100f;
    [DataField] public float FuelPerNotch = 0.35f;
    [DataField] public float RefuelRate = 10f;
    [DataField] public float RepairRate = 2f;
    [DataField] public float CoastDecel = 0.7f;
    /// <summary>Груз: сколько кг на борту удваивают инертность (разгон и торможение).</summary>
    [DataField] public float MassScale = 3000f;
    /// <summary>Автопилот-челнок: стоянка на станции, секунд.</summary>
    [DataField] public float Dwell = 6f;

    public float EffectiveMaxSpeed => MaxSpeed * (0.4f + 0.6f * Hull / 100f);
    /// <summary>Опорная точка платформы (центр) в координатах её грида.</summary>
    [DataField] public Vector2 Center = new(13.5f, 4.5f);
    /// <summary>Рельсовый грид, по которому едет платформа (движок не даёт parent grid→grid — платформа сосед на карте).</summary>
    [DataField] public EntityUid? RailGrid;

    public float Speed;          // со знаком, вдоль Heading
    public int Direction;        // -1 / 0 / 1
    public bool Emergency;
    public bool Lights;
    public bool Parked;
    /// <summary>Плавная тяга 0..Notches — задаётся слайдером на пульте.</summary>
    public float Throttle = 3f;
    public float EngineHeat;
    public bool EngineLocked;
    public float VentLeft;
    public TimeSpan NextVent;
    public float Fuel = 100f;
    public float Hull = 100f;
    public float LoadFactor = 1f;
    public float CargoMass;
    public GoobRailAutopilot Auto;
    public int ShuttleDir = 1;
    /// <summary>Автоведение: целевая станция (рельс с GoobRailStopComponent) и её имя для статуса.</summary>
    public EntityUid? RouteTarget;
    public string RouteName = string.Empty;
    public TimeSpan NextRoutePick;
    public TimeSpan DwellUntil;
    public bool AheadIsStop;
    public string Station = string.Empty;
    public TimeSpan NextCheck;
    public TimeSpan NextHorn;
    public bool WasMoving;
    public bool AtObstacle;
    public float Ahead = float.PositiveInfinity;   // расстояние до ближайшей обязательной остановки
    public Vector2 Heading;
    public TimeSpan NextRumble;
    public bool EndWarning;
    public TimeSpan NextEndWarning;
    /// <summary>Сход с рельс: свободный полёт с вращением и бесконечным разгоном.</summary>
    public bool Derailed;
    public Vector2 Vel;
    public float AngVel;
}

[Serializable, NetSerializable]
public enum GoobRailMode : byte { Drive, Weapon, Resource }

[Serializable, NetSerializable]
public enum GoobRailAutopilot : byte { Off, NextStop, Shuttle, Route }

[RegisterComponent]
public sealed partial class GoobRailConsoleComponent : Component
{
    [DataField] public GoobRailMode Mode = GoobRailMode.Drive;

    // сканер ресурсов
    [DataField] public float Range = 400f;
    [DataField] public string Target = "OreVein";
    [DataField] public int MaxResults = 8;
    [DataField] public float Cooldown = 4f;
    [DataField] public float ClusterRadius = 30f;

    public List<GoobScanEntry> Results = new();
    public TimeSpan NextScan;
}

[RegisterComponent]
public sealed partial class GoobRailPlatformSpawnerComponent : Component { }

/// <summary>
/// Часть платформы (стены, консоли, техника). Твёрдая для сущностей на гриде платформы
/// и призрак для всех остальных — иначе постройки платформы лупят по рельсовому гриду.
/// </summary>
[RegisterComponent]
public sealed partial class GoobRailPlatformPartComponent : Component { }

/// <summary>Прожектор платформы: включается с консоли управления.</summary>
[RegisterComponent]
public sealed partial class GoobRailSearchlightComponent : Component { }

/// <summary>Сигнальный маяк: горит, пока платформа движется.</summary>
[RegisterComponent]
public sealed partial class GoobRailBeaconComponent : Component { }

[RegisterComponent]
public sealed partial class GoobRailTurretComponent : Component
{
    [DataField] public float MaxArc = 85f;       // сектор обстрела в каждую сторону от носа, градусы
    [DataField] public float TurnSpeed = 150f;    // град/с
    [DataField] public int BurstSize = 150;
    [DataField] public float ShotDelay = 0.0222f;   // 45 выстр/с
    [DataField] public float HeatPerShot = 0.45f;   // нагрев за каждый выстрел
    [DataField] public float CoolRate = 14f;     // единиц/с
    [DataField] public float ResumeHeat = 35f;

    public float Aim;        // целевой угол (градусы, + = влево)
    public float Current;    // текущий угол
    public float Heat;
    public bool Overheated;
    public bool Firing;
    public bool Sweep;
    public int SweepDir = 1;
    public TimeSpan NextVent;
    public int BurstLeft;
    public EntityUid FireUser;
    public TimeSpan NextShot;
    /// <summary>Дальность захвата цели, стартовый разброс (градусы), время полной наводки (с).</summary>
    [DataField] public float Range = 40f;
    [DataField] public float MaxSpread = 30f;
    [DataField] public float FocusTime = 4f;
    public EntityUid? Target;
    public float Focus;
    public float ShotBudget;
    /// <summary>Боепитание: магазин, запас, время перезарядки, пополнение запаса на станции (в секунду).</summary>
    [DataField] public int MagazineSize = 900;
    [DataField] public float ReserveMax = 5400f;
    [DataField] public float ReloadTime = 5f;
    [DataField] public float ResupplyRate = 250f;
    public int Ammo = 900;
    public float Reserve = 5400f;
    public float ReloadLeft;
    public TimeSpan NextAcquire;
}

[Serializable, NetSerializable]
public enum GoobRailUiKey : byte { Key }

[Serializable, NetSerializable]
public enum GoobRailTurretVisuals : byte { State }

[Serializable, NetSerializable]
public enum GoobRailTurretState : byte { Idle, Fire, Hot }

[Serializable, NetSerializable]
public enum GoobRailLampVisuals : byte { On }

[Serializable, NetSerializable]
public enum GoobRailLampLayers : byte { Base }

[Serializable, NetSerializable]
public enum GoobRailTurretLayers : byte { Base }

[Serializable, NetSerializable]
public enum GoobRailAction : byte
{
    Forward, Reverse, Stop, Emergency,
    AimDelta, AimCenter, FireToggle, Burst,
    Scan,
    LightsToggle,
    ThrottleSet, DoorToggle, RouteSelect,
    VentEngine, ParkToggle, Horn, AutoCycle,
    SweepToggle, BurstCycle, VentTurret,
    RangeCycle, Reload
}

[Serializable, NetSerializable]
public sealed class GoobRailActionMsg : BoundUserInterfaceMessage
{
    public GoobRailAction Action;
    public float Value;

    public GoobRailActionMsg(GoobRailAction action, float value = 0f)
    {
        Action = action;
        Value = value;
    }
}

[Serializable, NetSerializable]
public sealed class GoobStationEntry
{
    public string Name = string.Empty;
    public float Distance;
    public bool Selected;
}

[Serializable, NetSerializable]
public sealed class GoobDoorEntry
{
    public string Label = string.Empty;
    /// <summary>0 — закрыта, 1 — открыта, 2 — в движении.</summary>
    public byte State;
}

[Serializable, NetSerializable]
public sealed class GoobScanEntry
{
    public float Bearing;   // компас, 0 = север, по часовой
    public float Distance;
    public int Count;

    public GoobScanEntry(float bearing, float distance, int count)
    {
        Bearing = bearing;
        Distance = distance;
        Count = count;
    }
}

[Serializable, NetSerializable]
public sealed class GoobRailConsoleState : BoundUserInterfaceState
{
    public GoobRailMode Mode;
    public bool Linked;
    public string Status = string.Empty;

    // платформа
    public float Speed;
    public float MaxSpeed;
    public float Ahead;
    public bool Lights;
    public float Throttle;
    public int Notches;
    public List<GoobStationEntry> Stations = new();
    public List<GoobDoorEntry> Doors = new();
    public float EngineHeat;
    public bool EngineLocked;
    public float EngineVentCd;
    public float Fuel;
    public float FuelMax;
    public float Hull;
    public bool Parked;
    public GoobRailAutopilot Auto;
    public string Station = string.Empty;
    public float LoadFactor;
    public float CargoMass;
    public float EffMax;
    public bool Sweep;
    public int BurstSize;
    public float VentCd;

    // турель
    public float Aim;
    public float Current;
    public float Heat;
    public bool Overheated;
    public bool Firing;

    public float Focus;
    public int Ammo;
    public int MagazineSize;
    public int Reserve;
    public float ReloadLeft;

    // сканер
    public float Range;
    public float CooldownLeft;
    public List<GoobScanEntry> Scan = new();
}
