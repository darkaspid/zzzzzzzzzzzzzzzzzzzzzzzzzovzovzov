using Content.Shared.DoAfter;
using Robust.Shared.GameStates;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;
using Robust.Shared.ViewVariables;

namespace Content.Shared._Upgrade;

[Serializable, NetSerializable]
public enum UpgradeMachineVisuals : byte { Mode }

[Serializable, NetSerializable]
public enum UpgradeMachineMode : byte { Off, Idle, Charging, Working, EmagCharging, EmagWorking, EmagIdle }

/// <summary>Пороги суммарного уровня модулей, открывающие новые функции.</summary>
public static class UpgradeFeatures
{
    public const int Glow = 10;        // подсветка корпуса
    public const int AutoRepair = 25;  // самолечение
    public const int Overclock = 50;   // разгон (+25% эффективности, искрит)
    public const int Quantum = 90;     // квантовое охлаждение: не искрит, вдвое меньше энергии
}

// ---------------------------------------------------------------- комплектующие и апгрейды
/// <summary>13 типов комплектующих. Каждый даёт своё: диоды — стабильность, транзисторы — скорость и т.д.</summary>
[Serializable, NetSerializable]
public enum PartKind : byte { Diode, Transistor, Thyristor, Chip, Mcu, Resistor, Capacitor, Inductor, Transformer, Fuse, Resonator, Connector, Matter }

/// <summary>«Божественные» функции тиров 15-20: машина получает то, чего у неё не было.</summary>
[Flags]
public enum UpgradeFlags : ushort
{
    None = 0,
    NoPower = 1,        // резистор: сверхпроводник — работает без питания
    Invulnerable = 2,   // диод: корпус мгновенно самовосстанавливается
    Duplicate = 4,      // транзистор: дублирует выход
    Salvo = 8,          // тиристор: второй залп/цикл подряд
    AutoRun = 16,       // микросхема: машина работает сама
    Unbound = 32,       // микроконтроллер: любые модули без «ступеней» и провалов
    TimeWarp = 64,      // конденсатор: искажение времени
    Aura = 128,         // катушка: чинит соседние машины
    Overdrive = 256,    // трансформатор: форсаж без доплаты энергией
    ZeroHeat = 512,     // предохранитель: ни искр, ни провалов калибровки
    Piercing = 1024,    // резонатор: ослабляет преграды
    Infinite = 2048,    // ёмкость материи: почти бесконечный расход
}

public sealed class UpgradeStats
{
    public static readonly UpgradeStats Default = new();

    public float Speed = 1f;        // скорость циклов
    public float Power = 1f;        // множитель потребляемой энергии
    public float Yield = 1f;        // выход/сила результата
    public float Magnitude = 1f;    // сила эффекта (пушки)
    public float Reach = 1f;        // дальность
    public float Charge = 1f;       // множитель времени зарядки/подготовки (меньше — быстрее)
    public float Cooldown = 1f;     // множитель перезарядки
    public float Resource = 1f;     // множитель расхода ресурса
    public float Repair = 0f;       // доля урона, чинимая каждую секунду
    public float Stability = 0f;    // стабильность (отрицательная — искрит)
    public float FailMult = 1f;     // множитель шанса провала установки
    public int Slots = 0;           // дополнительные слоты
    public float AuraRange = 0f;
    public UpgradeFlags Flags;
    public bool Has(UpgradeFlags f) => (Flags & f) != 0;
}

public static class UpgradeMath
{
    public static readonly string[] KindNames =
    {
        "Диод", "Транзистор", "Тиристор", "Микросхема", "Микроконтроллер", "Резистор", "Конденсатор",
        "Катушка индуктивности", "Трансформатор", "Предохранитель", "Резонатор", "Разъём", "Ёмкость материи",
    };

    public static int Encode(PartKind k, int tier) => (int) k * 100 + tier;
    public static PartKind KindOf(int v) => (PartKind) (v / 100);
    public static int TierOf(int v) => v % 100;

    /// <summary>Кривая качества: 1-5 (XVIII-XXI вв.) — хлам, 6-14 — технологии, 15-20 — артефакты.</summary>
    public static float Q(int t)
    {
        if (t <= 5) return t switch { 1 => -0.6f, 2 => -0.3f, 3 => 0f, 4 => 0.2f, _ => 0.4f };
        if (t <= 14) return 0.5f + (t - 6) * 0.1f;
        return 1.6f + (t - 15) * 0.2f;
    }

