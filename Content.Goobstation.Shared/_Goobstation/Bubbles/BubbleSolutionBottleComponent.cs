namespace Content.Shared._Goobstation.Bubbles;

/// <summary>
///     A bottle of bubble solution. Dip a <see cref="BubbleWandComponent"/> in it to re-coat the loop.
/// </summary>
[RegisterComponent]
public sealed partial class BubbleSolutionBottleComponent : Component
{
    [DataField]
    public float MaxVolume = 120f;

    [DataField]
    public float Volume = 120f;
}
