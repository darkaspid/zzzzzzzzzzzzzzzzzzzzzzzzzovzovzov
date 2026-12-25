using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._Goobstation.Bubbles;

/// <summary>
///     A drifting soap bubble. Pops on contact, when poked/damaged, when its lifetime ends,
///     in vacuum / low pressure, or in scorching air. Popping can chain to nearby bubbles and
///     release daughter bubbles.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class SoapBubbleComponent : Component
{
    [DataField] public float MinLifetime = 7f;
    [DataField] public float MaxLifetime = 14f;

    /// <summary>Random air currents only nudge the bubble while it is slower than this (tiles/s).</summary>
    [DataField] public float DriftSpeed = 0.35f;
    [DataField] public float DriftImpulse = 0.12f;

    /// <summary>Below this pressure (kPa) the film boils away and the bubble pops.</summary>
    [DataField] public float MinPressure = 20f;

    /// <summary>Above this temperature (K) the film evaporates instantly.</summary>
    [DataField] public float MaxTemperature = 400f;

    /// <summary>Seconds in which the creator's own body does not pop the bubble.</summary>
    [DataField] public float OwnerGrace = 0.6f;

    [DataField] public EntProtoId PopEffect = "SoapBubblePopEffectMedium";

    [DataField]
    public SoundSpecifier PopSound = new SoundCollectionSpecifier("SoapBubblePopMedium");

    // ---- chain reaction ----
    /// <summary>Chance for each bubble within <see cref="ChainRadius"/> to pop shortly after this one.</summary>
    [DataField] public float ChainChance = 0.3f;
    [DataField] public float ChainRadius = 0.75f;

    // ---- daughter bubbles ----
    [DataField] public EntProtoId? ReleaseProto;
    [DataField] public int MinReleased;
    [DataField] public int MaxReleased;
    [DataField] public float ReleaseSpeed = 0.9f;

    // ---- sparkles ----
    [DataField] public EntProtoId? GlintEffect;
    [DataField] public float MinGlintInterval = 1.2f;
    [DataField] public float MaxGlintInterval = 3f;

    /// <summary>Chance of a flavour message when this bubble bursts on a creature.</summary>
    [DataField] public float SplashChance = 0.2f;

    /// <summary>Client visuals: bobbing amplitude in tiles.</summary>
    [DataField] public float BobAmount = 0.05f;

    /// <summary>Client visuals: surface-tension oscillation amplitude.</summary>
    [DataField] public float WobbleAmount = 0.05f;

    [DataField, AutoNetworkedField]
    public float WobblePhase;

    // runtime (server)
    public TimeSpan SpawnedAt;
    public TimeSpan ExpireAt;
    public TimeSpan NextDrift;
    public TimeSpan NextAirCheck;
    public TimeSpan NextGlint;
    public EntityUid? Owner;
    public bool Popped;
}
