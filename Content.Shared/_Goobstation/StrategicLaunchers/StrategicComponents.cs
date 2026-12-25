// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Mono.ShipGuns;
using Robust.Shared.Audio;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._Goobstation.StrategicLaunchers;

[Serializable, NetSerializable]
public enum StrategicCaliber : byte
{
    Mm200,
    Mm500,
    Mm2000,
}

[Serializable, NetSerializable]
public enum KuvConsoleKind : byte
{
    Rubilnik,
    Shakhtar,
    Arsenal1,
    ArsenalVrreb,
    ArsenalStealth,
    ArsenalPro,
    BastionStandard,
    BastionPro,
    ManualPost,
}

[Serializable, NetSerializable]
public enum KuvServerKind : byte
{
    Aegis,
    VectorP,
    SpektrS,
    BastionM4,
    OmegaAi,
}

[Serializable, NetSerializable]
public enum KuvFireMode : byte
{
    Manual,
    AutoPvo,
    Beacon,
    FocusSalvo,
    Indirect,
}

[Serializable, NetSerializable]
public enum KuvWaypointAction : byte
{
    Add,
    Clear,
}

/// <summary>
/// Item component for physical ammunition and modules loaded into strategic launcher magazines.
/// </summary>
[RegisterComponent]
public sealed partial class StrategicAmmoComponent : Component
{
    [DataField(required: true)]
    public StrategicCaliber Caliber;

    /// <summary>
    /// Projectile spawned when this item is fired.
    /// </summary>
    [DataField]
    public EntProtoId? Projectile;

    [DataField]
    public float Speed = 20f;

    [DataField]
    public bool Guided;

    [DataField]
    public bool WaypointCapable;

    /// <summary>
    /// Nuclear/strategic munitions requiring two-key authorization on Бастион-СТАНДАРТ.
    /// </summary>
    [DataField]
    public bool RequiresTwoKey;

    [DataField]
    public bool IsModule;

    [DataField]
    public bool Decoy;

    /// <summary>
    /// Number of crew that can board this capsule/module before launch.
    /// </summary>
    [DataField]
    public int CrewCapacity;

    [DataField]
    public LocId? ModuleDescription;
}

/// <summary>
/// A fixed strategic launcher (ПУ-200 / ПУ-500 / ПУ-2000).
/// Magazine slots are regular ItemSlots named mag1..magN with a StrategicAmmo whitelist.
/// </summary>
[RegisterComponent]
public sealed partial class StrategicLauncherComponent : Component
{
    [DataField(required: true)]
    public StrategicCaliber Caliber;

    [DataField]
    public float Cooldown = 10f;

    [DataField]
    public float PowerDraw = 95f;

    [DataField]
    public bool Casemate;

    [DataField]
    public bool ColdLaunch;

    [DataField]
    public float AutoLoadRadius = 0.85f;

    [DataField]
    public int MagazineSlots = 4;

    /// <summary>
    /// Maximum nominal firing range in tiles. Strategic projectiles expire at 1.3x this distance.
    /// </summary>
    [DataField]
    public float Range = 80f;

    [ViewVariables]
    public TimeSpan NextFire;

    [ViewVariables]
    public EntityUid? LastConsole;

    [ViewVariables]
    public float SpreadMultiplier = 1f;

    [ViewVariables]
    public bool AutomaticLoading = true;
}

/// <summary>
/// Impact / deployment effects for strategic warheads and modules.
/// </summary>
[RegisterComponent]
public sealed partial class StrategicProjectileComponent : Component
{
    [DataField]
    public float EmpRadius;

    [DataField]
    public float EmpEnergy = 2_000_000f;

    [DataField]
    public float EmpDuration = 30f;

    [DataField]
    public float RadiationIntensity;

    [DataField]
    public float RadiationDuration = 300f;

    [DataField]
    public float RadiationSlope = 0.5f;

    [DataField]
    public float IgniteRadius;

    [DataField]
    public float IgniteStacks = 2f;

    [DataField]
    public float IgniteDuration;

    [DataField]
    public float FreezeRadius;

    [DataField]
    public float FreezeTemperature = 73f;

    [DataField]
    public string? StatusEffect;

    [DataField]
    public float StatusRadius;

    [DataField]
    public float StatusDuration;

