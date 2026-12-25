namespace Content.Goobstation.Common.TTS;

/// <summary>
/// Put on clothing to choose how it distorts the wearer's TTS voice.
/// </summary>
[RegisterComponent]
public sealed partial class TTSVoiceModifierComponent : Component
{
    [DataField(required: true)]
    public TTSMuffle Muffle;
}

public enum TTSMuffle : byte
{
    None,
    Mask,
    GasMask,
    Helmet,
}
