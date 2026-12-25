// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Serialization;

namespace Content.Goobstation.Shared.Emoting;

/// <summary>
///     Kinds of procedural emote animations. Each kind maps to a motion function on the client
///     (see Content.Goobstation.Client.Emoting.EmoteMotions).
/// </summary>
[Serializable, NetSerializable]
public enum EmoteAnimationKind : byte
{
    Backflip,
    Breakdance,
    Headspin,
    Pirouette,
    Moonwalk,
    Dab,
    Floss,
    Robot,
    Wiggle,
    Boogie,
    Bow,
    Cheer,
    Shiver,
    Cartwheel,
    Tantrum,
    Sway,
}

/// <summary>
///     Data-driven animated emote. Put it in the <c>event</c> field of an emote prototype:
///     <c>event: !type:AnimationEmoteEvent { kind: Breakdance }</c>.
///     The server validates (standing / alive / not busy) using <see cref="ResolvedDuration"/>,
///     the client plays the motion.
/// </summary>
[Serializable, NetSerializable, DataDefinition]
public sealed partial class AnimationEmoteEvent : EntityEventArgs
{
    [DataField(required: true)]
    public EmoteAnimationKind Kind;

    /// <summary>Seconds. 0 = default for the kind.</summary>
    [DataField]
    public float Duration;

    /// <summary>Amplitude multiplier (heights, sway, lean). Clamped to 0.25..2.</summary>
    [DataField]
    public float Intensity = 1f;

    /// <summary>Stop the animation as soon as the entity starts walking.</summary>
    [DataField]
    public bool InterruptOnMove = true;

    /// <summary>Allow living borg chassis to use it.</summary>
    [DataField]
    public bool AllowBorg;

    public float ResolvedDuration => Duration > 0f ? Duration : EmoteAnimationDefaults.GetDuration(Kind);

    public float ResolvedIntensity => Math.Clamp(Intensity, 0.25f, 2f);
}

public static class EmoteAnimationDefaults
{
    public static float GetDuration(EmoteAnimationKind kind) => kind switch
    {
        EmoteAnimationKind.Backflip => 0.55f,
        EmoteAnimationKind.Breakdance => 3.4f,
        EmoteAnimationKind.Headspin => 3.0f,
        EmoteAnimationKind.Pirouette => 1.3f,
        EmoteAnimationKind.Moonwalk => 2.4f,
        EmoteAnimationKind.Dab => 1.4f,
        EmoteAnimationKind.Floss => 2.6f,
        EmoteAnimationKind.Robot => 3.0f,
        EmoteAnimationKind.Wiggle => 1.3f,
        EmoteAnimationKind.Boogie => 3.6f,
        EmoteAnimationKind.Bow => 1.8f,
        EmoteAnimationKind.Cheer => 2.0f,
        EmoteAnimationKind.Shiver => 1.4f,
        EmoteAnimationKind.Cartwheel => 1.2f,
        EmoteAnimationKind.Tantrum => 1.6f,
        EmoteAnimationKind.Sway => 3.2f,
        _ => 1f,
    };
}
