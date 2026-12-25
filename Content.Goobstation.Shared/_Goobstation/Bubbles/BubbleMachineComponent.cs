using Robust.Shared.Audio;
using Robust.Shared.Prototypes;

namespace Content.Shared._Goobstation.Bubbles;

/// <summary>
///     A party bubble machine. Activate (E / use in hand) to toggle; it spits out bubbles in all
///     directions until it runs out of solution. Refill it with a <see cref="BubbleSolutionBottleComponent"/>.
/// </summary>
[RegisterComponent]
public sealed partial class BubbleMachineComponent : Component
{
    [DataField] public bool Enabled;
    [DataField] public float MaxFuel = 100f;
    [DataField] public float Fuel = 100f;
    [DataField] public float CostPerBubble = 0.35f;
    [DataField] public float Interval = 0.7f;
    [DataField] public int MinPerEmit = 2;
    [DataField] public int MaxPerEmit = 4;
    [DataField] public float EmitSpeed = 1.1f;

    [DataField] public EntProtoId SmallBubble = "SoapBubbleSmall";
    [DataField] public EntProtoId MediumBubble = "SoapBubbleMedium";
    [DataField] public EntProtoId LargeBubble = "SoapBubbleLarge";

    [DataField]
    public SoundSpecifier PuffSound = new SoundPathSpecifier("/Audio/_Goobstation/Effects/Bubbles/puff.ogg",
        AudioParams.Default.WithVolume(-9f).WithVariation(0.1f).WithMaxDistance(8f));

    [DataField]
    public SoundSpecifier ToggleSound = new SoundPathSpecifier("/Audio/_Goobstation/Effects/Bubbles/mode.ogg",
        AudioParams.Default.WithVolume(-4f));

    [ViewVariables]
    public TimeSpan NextEmit;
}
