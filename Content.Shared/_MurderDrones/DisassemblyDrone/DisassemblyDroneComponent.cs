// Сгенерировано Add-DisassemblyDrones.ps1
using Robust.Shared.GameObjects;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._MurderDrones.DisassemblyDrone;

/// <summary>
/// Дрон-демонтажник: заряд ядра (в %), перегрев, регенерация.
/// </summary>
[RegisterComponent]
public sealed partial class DisassemblyDroneComponent : Component
{
    /// <summary>Текущий заряд, %. 0 = смерть навсегда, MaxCharge = разрыв.</summary>
    [DataField] public float Charge = 100f;

    [DataField] public float MaxCharge = 150f;

    /// <summary>Пассивный расход, % в секунду.</summary>
    [DataField] public float IdleDrainPerSecond = 0.04f;

    /// <summary>Скорость регенерации, HP в секунду.</summary>
    [DataField] public float RegenPerSecond = 50f;

    /// <summary>Стоимость регенерации, % заряда за 1 HP.</summary>
    [DataField] public float RegenChargeCost = 0.01f;

    /// <summary>Температура тела (K), выше которой начинается перегрев.</summary>
    [DataField] public float OverheatTemperature = 370f;

    /// <summary>Базовый урон перегрева, HP в секунду (больше RegenPerSecond).</summary>
    [DataField] public float OverheatDamagePerSecond = 20f;

    /// <summary>Сколько Дж равно 1% заряда.</summary>
    [DataField] public float JoulesPerPercent = 4000f;

    /// <summary>Сколько Дж забирается из источника за один такт зарядки (0.5 с) - это 10% за такт, 20% в секунду.</summary>
    [DataField] public float DrawPerPulse = 40000f;

    [DataField] public float AcidDamage = 30f;

    [DataField] public float AcidChargeCost = 1.5f;

    /// <summary>Ниже этого заряда дрон замедляется.</summary>
    [DataField] public float LowChargeThreshold = 25f;

    [DataField] public EntProtoId AcidAction = "ActionDisassemblyTailAcid";

    [DataField] public EntityUid? AcidActionEntity;

    [DataField] public EntProtoId ChargeAction = "ActionDisassemblyCharge";

    [DataField] public EntityUid? ChargeActionEntity;

    [DataField] public EntProtoId DashAction = "ActionDisassemblyDash";

    [DataField] public EntityUid? DashActionEntity;

    [DataField] public EntityUid? ArmClawsActionEntity;
    [DataField] public EntityUid? ArmBladeActionEntity;
    [DataField] public EntityUid? ArmMaulActionEntity;
    [DataField] public EntityUid? ArmRocketActionEntity;
    [DataField] public EntityUid? ArmSmgActionEntity;
    [DataField] public EntityUid? ArmEmpActionEntity;
    [DataField] public EntityUid? ArmShurikenActionEntity;

    /// <summary>Текущая форма рук.</summary>
    [DataField] public DisassemblyArmMode ArmMode = DisassemblyArmMode.Claws;

    /// <summary>Максимальная дальность телепорт-рывка в тайлах.</summary>
    [DataField] public float DashMaxDistance = 12f;

    /// <summary>Полуширина полосы урона вдоль линии рывка, тайлов.</summary>
    [DataField] public float DashHalfWidth = 0.7f;

    /// <summary>Урон по конструкциям на пути рывка (Structural и Blunt). Ломает стены, окна, шлюзы.</summary>
    [DataField] public float DashStructureDamage = 2000f;

    [DataField] public float DashChargeCost = 3f;

    /// <summary>Дрон умер окончательно, регенерация и реанимация не работают.</summary>
    public bool PermaDead;

    public bool Slowed;

    public TimeSpan NextUpdate;
}

public enum DisassemblyArmMode : byte
{
    Claws,
    Blade,
    Maul,
    Rocket,
    Smg,
    Emp,
    Shuriken,
}

/// <summary>
/// Маркер "рука сейчас - оружие". Вместе с ним на дрона добавляются Gun и BasicEntityAmmoProvider
/// (из прототипов DisassemblyArm*), так что стреляет обычная ЛКМ. Сама стрельба - штатная, тут только цена выстрела.
/// </summary>
[RegisterComponent]
public sealed partial class DroneArmWeaponComponent : Component
{
    /// <summary>Сколько % заряда ядра стоит один выстрел.</summary>
    [DataField] public float ChargeCost = 1f;

    /// <summary>Дополнительные снаряды на каждый выстрел (боковые лезвия сюрикенов).</summary>
    [DataField] public EntProtoId? ExtraProjectile;

    [DataField] public float ExtraSpeed = 35f;

    /// <summary>Углы (градусы) отклонения дополнительных снарядов от направления основного.</summary>
    [DataField] public List<float> ExtraAngles = new();

    public TimeSpan NextWarning;
}

/// <summary>
/// Бесконечный источник снарядов для рук-оружия. Своя замена BasicEntityAmmoProvider: у штатной
/// поле Proto не передаётся клиенту, и предсказание на клиенте видело "нет патронов" и не играло звук.
/// Здесь Proto синхронизируется, а выдачу снаряда делает общая (клиент+сервер) DroneAmmoSystem.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class DroneAmmoProviderComponent : Component
{
    [DataField, AutoNetworkedField]
    public EntProtoId? Proto;
}

public enum DroneBlastKind : byte
{
    Rocket,
    Emp,
}

/// <summary>Снаряд, который при попадании взрывается (ракета) или даёт ЭМИ-импульс.</summary>
[RegisterComponent]
public sealed partial class DroneBlastProjectileComponent : Component
{
    [DataField] public DroneBlastKind Kind;

    [DataField] public float RocketIntensity = 120f;
    [DataField] public float RocketSlope = 5f;
    [DataField] public float RocketMaxTileIntensity = 40f;

    [DataField] public float EmpRange = 5f;
    [DataField] public float EmpEnergyConsumption = 50000f;
    [DataField] public float EmpDuration = 20f;

    public bool Detonated;
}
