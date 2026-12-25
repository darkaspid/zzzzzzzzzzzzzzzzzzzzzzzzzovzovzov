using System.Threading.Tasks;
using Content.Goobstation.Common.CCVar;
using Content.Goobstation.Common.TTS;
using Content.Goobstation.Shared.TTS;

using Content.Shared._EinsteinEngines.Language;
using Content.Shared._EinsteinEngines.Language.Systems;
using Content.Shared.Chat;
using Content.Shared.GameTicking;
using Content.Shared.Ghost;
using Robust.Shared.Configuration;
using Robust.Shared.Enums;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Goobstation.Server.TTS;

/// <summary>
/// System for generating TTS audio from entity speech and sending it to whoever can hear it.
/// </summary>
public sealed partial class TTSSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private ISharedPlayerManager _players = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedLanguageSystem _language = default!;
    [Dependency] private TTSManager _ttsManager = default!;

    private const string PreviewText = "Проверка связи. Так будет звучать ваш голос на станции.";

    private readonly Dictionary<ICommonSession, (TimeSpan Start, int Count)> _previewLimits = new();
    private bool _isEnabled;

    public override void Initialize()
    {
        Subs.CVar(_cfg, GoobCVars.TTSEnabled, v => _isEnabled = v, true);

        SubscribeLocalEvent<EntitySpokeEvent>(OnEntitySpoke);
        SubscribeLocalEvent<TTSRadioSentEvent>(OnRadioSent);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ => _previewLimits.Clear());
        SubscribeNetworkEvent<RequestPreviewTTSEvent>(OnPreviewTTS);
    }

    private async void OnPreviewTTS(RequestPreviewTTSEvent ev, EntitySessionEventArgs args)
    {
        if (!_isEnabled || !TryUsePreview(args.SenderSession))
            return;

        if (!ProtoMan.TryIndex<TTSVoicePrototype>(ev.VoiceId, out var voice))
            return;

        var ssml = TTSTextProcessor.ToSsml(PreviewText, TTSEffects.None);
        var sound = await _ttsManager.ConvertTextToSpeech(voice.Speaker, ssml, "wav");
        if (sound != null)
            sound = TTSAudioDsp.Process(sound, TTSEffects.None, voice.Speaker.GetHashCode(), voice.Speaker, 1.75f);
        if (sound != null)
            RaiseNetworkEvent(new PlayTTSEvent(sound), args.SenderSession);
    }

    private bool TryUsePreview(ICommonSession session)
    {
        var now = _timing.RealTime;
        var period = TimeSpan.FromSeconds(_cfg.GetCVar(GoobCVars.TTSRateLimitPeriod));
        if (!_previewLimits.TryGetValue(session, out var limit) || now - limit.Start > period)
            limit = (now, 0);

        if (limit.Count >= _cfg.GetCVar(GoobCVars.TTSRateLimitCount))
            return false;

        _previewLimits[session] = (limit.Start, limit.Count + 1);
        return true;
    }

    private async void OnEntitySpoke(EntitySpokeEvent args)
    {
        // Sign language and the like make no sound.
        if (!_isEnabled || !args.Language.SpeechOverride.RequireSpeech)
            return;

        if (!TryPrepare(args.Source, args.Message, out var voice, out var text))
            return;

        var fx = ResolveEffects(args.Source, args.Message);
        if (args.IsWhisper)
            fx |= TTSEffects.Whisper;

        var range = args.IsWhisper ? SharedChatSystem.WhisperMuffledRange : SharedChatSystem.VoiceRange;
        // Vacuum barely carries sound.
        if ((fx & TTSEffects.Vacuum) != 0)
            range = Math.Min(range, 1);

        var origin = _transform.GetMapCoordinates(args.Source);
        var clear = Filter.Empty();
        var muffled = Filter.Empty();
        var foreignClear = Filter.Empty();

        foreach (var session in _players.Sessions)
        {
            if (session.Status != SessionStatus.InGame || session.AttachedEntity is not { } listener)
                continue;

            var position = _transform.GetMapCoordinates(listener);
            if (position.MapId != origin.MapId)
                continue;

            var distance = (position.Position - origin.Position).Length();
            if (distance > range)
                continue;

            if (args.IsWhisper && distance > SharedChatSystem.WhisperClearRange && !HasComp<GhostComponent>(listener))
                muffled.AddPlayer(session);
            else if (_language.CanUnderstand(listener, args.Language.ID))
                clear.AddPlayer(session);
            else
                foreignClear.AddPlayer(session);
        }

        var source = GetNetEntity(args.Source);
        var whisper = args.IsWhisper;

        var sends = new List<Task>();
        if (clear.Count > 0)
            sends.Add(Speak(voice, text, fx, clear, source, false, whisper));
        if (foreignClear.Count > 0)
            sends.Add(Speak(voice, Obfuscate(text, args.Language), fx, foreignClear, source, false, whisper));
        if (muffled.Count > 0)
        {
            var mumble = TTSTextProcessor.Mumble(text, text.GetHashCode());
            sends.Add(Speak(voice, mumble, fx | TTSEffects.WhisperFar, muffled, source, false, whisper));
        }

        await Task.WhenAll(sends);
    }

    private async void OnRadioSent(TTSRadioSentEvent args)
    {
        if (!_isEnabled
            || !ProtoMan.TryIndex<LanguagePrototype>(args.Language, out var language)
            || !language.SpeechOverride.RequireSpeech
            || !TryPrepare(args.Source, args.Message, out var voice, out var text))
            return;

        var origin = _transform.GetMapCoordinates(args.Source);
        var understood = Filter.Empty();
        var foreign = Filter.Empty();
        var added = new HashSet<ICommonSession>();

        foreach (var receiver in args.Receivers)
        {
            // Headsets relay to the wearer, borgs and the AI receive directly.
            var listener = HasComp<ActorComponent>(receiver) ? receiver : Transform(receiver).ParentUid;
            if (listener == args.Source
                || HasComp<GhostComponent>(listener)
                || !TryComp<ActorComponent>(listener, out var actor)
                || !added.Add(actor.PlayerSession))
                continue;

            // Those close enough already hear the speaker's real voice.
            var position = _transform.GetMapCoordinates(listener);
            if (position.MapId == origin.MapId
                && (position.Position - origin.Position).Length() <= SharedChatSystem.WhisperClearRange)
                continue;

            if (_language.CanUnderstand(listener, language.ID))
                understood.AddPlayer(actor.PlayerSession);
            else
                foreign.AddPlayer(actor.PlayerSession);
        }

        var fx = ResolveEffects(args.Source, args.Message) | TTSEffects.Radio;
        var source = GetNetEntity(args.Source);

        var sends = new List<Task>();
        if (understood.Count > 0)
            sends.Add(Speak(voice, text, fx, understood, source, true, false));
        if (foreign.Count > 0)
            sends.Add(Speak(voice, Obfuscate(text, language), fx, foreign, source, true, false));

        await Task.WhenAll(sends);
    }

    private string Obfuscate(string text, LanguagePrototype language)
    {
        return TTSTextProcessor.Normalize(_language.ObfuscateSpeech(text, language), 0);
    }

    private bool TryPrepare(EntityUid source, string message, out TTSVoicePrototype voice, out string text)
    {
        voice = default!;
        text = string.Empty;

        if (!TryComp<TTSComponent>(source, out var tts) || tts.VoicePrototypeId is not { } id)
            return false;

        var transform = new TransformSpeakerVoiceEvent(source, ResolveVoiceId(source, id));
        RaiseLocalEvent(source, transform);

        if (!ProtoMan.TryIndex<TTSVoicePrototype>(transform.VoiceId, out var prototype))
        {
            Log.Warning($"Unknown TTS voice id '{transform.VoiceId}' on {source}");
            return false;
        }

        Log.Info($"TTS using voice '{prototype.ID}' with API speaker '{prototype.Speaker}' for {source}");

        voice = prototype;
        text = TTSTextProcessor.Normalize(message, _cfg.GetCVar(GoobCVars.TTSMaxLength));
        return text.Length > 0;
    }

    private async Task Speak(TTSVoicePrototype voice, string text, TTSEffects fx, Filter filter,
        NetEntity source, bool radio, bool whisper)
    {
        if (string.IsNullOrEmpty(text))
            return;

        var ssml = TTSTextProcessor.ToSsml(text, fx);
        var intensity = _cfg.GetCVar(GoobCVars.TTSAudioEffects)
            ? Math.Clamp(_cfg.GetCVar(GoobCVars.TTSEffectIntensity), 0.25f, 3f)
            : 1f;

        byte[]? sound = await _ttsManager.ConvertTextToSpeech(voice.Speaker, ssml, "wav");
        if (sound != null)
            sound = TTSAudioDsp.Process(
                sound,
                fx,
                text.GetHashCode(),
                voice.Speaker,
                intensity);

        // Also the fallback for APIs that refuse to produce WAV.
        sound ??= await _ttsManager.ConvertTextToSpeech(voice.Speaker, ssml);

        if (sound != null)
            RaiseNetworkEvent(new PlayTTSEvent(sound, source, radio, whisper), filter, recordReplay: false);
    }

    private static bool NeedsAudioEffects(TTSEffects fx)
    {
        // These are fully expressed through SSML.
        const TTSEffects ssmlOnly = TTSEffects.Wounded | TTSEffects.Hot | TTSEffects.Starving | TTSEffects.Shouting;
        return (fx & ~ssmlOnly) != 0;
    }
}
