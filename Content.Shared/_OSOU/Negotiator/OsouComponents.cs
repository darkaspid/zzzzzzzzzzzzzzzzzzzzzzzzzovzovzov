#define OSOU_BLOODSTREAM
#define OSOU_PULLER
#define OSOU_HELD_SPEED
#define OSOU_CLOTHSPEED
#define OSOU_LISTEN
#define OSOU_RADIO_CHANNELS
#define OSOU_RADIO_RECEIVE
#define OSOU_RADIO_JAM
#define OSOU_PAPER_CONTENT
#define OSOU_SUITSENSOR
#define OSOU_CABLE
#define OSOU_FLASH
#define OSOU_FOOTSTEP_EVENT
#define OSOU_DOOR
#define OSOU_WELD
#define OSOU_SILENT_STEPS
#define OSOU_EXPLOSIVE
#define OSOU_KEYS
using System.Numerics;
using Robust.Shared.GameObjects;
using Robust.Shared.GameStates;
using Robust.Shared.Map;
using Robust.Shared.Serialization;
using Robust.Shared.Serialization.Manager.Attributes;
using Robust.Shared.Timing;
using Content.Shared.DoAfter;

namespace Content.Shared._OSOU.Negotiator;

public enum OsouMarkType : byte { Danger, Explosive, Disk, Enemy, Objective, Beacon }
public enum OsouVisionMode : byte { Off, Night, Thermal }

/// <summary>КС-6П «Бастион-П»: вся логика скафандра. Состояние рантайма не сериализуется.</summary>
[RegisterComponent]
public sealed partial class OsouSuitComponent : Component
{
    public EntityUid? Wearer;

    // батарея мегареактора
    [DataField] public float MaxCharge = 1800f;
    [DataField] public float Charge = 1800f;

    // энергощит
    [DataField] public float MaxShield = 90f;
    [DataField] public float Shield = 90f;
    [DataField] public float ShieldRegenPerSecond = 18f;
    [DataField] public float ShieldChargeCost = 0.8f;          // заряда батареи на 1 ед. восстановленного щита
    [DataField] public float ShieldAbsorbCost = 0.5f;          // заряда на 1 ед. поглощённого урона
    [DataField] public TimeSpan ShieldDelay = TimeSpan.FromSeconds(5);
    public TimeSpan LastHit;

    // динамическая защита
    [DataField] public float BaseCoef = 0.9f;
    [DataField] public float AdaptStep = 0.12f;
    [DataField] public float MinCoef = 0.5f;
    [DataField] public float MaxCoef = 1.2f;
    public Dictionary<string, float> Coefs = new();
    public TimeSpan NextDecay;
    public string LastDamageType = "";

    // жгут
    [DataField] public float TourniquetThreshold = 4f;
    [DataField] public float TourniquetCap = 0.8f;
    [DataField] public float TourniquetCost = 25f;
    public bool Tourniquet;

    // автоинъекторы
    [DataField] public int Injectors = 6;
    [DataField] public float InjectorUnits = 5f;
    [DataField] public float DamageBurstThreshold = 35f;
    [DataField] public TimeSpan InjectorCooldown = TimeSpan.FromSeconds(12);
    public TimeSpan NextInject;
    public float DamageWindowBase;
    public TimeSpan DamageWindowStart;
    public int LastMobState = -1;

    // дефибриллятор
    [DataField] public TimeSpan ReviveDelay = TimeSpan.FromSeconds(5);
    [DataField] public float ReviveCost = 250f;
    public TimeSpan? DeadSince;
    public bool ReviveTried;

    // невидимость
    [DataField] public float CloakDrainPerSecond = 14f;
    [DataField] public float CloakMinCharge = 80f;
    public bool Cloaked;
    public int PrevSensorMode;

    // экзоскелет
    [DataField] public float DoorBreakCost = 150f;
    public TimeSpan NextDoor;

    // телепорт
    [DataField] public TimeSpan TeleportDelay = TimeSpan.FromSeconds(2.5);
    [DataField] public float TeleportCost = 400f;
    [DataField] public float TeleportMinDistance = 25f;
    public TimeSpan NextTeleport;
    [DataField] public TimeSpan TeleportCooldown = TimeSpan.FromSeconds(60);

