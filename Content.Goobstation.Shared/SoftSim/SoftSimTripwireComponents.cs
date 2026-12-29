// SPDX-FileCopyrightText: 2026 SoftSim contributors
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using Content.Shared.DoAfter;
using Robust.Shared.Serialization;

namespace Content.Goobstation.Shared.SoftSim;

[RegisterComponent]
public sealed partial class SoftSimTripwireComponent : Component
{
    public const string ContainerId = "softsim_device";

    /// <summary>How far past the line something can stretch the wire before it fires, in tiles.</summary>
    [DataField]
    public float Slack = 0.25f;

    [DataField]
    public TimeSpan ArmDelay = TimeSpan.FromSeconds(3);

    /// <summary>Grenade and charge fuses are shortened to this.</summary>
    [DataField]
    public TimeSpan Fuse = TimeSpan.FromSeconds(0.4);

    [DataField]
    public TimeSpan FireTime = TimeSpan.FromSeconds(1.5);

    [ViewVariables]
    public TimeSpan ArmedAt;
}

[RegisterComponent]
public sealed partial class SoftSimTripwireCoilComponent : Component;

/// <summary>Inserting or removing the device.</summary>
[Serializable, NetSerializable]
public sealed partial class SoftSimTripwireDoAfterEvent : SimpleDoAfterEvent;

[Serializable, NetSerializable]
public enum SoftSimTripwireVisuals : byte
{
    State,
}

[Serializable, NetSerializable]
public enum SoftSimTripwireState : byte
{
    Empty,
    Arming,
    Armed,
}
