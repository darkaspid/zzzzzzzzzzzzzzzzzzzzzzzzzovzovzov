namespace Content.Goobstation.Common.TTS;

/// <summary>
/// Raised (broadcast) after a radio message was delivered.
/// </summary>
public sealed class TTSRadioSentEvent(EntityUid source, string message, string language, List<EntityUid> receivers) : EntityEventArgs
{
    public EntityUid Source = source;
    public string Message = message;
    public string Language = language;
    public List<EntityUid> Receivers = receivers;
}