    [DataField]
    public float StaminaRadius;

    [DataField]
    public float StaminaDamage;

    [DataField]
    public EntProtoId? SubmunitionProto;

    [DataField]
    public int SubmunitionCount;

    [DataField]
    public float SubmunitionSpread = 30f;

    [DataField]
    public float SubmunitionSpeed = 20f;

    [DataField]
    public EntProtoId? SpawnOnHit;

    [DataField]
    public int SpawnCount = 1;

    [DataField]
    public float SpawnScatter = 0.5f;

    /// <summary>
    /// Heterogeneous payloads spawned on impact. With <see cref="SpawnSpread"/> &gt; 0 the first is at centre
    /// and subsequent entries are distributed evenly over a full circle.
    /// </summary>
    [DataField]
    public List<EntProtoId> SpawnPayload = new();

    [DataField]
    public float SpawnSpread;

    [DataField]
    public EntProtoId? DecoyProto;

    [DataField]
    public float DecoyLifetime = 25f;

    /// <summary>
    /// This warhead itself behaves as a decoy: it stalls/deploys at the target instead of exploding.
    /// </summary>
    [DataField]
    public bool IsDecoy;

    [DataField]
    public float DecoyTime = 25f;

    [DataField]
    public string? DecoyLabel;

    /// <summary>
    /// Detonates within this many tiles of the target coordinates instead of on direct impact.
    /// </summary>
    [DataField]
    public float ProximityRadius;

    /// <summary>
    /// Sticks to the first hard surface hit and waits this many seconds before detonating.
    /// </summary>
    [DataField]
    public float Delay;

    /// <summary>
    /// Trapped decoy: detonates as a dirty effect when shot down, and only pops a small EMP on hull contact.
    /// </summary>
    [DataField]
    public bool Trap;

    /// <summary>
    /// Shot-down nuclear/trap warheads detonate in dirty mode (EMP/radiation/jammer/area) without blast.
    /// </summary>
    [DataField]
    public bool DirtyOnDestroy;

    /// <summary>
    /// Bluspace phase: passes through the first solid obstacle and then disables.
    /// </summary>
    [DataField]
    public bool Phase;

    [DataField]
    public float JetLength;

    [DataField]
    public int JetLayers = 1;

    [DataField]
    public float JetDamage;

    [DataField]
    public float RepairRadius;

    [DataField]
    public float JamRadius;

    [DataField]
    public float JamDuration;

    /// <summary>
    /// One-shot gravity pull radius applied on detonation.
    /// </summary>
    [DataField]
    public float Pull;

    /// <summary>
    /// Scheduled cluster bomblets released over <see cref="ClusterTime"/> seconds within <see cref="ClusterSpread"/>.
    /// </summary>
    [DataField]
    public int ClusterCount;

    [DataField]
    public float ClusterTime = 2f;

    [DataField]
    public float ClusterSpread = 4f;

    [DataField]
    public int CrewCapacity;

    [DataField]
    public float PulseDamageRadius;

    [DataField]
    public float PulseDamage;

    [DataField]
    public string PulseDamageType = "Heat";

    [DataField]
    public float PulseDamageInterval = 1f;

    [DataField]
    public bool PulsesOnlyHostiles;

    [DataField]
    public int PulseCount = 5;

    [DataField]
    public float BlindRadius;

    [DataField]
    public float BlindDuration;

    [DataField]
    public float RepairBlockRadius;

    [DataField]
    public float RepairBlockDuration;

    /// <summary>
    /// Spawn an area-effect entity on impact instead of applying one-shot effects.
    /// </summary>
    [DataField]
    public EntProtoId? AreaEffectProto;

    [DataField]
    public float AreaEffectRadius;

    [DataField]
    public float AreaEffectDuration;

    [DataField]
    public float AreaEffectDamage;

    [DataField]
    public string AreaEffectDamageType = "Structural";

    [DataField]
    public bool AreaEffectPull;

    [DataField]
    public float AreaEffectPullStrength;

    // --- Area / explosion parameters (literal document values are supplied in YAML) ---
    [DataField]
    public string ExplosionType = "Default";

    [DataField]
    public float ExplosionIntensity;

    [DataField]
    public float ExplosionSlope = 5f;

