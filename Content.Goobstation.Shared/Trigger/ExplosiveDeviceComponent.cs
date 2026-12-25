// SPDX-License-Identifier: AGPL-3.0-or-later
using Robust.Shared.Audio;
using Robust.Shared.Serialization;

namespace Content.Shared._Goobstation.Trigger;

[Serializable, NetSerializable]
public enum ExplosiveDeviceVisuals : byte
{
    Armed
}

[RegisterComponent]
public sealed partial class ExplosiveDeviceComponent : Component
{
    [DataField] public string TriggerSlot = "payloadTrigger";
    [DataField] public float ArmDelay = 5f;
    [DataField] public bool AllowManualDetonation;
    [DataField] public float FuseTime = 3f;
    [DataField] public SoundSpecifier? BeepSound;

    [DataField] public bool UnremovableUntilDisarmed;
    [DataField] public bool RequiresWireDisarm;

    [DataField] public bool Armed;

    public TimeSpan? ArmAt;
    public TimeSpan? FuseAt;
    public TimeSpan NextBeep;
    public EntityUid? User;
    public bool Detonated;
}