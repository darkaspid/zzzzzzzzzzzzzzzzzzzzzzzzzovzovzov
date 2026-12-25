namespace Content.Goobstation.Server.TTS;

/// <summary>
/// Everything that can change how a line sounds. Flags combine freely.
/// </summary>
[Flags]
public enum TTSEffects : long
{
    None = 0,
    Critical = 1L << 0,
    Wounded = 1L << 1,
    Suffocating = 1L << 2,
    BloodLoss = 1L << 3,
    Exhausted = 1L << 4,
    StaminaCrit = 1L << 5,
    Cold = 1L << 6,
    Hot = 1L << 7,
    OnFire = 1L << 8,
    Drunk = 1L << 9,
    Jittering = 1L << 10,
    Starving = 1L << 11,
    Parched = 1L << 12,
    Asleep = 1L << 13,
    GasMask = 1L << 14,
    Mask = 1L << 15,
    Helmet = 1L << 16,
    Internals = 1L << 17,
    InContainer = 1L << 18,
    Vacuum = 1L << 19,
    Zombie = 1L << 20,
    Silicon = 1L << 21,
    Stunned = 1L << 22,
    Shouting = 1L << 23,
    Whisper = 1L << 24,
    Radio = 1L << 25,
    WhisperFar = 1L << 26,
}