    [DataField]
    public float ExplosionMaxTileIntensity = 60f;

    [DataField]
    public float ExplosionTileBreakScale = 1f;

    [DataField]
    public int ExplosionMaxTileBreak = 200;

    [DataField]
    public bool ExplosionCanCreateVacuum = true;

    [DataField]
    public float AreaDamageRadius;

    [DataField]
    public float AreaExplosiveDamage;

    [DataField]
    public float AreaStructuralDamage;

    [DataField]
    public float AreaDamageSlope = 10f;

    [DataField]
    public bool IgnoreShields;

    [DataField]
    public float TileOpenRadius;

    [DataField]
    public float KineticFreezeBonus;

    [DataField]
    public bool DeleteOnImpact = true;

    [DataField]
    public bool Played;

    [DataField]
    public float AirburstDelay = -1f;

    [ViewVariables]
    public TimeSpan ImpactTime;

    [ViewVariables]
    public int PulsesRemaining;

    [ViewVariables]
    public TimeSpan NextPulse;

    [ViewVariables]
    public MapCoordinates? LaunchOrigin;

    [ViewVariables]
    public MapCoordinates? Target;

    [ViewVariables]
    public bool Stuck;

    [ViewVariables]
    public TimeSpan StuckUntil;

    [ViewVariables]
    public float Traveled;

    [ViewVariables]
    public float Speed = 15f;

    [DataField]
    public float MaxDistance = 200f;

    [ViewVariables]
    public TimeSpan? DecoyDeployedAt;
}

/// <summary>
/// Waypoint / console-guided strategic torpedo guidance.
/// </summary>
[RegisterComponent]
public sealed partial class StrategicGuidedComponent : Component
{
    [DataField]
    public float TurnRateDegrees = 120f;

    [DataField]
    public float Acceleration = 40f;

    [DataField]
    public float MaxSpeed = 40f;

    [DataField]
    public float LaunchSpeed = 15f;

    [DataField]
    public float MaxLifetime = 45f;

    [DataField]
    public bool AutoSeekOnLoss = true;

    [DataField]
    public float SeekRange = 300f;

    [DataField]
    public float WaypointReachRadius = 2.5f;

    [DataField]
    public string? Faction = null;

    [ViewVariables]
    public float CurrentSpeed;

    [ViewVariables]
    public float CurrentLifetime;

    [ViewVariables]
    public EntityUid? GuidingConsole;

    [ViewVariables]
    public List<MapCoordinates> Waypoints = new();

    [ViewVariables]
    public MapCoordinates? CursorTarget;

    [ViewVariables]
    public float TimeSinceCursorUpdate;

    [ViewVariables]
    public EntityUid? SeekTarget;

    [ViewVariables]
    public bool ControlLost;

    [ViewVariables]
    public bool AutoSeek;

    [ViewVariables]
    public Angle LastDirection;
}

/// <summary>
/// Periodic deployed effect entity (jammer, mirage decoy, foam, etc.).
/// </summary>
[RegisterComponent]
public sealed partial class StrategicDeployedEffectComponent : Component
{
    [DataField]
    public float Radius = 15f;

    [DataField]
    public float EmpRange;

    [DataField]
    public float EmpEnergy = 50f;

    [DataField]
    public float EmpDuration = 5f;

    [DataField]
    public float EmpInterval = 5f;

    [DataField]
    public float BlindRadius;

    [DataField]
    public float BlindDuration;

    [DataField]
    public string? StatusEffect;

    [DataField]
    public float StatusDuration;

    [DataField]
    public bool IsDecoy;

    [DataField]
    public float DecoyChance = 0.75f;

    [DataField]
    public float Lifetime = 45f;

    /// <summary>
    /// Trapped decoy: any damage triggers a dirty EMP/radiation/jammer detonation.
    /// </summary>
    [DataField]
    public bool Trap;

    [DataField]
    public float TrapEmpRadius = 10f;

    [DataField]
    public float TrapEmpEnergy = 2_000_000f;

    [DataField]
    public float TrapEmpDuration = 30f;

    [DataField]
    public float TrapRadiationIntensity;

    [DataField]
    public float TrapRadiationDuration = 300f;

    [DataField]
    public float TrapJamRadius;

    [DataField]
    public float TrapJamDuration;

