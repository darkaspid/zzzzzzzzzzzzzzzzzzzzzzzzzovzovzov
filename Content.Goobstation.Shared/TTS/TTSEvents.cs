using Robust.Shared.Serialization;

namespace Content.Goobstation.Shared.TTS;

/// <summary>
/// Request to play preview TTS sound for voice selection
/// </summary>
[Serializable, NetSerializable]
public sealed class RequestPreviewTTSEvent : EntityEventArgs
{
    public string VoiceId { get; }

    public RequestPreviewTTSEvent(string voiceId)
    {
        VoiceId = voiceId;
    }
}

public sealed class PreviewTTSEvent : EntityEventArgs
{
    public string VoiceId { get; }

    public PreviewTTSEvent(string voiceId)
    {
        VoiceId = voiceId;
    }
}

/// <summary>
/// Event with TTS audio data to play on client
/// </summary>
[Serializable, NetSerializable]
public sealed class PlayTTSEvent : EntityEventArgs
{
    public byte[] Data { get; }
    public NetEntity? SourceUid { get; }
    public bool IsRadio { get; }
    public bool IsWhisper { get; }

    public PlayTTSEvent(byte[] data, NetEntity? sourceUid = null, bool isRadio = false, bool isWhisper = false)
    {
        Data = data;
        SourceUid = sourceUid;
        IsRadio = isRadio;
        IsWhisper = isWhisper;
    }
}

/// <summary>
/// Event to transform speaker voice (for voice mask, etc.)
/// </summary>
public sealed class TransformSpeakerVoiceEvent : EntityEventArgs
{
    public EntityUid Speaker { get; }
    public string VoiceId { get; set; }

    public TransformSpeakerVoiceEvent(EntityUid speaker, string voiceId)
    {
        Speaker = speaker;
        VoiceId = voiceId;
    }
}
