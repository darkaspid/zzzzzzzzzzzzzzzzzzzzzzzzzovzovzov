// SPDX-License-Identifier: AGPL-3.0-or-later
using Content.Shared.Atmos;
using Content.Shared.Mobs;
using Content.Shared.Radio;
using Robust.Shared.Prototypes;

namespace Content.Shared._Goobstation.Trigger;

/// <summary>Logic trigger. Intentionally does nothing yet - reserved for future logic (AND/OR/NOT of other triggers).</summary>
[RegisterComponent]
public sealed partial class LogicTriggerComponent : Component
{
}

/// <summary>
/// Works together with TriggerOnVoiceComponent on the same entity: the recorded key phrase
/// is also matched against radio messages on the listed channels.
/// </summary>
[RegisterComponent]
public sealed partial class TriggerOnRadioVoiceComponent : Component
{
    [DataField] public HashSet<ProtoId<RadioChannelPrototype>> Channels = new() { "Common" };
}

/// <summary>Fires when the light level around the entity changes by at least Threshold.</summary>
[RegisterComponent]
public sealed partial class TriggerOnLightChangeComponent : Component
{
    [DataField] public string? KeyOut = "trigger";
    [DataField] public float Threshold = 0.25f;
    [DataField] public float Range = 8f;
    [DataField] public float Interval = 0.5f;

    public float? LastLevel;
    public TimeSpan NextUpdate;
}

/// <summary>Fires when the mob carrying/wearing this entity enters one of States.</summary>
[RegisterComponent]
public sealed partial class TriggerOnPulseComponent : Component
{
    [DataField] public string? KeyOut = "trigger";
    [DataField] public HashSet<MobState> States = new() { MobState.Critical, MobState.Dead };
}

/// <summary>Fires on pressure swings, extreme temperature or dangerous gases in the surrounding air.</summary>
[RegisterComponent]
public sealed partial class TriggerOnAtmosComponent : Component
{
    [DataField] public string? KeyOut = "trigger";
    /// <summary>kPa difference between two samples.</summary>
    [DataField] public float PressureDelta = 20f;
    [DataField] public float MaxTemperature = 360f;
    [DataField] public float MinTemperature = 255f;
    /// <summary>Moles of a watched gas needed to fire.</summary>
    [DataField] public float GasThreshold = 0.2f;
    [DataField] public List<Gas> Gases = new() { Gas.Plasma, Gas.Tritium, Gas.Ammonia, Gas.Frezon };
    [DataField] public float Interval = 1f;

    public float? LastPressure;
    public TimeSpan NextUpdate;
}
