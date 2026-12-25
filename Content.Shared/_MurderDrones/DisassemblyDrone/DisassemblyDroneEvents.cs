// Сгенерировано Add-DisassemblyDrones.ps1
using Content.Shared.Actions;
using Content.Shared.DoAfter;
using Robust.Shared.Serialization;

namespace Content.Shared._MurderDrones.DisassemblyDrone;

public sealed partial class DisassemblyTailAcidEvent : EntityTargetActionEvent
{
}

public sealed partial class DisassemblyChargeEvent : EntityTargetActionEvent
{
}

public sealed partial class DisassemblyArmSwapEvent : InstantActionEvent
{
}

public sealed partial class DisassemblySetArmModeEvent : InstantActionEvent
{
    [DataField("mode")]
    public string Mode = string.Empty;
}

// Отдельные события для каждой руки, чтобы передавать их через YAML
public sealed partial class DisassemblyArmClawsEvent : InstantActionEvent
{
}

public sealed partial class DisassemblyArmBladeEvent : InstantActionEvent
{
}

public sealed partial class DisassemblyArmMaulEvent : InstantActionEvent
{
}

public sealed partial class DisassemblyArmRocketEvent : InstantActionEvent
{
}

public sealed partial class DisassemblyArmSmgEvent : InstantActionEvent
{
}

public sealed partial class DisassemblyArmEmpEvent : InstantActionEvent
{
}

public sealed partial class DisassemblyArmShurikenEvent : InstantActionEvent
{
}

public sealed partial class DisassemblyDashEvent : InstantActionEvent
{
}

[Serializable, NetSerializable]
public sealed partial class DroneChargeDoAfterEvent : SimpleDoAfterEvent
{
}
