using Content.Goobstation.Common.CCVar;
using Content.Goobstation.Shared.TTS;
using Content.Shared.GameTicking;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Robust.Client.Audio;
using Robust.Client.Player;
using Robust.Client.ResourceManagement;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Configuration;
using Robust.Shared.ContentPack;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Goobstation.Client.TTS;

/// <summary>
/// Plays TTS audio. Voice effects are already baked in by the server; only distance and volume live here.
/// </summary>
public sealed partial class TTSSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IResourceManager _res = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private AudioSystem _audio = default!;
    [Dependency] private MobStateSystem _mobState = default!;

    private static readonly MemoryContentRoot ContentRoot = new();
    private static readonly ResPath Prefix = ResPath.Root / "TTS";
    private static bool _contentRootAdded;

    private const float MinimalVolume = -10f;
    private const float WhisperPenalty = 8f;
    private const float UnconsciousPenalty = 8f;
    private const int MaxQueue = 4;
    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(0.25);

    // Radio is queued apart from speech so a busy channel never delays the person next to you.
    private readonly Dictionary<(NetEntity?, bool Radio), Channel> _channels = new();
    private readonly List<(NetEntity?, bool)> _finished = new();

    private float _radioVolume;
    private float _volume;
    private bool _ttsEnabled;
    private int _fileIdx;

    private sealed partial class Channel
    {
        public readonly Queue<PlayTTSEvent> Queue = new();
        public TimeSpan BusyUntil;
    }

    public override void Initialize()
    {
        base.Initialize();
        if (!_contentRootAdded)
        {
            _contentRootAdded = true;
            _res.AddRoot(Prefix, ContentRoot);
        }

        SubscribeLocalEvent<PreviewTTSEvent>(ev => RaiseNetworkEvent(new RequestPreviewTTSEvent(ev.VoiceId)));
        Subs.CVar(_cfg, GoobCVars.TTSEnabled, OnEnabledChanged, true);
        Subs.CVar(_cfg, GoobCVars.TTSRadioVolume, v => _radioVolume = v, true);
        Subs.CVar(_cfg, GoobCVars.TTSVolume, v => _volume = v, true);
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _channels.Clear();
    }

    private void OnEnabledChanged(bool value)
    {
        _ttsEnabled = value;
        if (!value)
            _channels.Clear();
    }

    [SubscribeNetworkEvent]
    private void OnRoundRestartCleanup(RoundRestartCleanupEvent ev)
    {
        _channels.Clear();
    }

    [SubscribeNetworkEvent]
    private void OnPlayTTS(PlayTTSEvent ev)
    {
        if (!_ttsEnabled || (ev.IsRadio ? _radioVolume : _volume) <= 0)
            return;

        var key = (ev.SourceUid, ev.IsRadio);
        if (!_channels.TryGetValue(key, out var channel))
            _channels[key] = channel = new Channel();

        if (channel.Queue.Count >= MaxQueue)
            channel.Queue.Dequeue();

        channel.Queue.Enqueue(ev);
    }

    public override void FrameUpdate(float frameTime)
    {
        _finished.Clear();
        foreach (var (key, channel) in _channels)
        {
            if (_timing.RealTime < channel.BusyUntil)
                continue;

            if (channel.Queue.TryDequeue(out var ev))
                channel.BusyUntil = _timing.RealTime + Play(ev) + Pause;
            else
                _finished.Add(key);
        }

        foreach (var key in _finished)
        {
            _channels.Remove(key);
        }
    }

    private TimeSpan Play(PlayTTSEvent ev)
    {
        EntityUid? source = null;
        if (!ev.IsRadio && ev.SourceUid != null)
        {
            // Never turn an unseen nearby speaker into a voice in your head.
            if (!TryGetEntity(ev.SourceUid.Value, out source))
                return TimeSpan.Zero;
        }

        var filePath = new ResPath($"{_fileIdx++}.audio");
        ContentRoot.AddOrUpdateFile(filePath, ev.Data);

        try
        {
            var resource = new AudioResource();
            resource.Load(IoCManager.Instance!, Prefix / filePath);

            var volume = MinimalVolume + SharedAudioSystem.GainToVolume(ev.IsRadio ? _radioVolume : _volume);
            if (ev.IsWhisper)
                volume -= WhisperPenalty;

            if (_player.LocalEntity is { } local
                && TryComp<MobStateComponent>(local, out var mob)
                && _mobState.IsIncapacitated(local, mob))
                volume -= UnconsciousPenalty;

            var audioParams = AudioParams.Default
                .WithVolume(volume)
                .WithMaxDistance(ev.IsWhisper ? 6f : 15f);
            var specifier = new ResolvedPathSpecifier(Prefix / filePath);

            if (source != null)
                _audio.PlayEntity(resource.AudioStream, source.Value, specifier, audioParams);
            else
                _audio.PlayGlobal(resource.AudioStream, specifier, audioParams);

            return resource.AudioStream.Length;
        }
        catch (Exception e)
        {
            Log.Error($"Failed to play TTS audio: {e}");
            return TimeSpan.Zero;
        }
        finally
        {
            ContentRoot.RemoveFile(filePath);
        }
    }
}