    [DataField]
    public string? TrapAreaEffectProto;

    [DataField]
    public float TrapAreaEffectRadius;

    [DataField]
    public float TrapAreaEffectDuration;

    /// <summary>
    /// Radio jammer field radius (cancels radio sends and blinds consoles/radars).
    /// </summary>
    [DataField]
    public float JamRadius;

    [ViewVariables]
    public TimeSpan NextPulse;

    [ViewVariables]
    public TimeSpan Expires;

    [ViewVariables]
    public bool Started;

    [ViewVariables]
    public bool TrapTriggered;
}

/// <summary>
/// Persistent area hazardous effect entity (microhole, absolute winter, etc.).
/// </summary>
[RegisterComponent]
public sealed partial class StrategicAreaEffectComponent : Component
{
    [DataField]
    public float Radius = 10f;

    [DataField]
    public float Duration = 5f;

    [DataField]
    public float DamagePerSecond;

    [DataField]
    public string DamageType = "Structural";

    [DataField]
    public float EmpEnergy;

    [DataField]
    public float EmpInterval = 1f;

    [DataField]
    public bool Freezes;

    [DataField]
    public float FreezeTemperature = 5f;

    [DataField]
    public string? StatusEffect;

    [DataField]
    public float StatusDuration;

    [DataField]
    public float PullStrength;

    [DataField]
    public float RepairBlockRadius;

    [DataField]
    public bool IgnoreShields;

    [DataField]
    public float WaterVaporRadius;

    /// <summary>
    /// Literal hazard damage maps (per second): applied to everything, only mobs, or only non-mobs.
    /// </summary>
    [DataField]
    public Dictionary<string, float> Damage = new();

    [DataField]
    public Dictionary<string, float> MobDamage = new();

    [DataField]
    public Dictionary<string, float> StructDamage = new();

    [DataField]
    public float Ramp;

    [DataField]
    public bool Freeze;

    [DataField]
    public float Embrittle;

    [ViewVariables]
    public TimeSpan StartedAt;

    [ViewVariables]
    public TimeSpan NextTick;

    [ViewVariables]
    public TimeSpan NextFreezePulse;

    [ViewVariables]
    public TimeSpan Expires;

    [ViewVariables]
    public float Accumulator;

    [ViewVariables]
    public float EmpAccumulator;

    [ViewVariables]
    public bool Started;
}

/// <summary>
/// Блокировка ремонта после кислотных/напалмовых боеприпасов.
/// </summary>
/// <summary>
/// Marks a grid as super-cooled so the next explosive/kinetic impact is amplified.
/// </summary>
[RegisterComponent]
public sealed partial class StrategicKineticFreezeComponent : Component
{
    [ViewVariables]
    public float Bonus = 0.5f;

    [ViewVariables]
    public TimeSpan Expires;
}

[RegisterComponent]
public sealed partial class RepairBlockedComponent : Component
{
    [ViewVariables]
    public TimeSpan Expires;
}

/// <summary>
/// Cryo embrittlement: temporarily increases structural damage taken.
/// </summary>
[RegisterComponent]
public sealed partial class StrategicEmbrittledComponent : Component
{
    [ViewVariables]
    public TimeSpan Until;

    [ViewVariables]
    public float Bonus;
}

[RegisterComponent]
public sealed partial class KuvUpgradeBoardComponent : Component
{
    [DataField]
    public int LauncherCapacityBonus;

    [DataField]
    public int ConsoleCapacityBonus;

    [DataField]
    public int ProcessingBonus;

    [DataField]
    public float SpreadReduction;

    [DataField]
    public float TraverseBonus;

    [DataField]
    public float CooldownReduction;

    [DataField]
    public float HeatReduction;

    [DataField]
    public LocId? Description;
}

/// <summary>
/// New-generation fire control server (СУО).
/// </summary>
[RegisterComponent]
public sealed partial class KuvServerComponent : Component
{
    [DataField(required: true)]
    public KuvServerKind Kind;

    [DataField]
    public int MaxLaunchers = 12;

    [DataField]
    public int MaxConsoles = 2;

    [DataField]
    public int UpgradeSlots = 4;

    [DataField]
    public float SpreadMultiplier = 1f;

    [DataField]
    public float TraverseMultiplier = 1f;

