using System.Numerics;
using Content.Shared.Damage.Prototypes;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Shared._Scab.Vehicles;

/// <summary>Состояние/детали/броня/места/звуки. Вся специфика машины - в YAML.</summary>
[RegisterComponent]
public sealed partial class ScabVehicleComponent : Component
{
    [DataField(required: true)] public List<VehicleSeat> Seats = new();
    [DataField(required: true)] public List<VehiclePart> Parts = new();
    [DataField] public Dictionary<VehicleSide, ProtoId<DamageModifierSetPrototype>> Armor = new();

    /// <summary>Половины габаритов (x = ширина/2, y = длина/2).</summary>
    [DataField] public Vector2 HalfExtents = new(0.75f, 1.6f);
    /// <summary>Положение выхлопной трубы (локальное).</summary>
    [DataField] public Vector2 FxExhaust = new(0.45f, -1.65f);

    [DataField] public VehicleClass Class = VehicleClass.Wheeled;
    /// <summary>Цвет бортов-пластин у целой машины (при повреждениях тускнеет к тёмному).</summary>
    [DataField] public Color TintAlive = Color.FromHex("#6b7a2c");
    /// <summary>Множитель тарана (структуры/мобы/предметы) - используется в части про столкновения.</summary>
    [DataField] public float RamPower = 1f;
    /// <summary>Шанс взрыва боеукладки при её разрушении.</summary>
    [DataField] public float AmmoExplosionChance = 0.7f;
    [DataField] public List<VehicleHardpoint> Hardpoints = new();
    /// <summary>Группы слоёв для клиентских анимаций (руление колёс, бег траков, руль в кабине).</summary>
    [DataField] public List<VehicleAnimGroup> AnimGroups = new();

    [DataField] public float EnterDelay = 1.5f;
    [DataField] public float StrayHitChance = 0.12f;
    [DataField] public float FrameTransfer = 0.25f;
    [DataField] public float OverkillToFrame = 0.5f;
    [DataField] public float WreckIntegrity = 0.2f;
    /// <summary>Шанс детонации, когда топливный бак разрушен (1 = всегда).</summary>
    [DataField] public float FuelExplosionChance = 1f;
    /// <summary>Базовый шанс взрыва от КАЖДОГО попадания в бак (растёт с силой удара).</summary>
    [DataField] public float FuelHitExplodeChance = 0.12f;
    /// <summary>Когда прочность бака падает до этой доли - загорается «бикфордов шнур».</summary>
    [DataField] public float FuelFuseThreshold = 0.5f;
    /// <summary>Секунд от пробоя бака до детонации (успей выпрыгнуть/потушить/починить).</summary>
    [DataField] public float FuelFuseTime = 2.5f;
    /// <summary>Мощность взрыва от бака: totalIntensity / slope / maxTileIntensity.</summary>
    [DataField] public float BlastTotal = 700f;
    [DataField] public float BlastSlope = 5f;
    [DataField] public float BlastMaxTile = 35f;
    /// <summary>Обычный развал без взрыва бака.</summary>
    [DataField] public float WreckBlastTotal = 120f;
    [DataField] public float WreckBlastSlope = 4f;
    [DataField] public float WreckBlastMaxTile = 12f;
    [DataField] public float RepairPerWeld = 25f;
    [DataField] public float RepairTime = 4f;

    // Таран / столкновения
    [DataField] public float CrashMinSpeed = 6f;
    [DataField] public float CrashDamage = 4f;
    [DataField] public float MobHitMinSpeed = 3f;
    [DataField] public float MobHitDamage = 2.5f;

    // Таран (структуры, мобы, предметы). Сила масштабируется RamPower.
    /// <summary>Минимальная скорость, при которой таран вообще что-то ломает/двигает.</summary>
    [DataField] public float RamMinSpeed = 2.5f;
    /// <summary>С этой скорости цели отбрасывает (мобы и предметы; структуры не двигаются никогда).</summary>
    [DataField] public float RamPushMinSpeed = 5f;
    /// <summary>Урон по стамине моба = скорость * это * sqrt(RamPower).</summary>
    [DataField] public float RamStaminaDamage = 9f;
    /// <summary>Структурный урон = скорость * это * RamPower (+40% Blunt сверху).</summary>
    [DataField] public float RamStructureDamage = 14f;
    /// <summary>Дальность отброса = скорость * это * sqrt(RamPower).</summary>
    [DataField] public float RamPushPower = 0.5f;

