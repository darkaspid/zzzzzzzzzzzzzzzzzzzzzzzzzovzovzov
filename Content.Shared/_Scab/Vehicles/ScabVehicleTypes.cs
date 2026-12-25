using System.Numerics;
using Content.Goobstation.Maths.FixedPoint;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;
using Robust.Shared.Serialization.Manager.Attributes;
using Robust.Shared.Utility;

namespace Content.Shared._Scab.Vehicles;

/// <summary>Сторона машины в ЛОКАЛЬНЫХ координатах. North = перед, South = зад.</summary>
[Serializable, NetSerializable]
public enum VehicleSide : byte { North, South, East, West }

[Serializable, NetSerializable]
public enum VehiclePartKind : byte { Chassis, Engine, Wheels, FuelTank, Cabin, Trunk, Tracks, Turret, AmmoRack }

/// <summary>Класс ходовой: от него зависят разворот на месте, таран и (дальше) крепления/оружие.</summary>
[Serializable, NetSerializable]
public enum VehicleClass : byte { Wheeled, HalfTrack, Tracked }

[Serializable, NetSerializable]
public enum VehicleVisuals : byte { Integrity, North, South, East, West, Destroyed, EngineHealth, Lights }

[Serializable, NetSerializable]
public enum VehicleEmitterKind : byte { Hit, Explosion, SmokeColumn, Sparks }

public static class ScabVehicleConst
{
    public static readonly ResPath SpriteRsi = new("/Textures/_Vehicles/shapes.rsi");
    public static readonly SpriteSpecifier ScabIcon = new SpriteSpecifier.Rsi(SpriteRsi, "base");

    public static string SeatContainer(string seatId) => "scab-seat-" + seatId;
}

[DataDefinition]
public sealed partial class VehicleSeat
{
    [DataField(required: true)] public string Id = default!;
    [DataField] public string Name = "scab-vehicle-seat-generic";
    [DataField] public string EnterVerb = "scab-vehicle-verb-enter-generic";
    [DataField] public bool IsDriver;
    [DataField] public VehicleSide Side = VehicleSide.East;
    [DataField] public float HitChance = 0.15f;
    [DataField] public float DamageShare = 0.35f;
    [DataField] public Vector2 ExitOffset = new(1.5f, 0f);
}

/// <summary>Точка крепления (стационарное оружие, прожектор). Пока только данные - логика в следующих частях.</summary>
[DataDefinition]
public sealed partial class VehicleHardpoint
{
    [DataField(required: true)] public string Id = default!;
    [DataField] public string Kind = "MachineGun";
    [DataField] public Vector2 Offset;
    [DataField] public VehicleSide Side = VehicleSide.South;
    [DataField] public string? Seat;

    // --- оружие (если Projectile задан, точка стреляет). Offset = положение дульного среза в локальных координатах.
    [DataField] public string? Projectile;
    [DataField] public float Cooldown = 0.1f;
    [DataField] public float Speed = 60f;
    /// <summary>Разброс, градусы (в обе стороны).</summary>
    [DataField] public float Spread = 2f;
    /// <summary>0 = стреляет строго по направлению Facing (танковая пушка - наводка корпусом). >0 = целится в курсор в пределах +-Arc от Facing.</summary>
    [DataField] public float Arc;
    /// <summary>Направление в градусах от носа (0 = вперёд, 180 = назад).</summary>
    [DataField] public float Facing;
    /// <summary>Размер магазина; 0 = бесконечно. После опустошения - перезарядка Reload секунд.</summary>
    [DataField] public int Ammo;
    [DataField] public float Reload = 5f;
    [DataField] public string? Sound;
    /// <summary>Деталь, без которой оружие не стреляет (например, turret).</summary>
    [DataField] public string? Part;
}

[DataDefinition]
public sealed partial class VehiclePart
{
    [DataField(required: true)] public string Id = default!;
    [DataField] public string Name = "scab-vehicle-part-generic";
    [DataField(required: true)] public VehiclePartKind Kind;
    [DataField(required: true)] public VehicleSide Side;
    [DataField] public float Weight = 1f;
    [DataField] public FixedPoint2 MaxHealth = 100;
    [DataField] public FixedPoint2 Health = -1;

    /// <summary>Локальная позиция детали (для эффектов: дым, искры, отлёт обломков).</summary>
    [DataField] public Vector2 FxOffset;

    /// <summary>Прототипы обломков, которые отлетают при разрушении детали.</summary>
    [DataField] public List<EntProtoId> Debris = new();

    /// <summary>Ключи слоёв спрайта, принадлежащих детали (скрываются при её разрушении).</summary>
    [DataField] public List<string> Layers = new();

    public bool Destroyed => Health <= 0;
    public float Fraction => MaxHealth <= 0 ? 0f : Math.Clamp(Health.Float() / MaxHealth.Float(), 0f, 1f);
}

/// <summary>Виды клиентской анимации слоёв: колёса (руление + бег протектора), гусеницы, руль в кабине, «земля» (тень/днище).</summary>
[Serializable, NetSerializable]
public enum VehicleAnimKind : byte { Wheel, Track, SteerHandle, Ground }

/// <summary>Тип снаряда: от него зависят дульная вспышка, дымный след и эффект попадания на клиенте.</summary>
[Serializable, NetSerializable]
public enum VehicleBulletKind : byte { Tracer, Heavy, Shell }

/// <summary>Слой анимируемой группы. Базовые значения генерирует скрипт, клиент двигает слой относительно них.</summary>
[DataDefinition]
public sealed partial class VehicleAnimLayer
{
    [DataField(required: true)] public string Key = default!;
    [DataField] public Vector2 Offset;
    /// <summary>Градусы.</summary>
    [DataField] public float Rotation;
    [DataField] public Color Color = Color.White;
    /// <summary>Полоса протектора/трака: бежит по кругу и плавно гаснет у краёв.</summary>
    [DataField] public bool Stripe;
}

[DataDefinition]
public sealed partial class VehicleAnimGroup
{
    [DataField(required: true)] public VehicleAnimKind Kind;
    /// <summary>Центр группы: вокруг него поворачиваются слои при руление.</summary>
    [DataField] public Vector2 Center;
    /// <summary>Длина пробега полос (колесо/гусеница).</summary>
    [DataField] public float Length;
    [DataField] public bool Steer;
    /// <summary>Максимальный угол поворота при полностью выкрученном руле, градусы.</summary>
    [DataField] public float MaxAngle = 28f;
    [DataField] public List<VehicleAnimLayer> Layers = new();
}