    [DataField]
    public float CooldownMultiplier = 1f;

    [DataField]
    public bool RequiresCooling;

    [DataField]
    public bool ImmuneToEmp;

    [DataField]
    public bool RequiresAegisForFull;

    [DataField]
    public float BaseHeatGeneration = 0.25f;

    [DataField]
    public float MaxHeat = 120f;

    [DataField]
    public float NominalTemperature = 20f;

    [DataField]
    public bool HasCausalityCore;

    [ViewVariables]
    public EntityUid? ConnectedGrid;

    [ViewVariables]
    public HashSet<EntityUid> Launchers = new();

    [ViewVariables]
    public HashSet<EntityUid> Consoles = new();

    [ViewVariables]
    public float Heat;

    [ViewVariables]
    public bool Overheated;

    [ViewVariables]
    public TimeSpan EmpDisabledUntil;

    [ViewVariables]
    public TimeSpan BootUntil;

    [ViewVariables]
    public TimeSpan BurnoutAt;

    [ViewVariables]
    public bool BurnedOut;

    [ViewVariables]
    public float Runtime;

    [ViewVariables]
    public float NoCoolantTime;

    [ViewVariables]
    public float EffectiveCooldownMultiplier = 1f;

    [ViewVariables]
    public float EffectiveSpreadMultiplier = 1f;

    [ViewVariables]
    public float EffectiveTraverseMultiplier = 1f;

    [ViewVariables]
    public float CoolingCapacityMultiplier = 1f;

    [ViewVariables]
    public string CoolingStatus = "";

    [ViewVariables]
    public bool Emagged;

    [ViewVariables]
    public bool DualCoreIsolated;

    [ViewVariables]
    public bool IffInverted;
}

/// <summary>
/// New-generation КУВ console.
/// </summary>
[RegisterComponent]
public sealed partial class KuvConsoleComponent : Component
{
    [DataField(required: true)]
    public KuvConsoleKind Kind;

    [DataField]
    public bool PowerIndependent;

    [DataField]
    public bool EmpImmune;

    [DataField]
    public float RadarRange = 100f;

    [ViewVariables]
    public EntityUid? ConnectedServer;

    [ViewVariables]
    public HashSet<EntityUid> SelectedLaunchers = new();

    [ViewVariables]
    public KuvFireMode Mode = KuvFireMode.Manual;

    [ViewVariables]
    public MapCoordinates? CursorTarget;

    [ViewVariables]
    public TimeSpan LastCursorTime;

    [ViewVariables]
    public TimeSpan EmpDisabledUntil;

    [ViewVariables]
    public TimeSpan RadarBlindUntil;

    [ViewVariables]
    public List<MapCoordinates> Waypoints = new();

    [ViewVariables]
    public HashSet<EntityUid> AuthUsers = new();

    [ViewVariables]
    public TimeSpan AuthExpiry;

    [ViewVariables]
    public bool RadarActiveOnly;

    [ViewVariables]
    public bool Emagged;
}

[RegisterComponent]
public sealed partial class KuvCoolingComponent : Component
{
    [DataField]
    public string CoolingId = "cooling";

    [DataField]
    public float CapacityMultiplier = 1.5f;

    [DataField]
    public float CooldownReduction = 0.1f;

    [DataField]
    public float RailLifeMultiplier = 1f;

    [DataField]
    public bool WorksInVacuum = true;

    [DataField]
    public bool HeatsRoom;

    [DataField]
    public bool ConsumesCoolant;

    [DataField]
    public bool VulnerableRadiator;

    [DataField]
    public bool FreezesWhenUnpowered;

    [DataField]
    public float BurstRadius;

    [DataField]
    public float BurstFreezeTemperature = 73f;

    [DataField]
    public float BurstExplosionIntensity;

    [DataField]
    public float BurstEmpEnergy;

    [DataField]
    public string? BurstDamageType;

    [DataField]
    public float BurstDamage;

    [DataField]
    public string? BurstStatus;

    [DataField]
    public float BurstStatusDuration;

    [DataField]
    public bool PowerIndependent;

    [DataField]
    public bool BurstFired;
}