    [DataField] public float DebrisSpread = 0.9f;
    [DataField] public EntProtoId ScrapPrototype = "VehicleDebrisScrap";
    [DataField] public int ScrapCount = 6;

    [DataField] public EntProtoId WreckPrototype = "VehicleWreck";
    [DataField] public EntProtoId ExitAction = "ActionVehicleExit";

    [DataField] public SoundSpecifier? HitSound;
    [DataField] public SoundSpecifier? PartBreakSound;
    [DataField] public SoundSpecifier? DestroySound;

    [ViewVariables] public bool Wrecked;
    [ViewVariables] public GameTick LastProjectileTick;
    [ViewVariables] public TimeSpan NextCrash;
    [ViewVariables] public TimeSpan? FuelFuseEnd;
    [ViewVariables] public Dictionary<EntityUid, TimeSpan> RamHits = new();
    [ViewVariables] public TimeSpan NextFuseFx;
}

/// <summary>Вешается на того, кто сидит в машине.</summary>
[RegisterComponent]
public sealed partial class ScabVehicleRiderComponent : Component
{
    [ViewVariables] public EntityUid Vehicle;
    [ViewVariables] public string SeatId = string.Empty;
    [ViewVariables] public bool Steering;
    [ViewVariables] public EntityUid? ExitActionEntity;
}

/// <summary>Параметры/состояние движения (аркадная модель). Сетевой - клиент предсказывает езду.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class ScabVehicleDriveComponent : Component
{
    [DataField] public float MaxSpeed = 16f;
    [DataField] public float MaxReverseSpeed = 6f;
    [DataField] public float Acceleration = 7.5f;
    [DataField] public float BrakeDecel = 16f;
    [DataField] public float RollingDrag = 2f;
    [DataField] public float Grip = 7.5f;
    [DataField] public float SteerRate = 2.1f;
    [DataField] public float SteerSpeedRef = 4f;
    [DataField] public float SteerResponse = 8f;
    /// <summary>Скорость разворота на месте (рад/с), 0 = не умеет. Для гусеничных.</summary>
    [DataField] public float PivotRate = 0f;
    /// <summary>Какая доля руля доступна на нулевой скорости (колёсные поворачивают с места, аркадно). Гусеничные используют PivotRate.</summary>
    [DataField] public float MinSteer = 0.4f;

    [ViewVariables, AutoNetworkedField] public EntityUid? Driver;
    [ViewVariables, AutoNetworkedField] public float Efficiency = 1f;
    [ViewVariables, AutoNetworkedField] public float SteerEfficiency = 1f;

    [ViewVariables] public float SmoothSteer;
    /// <summary>Накопленная скорость (затухает после остановки) - сервер использует её для тарана.</summary>
    [ViewVariables] public float Momentum;
    [ViewVariables] public float MomentumDir = 1f;

    // Аккумуляторы клиентских эффектов (локальные)
    [ViewVariables] public float FxExhaust;
    [ViewVariables] public float FxDust;
    [ViewVariables] public float FxSmoke;
    [ViewVariables] public float FxFlame;
    [ViewVariables] public float FxSpark;
}

/// <summary>Клиентская частица: растёт, выцветает, дрейфует, затем удаляется. Спавнится только на клиенте.</summary>
[RegisterComponent]
public sealed partial class VehicleParticleComponent : Component
{
    [DataField] public float Lifetime = 1f;
    [DataField] public float StartScale = 0.2f;
    [DataField] public float EndScale = 0.8f;
    [DataField] public Color StartColor = Color.White;
    [DataField] public Color EndColor = Color.Transparent;
    [DataField] public float Drag = 2f;
    [DataField] public float SpinMax;

    [ViewVariables] public Vector2 Velocity;
    [ViewVariables] public float Spin;
    [ViewVariables] public float Age;
}

/// <summary>Одноразовый/затухающий источник эффектов (попадание, взрыв, дым над остовом).</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class VehicleEmitterComponent : Component
{
    [DataField, AutoNetworkedField] public VehicleEmitterKind Kind;
    [DataField, AutoNetworkedField] public float Lifetime = 2f;
    [DataField, AutoNetworkedField] public float Intensity = 1f;

    [ViewVariables] public float Age;
    [ViewVariables] public bool Fired;
    [ViewVariables] public float BaseEnergy;
    [ViewVariables] public float Accum;
    [ViewVariables] public float AccumFlame;
}