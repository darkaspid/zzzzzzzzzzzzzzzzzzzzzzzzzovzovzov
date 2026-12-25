using Robust.Shared.Audio;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._Goobstation.Bubbles;

[Serializable, NetSerializable]
public enum BubbleWandMode : byte
{
    /// <summary>A gentle stream of mixed-size bubbles.</summary>
    Stream,
    /// <summary>A fast, wide spray of many small bubbles.</summary>
    Burst,
    /// <summary>One enormous bubble that releases a swarm of daughter bubbles when it pops.</summary>
    Giant,
}

/// <summary>
///     A wand with a loop that holds a soap film. Blow through it (use in hand / click a target)
///     to release bubbles. Alt-click (alternative verb) switches the blowing mode.
///     Dip it into a <see cref="BubbleSolutionBottleComponent"/> to refill the film.
/// </summary>
[RegisterComponent]
public sealed partial class BubbleWandComponent : Component
{
    [DataField] public float MaxFilm = 20f;
    [DataField] public float Film = 20f;

    [DataField] public BubbleWandMode Mode = BubbleWandMode.Stream;

    /// <summary>Seconds between two blows in Stream mode (other modes scale it).</summary>
    [DataField] public float BlowCooldown = 1.4f;

    [DataField] public int MinBubbles = 4;
    [DataField] public int MaxBubbles = 8;
    [DataField] public int MinBurst = 10;
    [DataField] public int MaxBurst = 16;

    /// <summary>Half-angle of the blowing cone, radians.</summary>
    [DataField] public float Spread = 0.38f;

    /// <summary>Base launch speed in tiles/s.</summary>
    [DataField] public float BlowSpeed = 2.7f;

    [DataField] public float SmallChance = 0.58f;
    [DataField] public float MediumChance = 0.32f; // the rest is large

    [DataField] public float SmallCost = 0.5f;
    [DataField] public float MediumCost = 1f;
    [DataField] public float LargeCost = 2f;
    [DataField] public float GiantCost = 6f;

    [DataField] public EntProtoId SmallBubble = "SoapBubbleSmall";
    [DataField] public EntProtoId MediumBubble = "SoapBubbleMedium";
    [DataField] public EntProtoId LargeBubble = "SoapBubbleLarge";
    [DataField] public EntProtoId GiantBubble = "SoapBubbleGiant";

    [DataField]
    public SoundSpecifier BlowSound = new SoundPathSpecifier("/Audio/_Goobstation/Effects/Bubbles/blow.ogg",
        AudioParams.Default.WithVariation(0.08f).WithVolume(-2f));

    [DataField]
    public SoundSpecifier DipSound = new SoundPathSpecifier("/Audio/_Goobstation/Effects/Bubbles/dip.ogg",
        AudioParams.Default.WithVolume(-3f));

    [DataField]
    public SoundSpecifier ModeSound = new SoundPathSpecifier("/Audio/_Goobstation/Effects/Bubbles/mode.ogg",
        AudioParams.Default.WithVolume(-6f));

    [ViewVariables]
    public TimeSpan NextBlow;
}