    public static void Apply(PartKind k, int t, UpgradeStats s)
    {
        var q = Q(t);
        var god = t >= 15;
        switch (k)
        {
            case PartKind.Diode:
                s.Stability += 0.15f * q;
                if (god) s.Flags |= UpgradeFlags.Invulnerable;
                break;
            case PartKind.Transistor:
                s.Speed += 0.10f * q;
                if (god) s.Flags |= UpgradeFlags.Duplicate;
                break;
            case PartKind.Thyristor:
                s.Cooldown *= 1f - 0.10f * q;
                if (god) s.Flags |= UpgradeFlags.Salvo;
                break;
            case PartKind.Chip:
                s.Yield += 0.12f * q;
                if (god) s.Flags |= UpgradeFlags.AutoRun;
                break;
            case PartKind.Mcu:
                s.FailMult *= 1f - 0.06f * q;
                if (god) s.Flags |= UpgradeFlags.Unbound;
                break;
            case PartKind.Resistor:
                s.Power *= 1f - 0.10f * q;
                if (god) s.Flags |= UpgradeFlags.NoPower;
                break;
            case PartKind.Capacitor:
                s.Charge *= 1f - 0.10f * q;
                if (god) s.Flags |= UpgradeFlags.TimeWarp;
                break;
            case PartKind.Inductor:
                s.Reach += 0.10f * q;
                s.Magnitude += 0.06f * q;
                if (god) { s.Flags |= UpgradeFlags.Aura; s.AuraRange = 4f + (t - 15); }
                break;
            case PartKind.Transformer:
                s.Yield += 0.10f * q;
                s.Power *= 1f + 0.05f * Math.Max(q, 0.3f);
                if (god) s.Flags |= UpgradeFlags.Overdrive;
                break;
            case PartKind.Fuse:
                s.Repair += 0.012f * Math.Max(q, 0f);
                s.Stability += 0.10f * q;
                s.FailMult *= 1f - 0.08f * q;
                if (god) { s.Flags |= UpgradeFlags.ZeroHeat; s.Repair += 0.03f; }
                break;
            case PartKind.Resonator:
                s.Magnitude += 0.12f * q;
                if (god) s.Flags |= UpgradeFlags.Piercing;
                break;
            case PartKind.Connector:
                s.Slots += t <= 2 ? 0 : 1 + (t - 3) / 4;
                if (god) s.Slots += 2;
                break;
            case PartKind.Matter:
                s.Resource *= 1f - 0.10f * q;
                if (god) s.Flags |= UpgradeFlags.Infinite;
                break;
        }
    }

    /// <summary>Второй проход: множители «божественных» функций, зависящие от тира.</summary>
    public static void ApplyGod(PartKind k, int t, UpgradeStats s)
    {
        if (t < 15) return;
        switch (k)
        {
            case PartKind.Transistor: s.Yield *= t >= 20 ? 3f : t >= 18 ? 2.5f : 2f; break;
            case PartKind.Capacitor: s.Speed *= t >= 20 ? 3f : t >= 18 ? 2f : 1.5f; s.Charge *= 0.5f; break;
            case PartKind.Transformer: s.Speed *= 1.3f + 0.04f * (t - 15); s.Yield *= 1.3f + 0.04f * (t - 15); break;
        }
    }

    public static void Finish(UpgradeStats s)
    {
        s.Speed = Math.Max(0.3f, s.Speed);
        s.Power = Math.Clamp(s.Power, 0.05f, 3f);
        s.Yield = Math.Max(0.3f, s.Yield);
        s.Magnitude = Math.Max(0.3f, s.Magnitude);
        s.Reach = Math.Max(0.4f, s.Reach);
        s.Charge = Math.Clamp(s.Charge, 0.05f, 2f);
        s.Cooldown = Math.Clamp(s.Cooldown, 0.1f, 2f);
        s.Resource = Math.Clamp(s.Resource, 0.02f, 3f);
        s.FailMult = Math.Clamp(s.FailMult, 0.05f, 2f);
        s.Stability = Math.Clamp(s.Stability, -0.7f, 3f);
    }
}

[RegisterComponent]
public sealed partial class UpgradePartComponent : Component
{
    [DataField(required: true)] public PartKind Kind;
    [DataField(required: true)] public int Tier = 1;
}

[RegisterComponent]
public sealed partial class UpgradableMachineComponent : Component
{
    public const int MaxTier = 20;

    [DataField] public int BaseSlots = 6;
    /// <summary>Компоненты в виде тип*100 + тир (см. UpgradeMath). Один тип — один раз.</summary>
    [DataField] public List<int> Installed = new();

