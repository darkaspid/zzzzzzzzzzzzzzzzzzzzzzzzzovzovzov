using Robust.Shared.Serialization;

namespace Content.Shared._Goobstation.Bubbles;

[Serializable, NetSerializable]
public enum BubbleWandVisuals : byte
{
    /// <summary>bool: is there soap film on the loop.</summary>
    Film,
}

[Serializable, NetSerializable]
public enum BubbleMachineVisuals : byte
{
    /// <summary>bool: machine is running.</summary>
    On,
}
