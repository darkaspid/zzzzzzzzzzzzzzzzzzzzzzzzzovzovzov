using Content.Shared.Actions;
using Content.Shared.DoAfter;
using Robust.Shared.Serialization;

namespace Content.Shared._Scab.Vehicles;

[Serializable, NetSerializable]
public sealed partial class ScabVehicleEnterDoAfterEvent : DoAfterEvent
{
    [DataField] public string SeatId = string.Empty;

    public ScabVehicleEnterDoAfterEvent() { }
    public ScabVehicleEnterDoAfterEvent(string seatId) { SeatId = seatId; }

    public override DoAfterEvent Clone() => this;
}

[Serializable, NetSerializable]
public sealed partial class ScabVehicleRepairDoAfterEvent : SimpleDoAfterEvent { }

public sealed partial class ScabVehicleExitActionEvent : InstantActionEvent { }