/// <summary>
/// СМЕС ВУ-2 superconducting storage.
/// </summary>
[RegisterComponent]
public sealed partial class SmecVuComponent : Component
{
    [DataField]
    public float ExplosionIntensity = 120f;

    [DataField]
    public float ExplosionRadius = 3f;

    [DataField]
    public float EmpEnergy = 150f;

    [DataField]
    public float EmpDuration = 5f;

    [DataField]
    public float FullThreshold = 0.99f;

    [DataField]
    public float ChargeRate = 40000f;

    [ViewVariables]
    public bool Detonated;

    [ViewVariables]
    public float PreviousDamage;
}

/// <summary>
/// АПБ automatic ammunition bunker / conveyor loader.
/// </summary>
[RegisterComponent]
public sealed partial class ApbLoaderComponent : Component
{
    [DataField]
    public float Radius = 3.5f;

    [DataField]
    public float SwitchDelay = 2.5f;

    [DataField]
    public float PickupRadius = 1.25f;

    [ViewVariables]
    public TimeSpan NextTransfer;
}

/// <summary>
/// РЛС active/passive radar station.
/// </summary>
[RegisterComponent]
public sealed partial class KuvRadarInfraComponent : Component
{
    [DataField]
    public bool Active = true;

    [DataField]
    public float PassiveRange = 25f;

    [DataField]
    public float ActiveRange = 75f;

    [DataField]
    public float ScanPower = 20f;

    [ViewVariables]
    public TimeSpan BlindUntil;
}

/// <summary>
/// «Мираж» missile decoy / radar jammer.
/// </summary>
[RegisterComponent]
public sealed partial class MirageComponent : Component
{
    [DataField]
    public float Radius = 15f;

    [DataField]
    public float DecoyChance = 0.75f;

    [DataField]
    public float BlindDuration = 8f;

    [DataField]
    public float Cooldown = 30f;

    [DataField]
    public float DecoyLifetime = 12f;

    [DataField]
    public float PowerCost = 5000f;

    [ViewVariables]
    public TimeSpan NextUse;

    [ViewVariables]
    public TimeSpan ActiveUntil;
}

/// <summary>
/// Deployed force-field dome that destroys hostile projectiles crossing its shell.
/// </summary>
[RegisterComponent]
public sealed partial class StrategicDomeComponent : Component
{
    [DataField]
    public float Radius = 5f;
}

/// <summary>
/// Manual gunner post marker component (power-independent, EMP/EMAG immune console).
/// </summary>
[RegisterComponent]
public sealed partial class ManualGunnerPostComponent : Component
{
    [DataField]
    public float OverrideCooldown = 0.5f;
}

public static class StrategicConsoleInfo
{
    public static int MaxGroups(KuvConsoleKind kind) => kind switch
    {
        KuvConsoleKind.Rubilnik => 2,
        KuvConsoleKind.Shakhtar => 3,
        KuvConsoleKind.Arsenal1 => 4,
        KuvConsoleKind.ArsenalVrreb => 6,
        KuvConsoleKind.ArsenalStealth => 3,
        KuvConsoleKind.ArsenalPro => 6,
        KuvConsoleKind.BastionStandard => 8,
        KuvConsoleKind.BastionPro => 12,
        KuvConsoleKind.ManualPost => 1,
        _ => 2,
    };

    public static bool SupportsMirage(KuvConsoleKind kind) => kind == KuvConsoleKind.ArsenalVrreb;

    public static string TitleLoc(KuvConsoleKind kind) => kind switch
    {
        KuvConsoleKind.Rubilnik => "kuv-console-rubilnik-title",
        KuvConsoleKind.Shakhtar => "kuv-console-shakhtar-title",
        KuvConsoleKind.Arsenal1 => "kuv-console-arsenal1-title",
        KuvConsoleKind.ArsenalVrreb => "kuv-console-vrreb-title",
        KuvConsoleKind.ArsenalStealth => "kuv-console-stealth-title",
        KuvConsoleKind.ArsenalPro => "kuv-console-pro-title",
        KuvConsoleKind.BastionStandard => "kuv-console-bastion-standard-title",
        KuvConsoleKind.BastionPro => "kuv-console-bastion-pro-title",
        KuvConsoleKind.ManualPost => "kuv-console-manual-title",
        _ => "kuv-console-rubilnik-title",
    };
}
