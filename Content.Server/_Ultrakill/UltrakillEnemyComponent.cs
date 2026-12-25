using System.Numerics;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.Manager.Attributes;

namespace Content.Server._Ultrakill;

public enum UltrakillKind { Filth, Stray, Schism, Soldier, Ferryman }

public enum FerrymanAttack
{
    None,
    OverheadCombo,   // 1. vertical swing -> horizontal strike
    KickSlam,        // 2. kick up -> strike down
    BackDashSpin,    // 3. dash back -> spinning oar strike with knockback
    OarBalanceSlam,  // 4. balance on oar -> slam + explosion (when player approaches)
    GapCloser,       // 5. dash strike to close distance (player far)
    Thrust,          // 6. straight thrust (player retreating)
    UpSwing,         // 7. upward swing (player airborne nearby)
    Lightning,       // 8. lightning with light pillar
}

public struct UltrakillStrike
{
    public TimeSpan At;
    public Vector2 Dir;
    public float Reach;
    public float Radius;
    public float Damage;
    public float Knock;
    public float Dash;
    public bool Splash;
    public string Type;
}

[RegisterComponent]
public sealed partial class UltrakillEnemyComponent : Component
{
    [DataField] public UltrakillKind Kind;
    [DataField] public float AggroRange = 30f;
    [DataField] public float MinRange = 0f;
    [DataField] public float MaxRange = 8f;
    [DataField] public float Windup = 0.8f;
    [DataField] public float AttackCooldown = 2f;
    [DataField] public float ProjectileSpeed = 8f;
    [DataField] public float Damage = 25f;
    [DataField] public EntProtoId Projectile = "UltrakillEnergyBall";

    public TimeSpan NextAttack;
    public TimeSpan? WindupEnd;
    public TimeSpan LastHit;
    public float Stuck;
    public bool Vertical;
    public bool Kick;
    public bool Telegraph;
    public FerrymanAttack Pending;
    public Vector2 PendingPos;
    public TimeSpan? LightningAt;
    public Vector2 LightningPos;
    public EntityUid? Pillar;
    public List<(TimeSpan At, Vector2 Dir)> Shots = new();
    public List<UltrakillStrike> Strikes = new();
    public HashSet<EntityUid> RecentlyHit = new();

    // --- Soldier pentagon volley state ---
    public int PentagonShotsLeft;
    public TimeSpan PentagonNextShot;
    public Vector2 PentagonTarget;
}

[RegisterComponent]
public sealed partial class UltrakillHordeSpawnerComponent : Component
{
    [DataField] public EntProtoId Prototype = "UltrakillFilth";
    [DataField] public int Count = 8;
    [DataField] public float Radius = 3f;
}