    [ViewVariables] public UpgradeStats Stats = new();
    [ViewVariables] public float BaseLoad = -1f;
    [ViewVariables] public TimeSpan NextTick;
    /// <summary>Подсветку создали мы (а не прототип) — значит, мы же её и убираем.</summary>
    [ViewVariables] public bool GlowOwned;
    [ViewVariables] public bool GlowOn;

    public float Efficiency => Stats.Speed;
    public int SlotCount => BaseSlots + Stats.Slots;

    public int Total()
    {
        var t = 0;
        foreach (var i in Installed) t += UpgradeMath.TierOf(i);
        return t;
    }

    public int Highest()
    {
        var h = 0;
        foreach (var i in Installed) h = Math.Max(h, UpgradeMath.TierOf(i));
        return h;
    }
}

/// <summary>Поднимается на машине после любого изменения набора модулей. Подписывайтесь, чтобы усиливать свои машины.</summary>
public sealed class MachineUpgradeRefreshEvent : EntityEventArgs
{
    public readonly float Efficiency;
    public readonly int Total;
    public MachineUpgradeRefreshEvent(float efficiency, int total) { Efficiency = efficiency; Total = total; }
}

[Serializable, NetSerializable] public sealed partial class UpgradeInstallDoAfterEvent : SimpleDoAfterEvent { }
[Serializable, NetSerializable] public sealed partial class UpgradeRemoveDoAfterEvent : SimpleDoAfterEvent { }

// ---------------------------------------------------------------- Деградолат
[RegisterComponent]
public sealed partial class DegradolatComponent : Component
{
    [DataField] public string ChamberId = "degradolat_chamber";
    [DataField] public float BaseProcessSeconds = 12f;
    [DataField] public EntProtoId ScrapProto = "DegradolatScrap";
    [DataField] public EntProtoId TearProto = "ClownTear";
    [ViewVariables] public TimeSpan? FinishAt;
    [ViewVariables] public TimeSpan NextTick;
}

[Serializable, NetSerializable] public sealed partial class DegradolatLoadDoAfterEvent : SimpleDoAfterEvent { }

[Prototype]
public sealed partial class DegradolatRecipePrototype : IPrototype
{
    [IdDataField] public string ID { get; private set; } = default!;
    [DataField(required: true)] public EntProtoId Source;
    [DataField] public Dictionary<EntProtoId, int> Products = new();
}

// ---------------------------------------------------------------- Бюрократомат
[RegisterComponent]
public sealed partial class BureaucratomatComponent : Component
{
    [DataField] public int Pages = 14;
    [DataField] public string ChamberId = "bureau_chamber";
    [DataField] public EntProtoId PaperProto = "PaperBureau";
    [DataField] public float PrintInterval = 0.8f;

    [ViewVariables] public int ActivePages = 14;
    [ViewVariables] public bool Printing;
    [ViewVariables] public int Printed;
    [ViewVariables] public TimeSpan NextPrint;
    [ViewVariables] public string FormId = "";
    [ViewVariables] public List<string> PageTexts = new();
    [ViewVariables] public HashSet<int> Approved = new();
}

[RegisterComponent]
public sealed partial class BureaucratPageComponent : Component
{
    [ViewVariables] public EntityUid Machine;
    [ViewVariables] public int Page;
}

// ---------------------------------------------------------------- Био-Венд
[RegisterComponent]
public sealed partial class BioVendComponent : Component
{
    [DataField] public float Cooldown = 3f;
    [ViewVariables] public TimeSpan NextUse;
}

[RegisterComponent]
public sealed partial class BioVendMutatedComponent : Component
{
    [ViewVariables] public Dictionary<string, TimeSpan> Until = new();
    [ViewVariables] public TimeSpan NextEvent;
    [ViewVariables] public TimeSpan WakeAt;
    [ViewVariables] public TimeSpan NextColor;
}

// ---------------------------------------------------------------- Звуковая пушка
public enum SonicState : byte { Off, Charging, Cooldown }

[RegisterComponent]
public sealed partial class SonicCannonComponent : Component
{
    // sonic_charge.ogg is 5.039 seconds long.
    [DataField] public float ChargeSeconds = 5.039f;
    [DataField] public float EmagChargeSeconds = 5.039f;
    [DataField] public float CooldownSeconds = 45f;
    [DataField] public float EmagCooldownSeconds = 12f;
    /// <summary>Сколько стен пробивает луч (дальше — ничего).</summary>
    [DataField] public int WallBudget = 5;
    [DataField] public int EmagWallBudget = 15;
    /// <summary>Минимальное давление (кПа) для распространения звука.</summary>
    [DataField] public float MinPressure = 10f;
    [DataField] public List<string> SparedDepartments = new() { "Security", "Command" };
    [DataField] public string SyndicateFaction = "Syndicate";
    [DataField] public bool Emagged;

