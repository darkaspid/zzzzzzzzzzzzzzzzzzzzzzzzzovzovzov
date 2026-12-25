using System.Numerics;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared._Scab.Vehicles;

/// <summary>Клиент -> сервер: игрок в машине держит огонь. Стреляют все точки его места (Seat), у которых готов затвор.</summary>
[Serializable, NetSerializable]
public sealed class ScabVehicleFireEvent : EntityEventArgs
{
    public NetEntity Vehicle;
    public Vector2 Target;

    public ScabVehicleFireEvent() { }
    public ScabVehicleFireEvent(NetEntity vehicle, Vector2 target) { Vehicle = vehicle; Target = target; }
}

/// <summary>Снаряд машины: не сталкивается с собственной машиной; может рваться при попадании.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class ScabVehicleBulletComponent : Component
{
    /// <summary>Сетевое поле: клиент по нему знает, чей это выстрел (отдача, вспышка).</summary>
    [ViewVariables, AutoNetworkedField] public EntityUid Vehicle;
    [ViewVariables] public bool Exploded;
    [DataField] public VehicleBulletKind Kind = VehicleBulletKind.Tracer;
    [DataField] public float ExplosionTotal;
    [DataField] public float ExplosionSlope = 4f;
    [DataField] public float ExplosionMaxTile = 10f;

    // Локальное состояние клиентских эффектов (дымный след, точка попадания)
    [ViewVariables] public Vector2 LastPos;
    [ViewVariables] public bool HasLast;
    [ViewVariables] public float TrailAccum;
}