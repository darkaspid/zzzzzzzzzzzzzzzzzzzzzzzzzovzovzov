using Content.Shared.Damage;
using Robust.Shared.Audio;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;
using Robust.Shared.Serialization.Manager.Attributes;

namespace Content.Shared._Portal.Turrets;

[Serializable, NetSerializable]
public enum PortalTurretVisuals : byte
{
    State
}

[Serializable, NetSerializable]
public enum PortalTurretState : byte
{
    Idle,
    Deploying,
    Active,
    Searching,
    Tipped,
    Disabled,
    Dead
}

public enum PortalTurretKind : byte
{
    Normal,
    Defective,
    Rocket,
    Franken,
    Hover
}

[RegisterComponent]
public sealed partial class PortalTurretComponent : Component
{
    [DataField] public PortalTurretKind Kind = PortalTurretKind.Normal;

    /// <summary>Префикс ключей локали: n / d. Ключ: portal-turret-{prefix}-{category}-{i}</summary>
    [DataField] public string LinePrefix = "n";

    /// <summary>Категория -> количество реплик.</summary>
    [DataField] public Dictionary<string, int> Lines = new();

    /// <summary>Подмена категории (у дефектных нет своих реплик на каждое событие).</summary>
    [DataField] public Dictionary<string, string> LineMap = new();

    [DataField] public int Health = 60;
    [DataField] public float Range = 9f;
    [DataField] public float DeployTime = 0.7f;
    [DataField] public float LockTime = 0.25f;
    [DataField] public float FireDelay = 0.12f;
    [DataField] public float HitChance = 0.55f;
    [DataField] public float LoseTargetTime = 1.5f;
    [DataField] public float SearchTime = 8f;
    [DataField] public float TipTime = 6f;
    [DataField] public float TipDamage = 6f;
    [DataField] public float SpeechCooldown = 2.5f;
    [DataField] public bool CanTip = true;
    [DataField] public bool CanSpeak = true;
    [DataField] public bool Blank;

    [DataField] public DamageSpecifier Damage = new();
    [DataField] public EntProtoId? Tracer;
    [DataField] public EntProtoId? Projectile;
    [DataField] public float ProjectileSpeed = 11f;

    [DataField] public SoundSpecifier? ActivateSound;
    [DataField] public SoundSpecifier? AlarmSound;
    [DataField] public SoundSpecifier? AlertSound;
    [DataField] public SoundSpecifier? DeploySound;
    [DataField] public SoundSpecifier? DeathSound;
    [DataField] public SoundSpecifier? PingSound;
    [DataField] public SoundSpecifier? RetractSound;
    [DataField] public SoundSpecifier? FireSound;

    // ---- рантайм ----
    public PortalTurretState State = PortalTurretState.Idle;
    public EntityUid? Target;
    public bool Held;
    public bool Flying;
    public TimeSpan NextScan;
    public TimeSpan NextFire;
    public TimeSpan NextSpeak;
    public TimeSpan NextPing;
    public TimeSpan NextWander;
    public TimeSpan NextBlockedSpeech;
    public TimeSpan StateEnds;
    public TimeSpan LastSeen;
    public Dictionary<string, float> LastDamage = new();
    public Angle SearchBase;
}

/// <summary>Турели не атакуют сущность с этим компонентом.</summary>
[RegisterComponent]
public sealed partial class PortalTurretIgnoreComponent : Component
{
}

/// <summary>Дефектные турели при виде такой цели говорят реплики "Уитли".</summary>
[RegisterComponent]
public sealed partial class PortalWheatleyTargetComponent : Component
{
}