    /// <summary>Шаг поворота ствола (45°), с.</summary>
    [DataField] public float TurnInterval = 0.14f;
    /// <summary>cos угла переднего сектора: цели внутри получают полный удар, остальные — обратную волну.</summary>
    [DataField] public float FrontCone = 0.38f;
    [DataField] public float SideFactor = 0.4f;
    [DataField] public bool AdminMode;

    [ViewVariables] public SonicState State;
    [ViewVariables] public TimeSpan NextState;
    [ViewVariables] public TimeSpan? FlashUntil;
    [ViewVariables] public EntityUid? Locked;
    [ViewVariables] public TimeSpan NextTurn;
    [ViewVariables] public TimeSpan NextScan;
    [ViewVariables] public TimeSpan NextSweep;
    [ViewVariables] public float TurnWait;
    [ViewVariables] public bool ManualOff;
    [ViewVariables] public TimeSpan? SalvoAt;
}

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class SonicAfflictedComponent : Component
{
    [DataField, AutoNetworkedField] public TimeSpan MuteUntil;
    [DataField, AutoNetworkedField] public TimeSpan FisheyeUntil;
    public TimeSpan BreathStopUntil;
    public TimeSpan ShakeUntil;
    public TimeSpan NextShake;
    public TimeSpan NextBreath;
}

[RegisterComponent, NetworkedComponent]
public sealed partial class SonicFireAudioComponent : Component;

/// <summary>Тип боеприпаса, вставляемого в водяную пушку вместо обычного «мокрого» режима.</summary>
[Serializable, NetSerializable]
public enum WaterCannonPayloadKind : byte { Skewer, Taser, Tesla }

/// <summary>Маркер предмета-блока боеприпасов для водяной пушки.</summary>
[RegisterComponent]
public sealed partial class WaterCannonPayloadComponent : Component
{
    [DataField(required: true)] public WaterCannonPayloadKind Payload;
}

// ---------------------------------------------------------------- Водяная пушка
[RegisterComponent]
public sealed partial class WaterCannonComponent : Component
{
    [DataField] public string BeakerSlot = "beaker_slot";
    [DataField] public string IgniterSlot = "igniter_slot";
    [DataField] public string PayloadSlot = "payload_slot";
    [DataField] public EntProtoId SkewerProto = "FoodKebabSkewer";
    [DataField] public EntProtoId RibsProto = "FoodMealRibs";
    [DataField] public float UnitsPerTarget = 10f;
    [DataField] public float Interval = 6f;
    [DataField] public List<string> SparedDepartments = new() { "Security", "Command" };
    [DataField] public string SyndicateFaction = "Syndicate";
    [DataField] public List<string> Flammable = new() { "Napalm", "WeldingFuel", "Fuel" };
    [DataField] public bool Emagged;

    [DataField] public float Range = 14f;
    [DataField] public int MaxTargets = 4;
    [DataField] public float SpoolSeconds = 1.2f;
    /// <summary>cos полуугла переднего сектора (0.5 = ±60°).</summary>
    [DataField] public float ConeCos = 0.5f;
    [DataField] public float TurnInterval = 0.14f;

    [ViewVariables] public bool On;
    [ViewVariables] public TimeSpan NextFire;
    [ViewVariables] public TimeSpan? FlashUntil;
    [ViewVariables] public TimeSpan? SpoolUntil;
    [ViewVariables] public EntityUid? Locked;
    [ViewVariables] public TimeSpan NextTurn;
    [ViewVariables] public TimeSpan NextScan;
    [ViewVariables] public TimeSpan NextSweep;
    [ViewVariables] public bool ManualOff;
    [ViewVariables] public TimeSpan? SalvoAt;
}

// ---------------------------------------------------------------- Машина-Говорящая-Три
[RegisterComponent]
public sealed partial class SayThreeMachineComponent : Component
{
    [DataField] public long Price = 24081996;
    [ViewVariables] public long BasePrice;
    [DataField] public long Balance;
    [DataField] public EntProtoId Cartridge = "HalfLife3Cartridge";
    [DataField] public float PrintSeconds = 3f;
    [ViewVariables] public TimeSpan? PrintAt;
}

[RegisterComponent]
public sealed partial class HalfLife3CartridgeComponent : Component
{
    [DataField] public float FuseSeconds = 10f;
    [DataField] public float TotalIntensity = 100000000f;
    [DataField] public float Slope = 5f;
    [DataField] public float MaxIntensity = 200f;
    [ViewVariables] public TimeSpan? DetonateAt;
    [ViewVariables] public EntityUid? Loader;
}