    // налобный фонарь
    public bool Flashlight;
    public bool AddedLight;
    public TimeSpan NextFlash;

    // мегареактор: медленная регенерация заряда
    [DataField] public float ChargeRegenPerSecond = 1.5f;

    public TimeSpan NextUpdate;
    public TimeSpan NextMedical;
    public TimeSpan NextMessage;
    public TimeSpan NextFx;
}

/// <summary>Метка «своего» — висит на носителе экипировки. Нужна визору и ботинкам.</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class OsouMemberComponent : Component { }

[RegisterComponent, NetworkedComponent]
public sealed partial class OsouCloakedComponent : Component
{
    /// <summary> true, если StealthComponent добавила маскировка (а не был у носителя изначально).</summary>
    public bool AddedStealth;
}

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class OsouVisorComponent : Component
{
    [DataField, AutoNetworkedField] public OsouVisionMode Mode = OsouVisionMode.Off;
    public EntityUid? Wearer;
    public bool AddedFlashImmunity;
}

/// <summary>Маркер «штатного оружия ОСОУ» для Smart-Link.</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class OsouIssueWeaponComponent : Component { }

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class OsouMarkComponent : Component
{
    [DataField, AutoNetworkedField] public OsouMarkType Type;
    [DataField, AutoNetworkedField] public TimeSpan Expire;
    public EntityUid? Owner;
}

[RegisterComponent]
public sealed partial class OsouBootsComponent : Component
{
    public EntityUid? Wearer;
    [DataField] public float GroundedFraction = 0.9f;       // доля эл. урона, отводимая в пол
    [DataField] public float GroundShockDamage = 12f;
    [DataField] public float GroundShockRange = 1.6f;
    [DataField] public float WeaponLeashChance = 1f;
    public bool Jetpack;
    public bool WallGrip;
    public bool AutoMagnet = true;
    public bool AddedAir;
    public TimeSpan NextUpdate;
    public TimeSpan NextShock;
    [DataField] public float JetpackDrainPerSecond = 9f;
    [DataField] public float JetpackClimbSpeed = 7f;
    [DataField] public bool JetpackHover = true;
    [DataField] public float JetpackDescendSpeed = 5f;
    [DataField] public float WallClimbSpeed = 4f;
    [DataField] public float WallDescendSpeed = 3f;
    [DataField] public float WallGripRange = 0.75f;
}

[RegisterComponent]
public sealed partial class OsouHeadsetComponent : Component
{
    public EntityUid? Wearer;
    [DataField] public bool CommandSink;                      // получатель записей («командир»)
    [DataField] public bool Recording = true;
    [DataField] public bool StressAnalyzer = true;
    [DataField] public int MaxLog = 60;
    public List<string> Log = new();
    public bool AddedListener;
    public Dictionary<EntityUid, TimeSpan> StressCooldown = new();
}

[RegisterComponent]
public sealed partial class OsouMegaphoneComponent : Component
{
    [DataField] public bool Active;
    [DataField] public float Range = 28f;
    [DataField] public float JamRange = 10f;
    public TimeSpan NextJam;
}

[RegisterComponent]
public sealed partial class OsouJammedComponent : Component { public TimeSpan Until; }

[RegisterComponent]
public sealed partial class OsouWhiteFlagComponent : Component { public TimeSpan NextWave; }

[RegisterComponent]
public sealed partial class OsouNotebookComponent : Component { }

[RegisterComponent]
public sealed partial class OsouBeaconComponent : Component
{
    [DataField] public TimeSpan Cooldown = TimeSpan.FromSeconds(30);
    [DataField] public TimeSpan MarkLifetime = TimeSpan.FromSeconds(180);
    public TimeSpan Next;
}

[Serializable, NetSerializable]
public sealed partial class OsouTeleportDoAfterEvent : SimpleDoAfterEvent
{
    public bool ToShuttle;
}

[Serializable, NetSerializable]
public sealed class OsouMarkRequestEvent : EntityEventArgs
{
    public NetCoordinates Coordinates;
    public OsouMarkType Type;
    public OsouMarkRequestEvent(NetCoordinates coordinates, OsouMarkType type) { Coordinates = coordinates; Type = type; }
}
