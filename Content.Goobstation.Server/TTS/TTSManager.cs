using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Content.Goobstation.Common.CCVar;
using Prometheus;
using Robust.Shared.Configuration;

namespace Content.Goobstation.Server.TTS;

public sealed partial class TTSManager
{
    private static readonly Histogram RequestTimings = Metrics.CreateHistogram(
        "tts_req_timings",
        "Timings of TTS API requests",
        new HistogramConfiguration()
        {
            LabelNames = new[] { "type" },
            Buckets = Histogram.ExponentialBuckets(.1, 1.5, 10),
        });

    private static readonly Counter WantedCount = Metrics.CreateCounter(
        "tts_wanted_count",
        "Amount of wanted TTS audio.");

    private static readonly Counter ReusedCount = Metrics.CreateCounter(
        "tts_reused_count",
        "Amount of reused TTS audio from cache.");

    [Dependency] private IConfigurationManager _cfg = default!;

    private readonly HttpClient _httpClient = new();

    private ISawmill _sawmill = default!;
    private readonly Dictionary<string, byte[]> _cache = new();
    private readonly Queue<string> _cacheKeysSeq = new();
    private readonly Dictionary<string, Task<byte[]?>> _inFlight = new();
    private int _maxCachedCount = 200;
    private string _apiUrl = string.Empty;
    private string _apiToken = string.Empty;
    private bool _isEnabled;

    public void Initialize()
    {
        _sawmill = Logger.GetSawmill("tts");
        _cfg.OnValueChanged(GoobCVars.TTSEnabled, v =>
        {
            _isEnabled = v;
            _sawmill.Info($"TTS enabled changed to {v}");
        }, true);
        _cfg.OnValueChanged(GoobCVars.TTSMaxCache, val =>
        {
            _maxCachedCount = val;
            ResetCache();
        }, true);
        _cfg.OnValueChanged(GoobCVars.TTSApiUrl, v =>
        {
            _apiUrl = v.Trim();
            _sawmill.Info($"TTS API URL changed to '{_apiUrl}'");
        }, true);
        _cfg.OnValueChanged(GoobCVars.TTSApiToken, v =>
        {
            _apiToken = v;
        }, true);
        _sawmill.Info("TTS manager initialized");
    }

    /// <summary>
    /// Generates audio with passed text by API
    /// </summary>
    /// <param name="speaker">Identifier of speaker</param>
    /// <param name="text">SSML formatted text</param>
    /// <param name="format">"ogg", or "wav" when the result is going to be post-processed</param>
    /// <returns>Audio bytes or null if failed</returns>
    public Task<byte[]?> ConvertTextToSpeech(string speaker, string text, string format = "ogg")
    {
        if (!_isEnabled)
        {
            _sawmill.Warning("TTS conversion requested while tts.enabled is false");
            return Task.FromResult<byte[]?>(null);
        }

        if (string.IsNullOrWhiteSpace(_apiUrl))
        {
            _sawmill.Error("Cannot generate TTS audio: tts.api_url is empty");
            return Task.FromResult<byte[]?>(null);
        }

        WantedCount.Inc();
        var cacheKey = GenerateCacheKey(speaker, format, text);
        if (_cache.TryGetValue(cacheKey, out var data))
        {
            ReusedCount.Inc();
            _sawmill.Verbose($"Use cached sound for '{text}' speech by '{speaker}' speaker");
            return Task.FromResult<byte[]?>(data);
        }

        // The same line can be requested for several listener groups at once.
        if (_inFlight.TryGetValue(cacheKey, out var pending))
            return pending;

        var task = Request(speaker, text, format, cacheKey);
        if (!task.IsCompleted)
        {
            _inFlight[cacheKey] = task;
            _ = Forget(cacheKey, task);
        }

        return task;
    }

    private async Task Forget(string key, Task task)
    {
        await task;
        _inFlight.Remove(key);
    }

    private async Task<byte[]?> Request(string speaker, string text, string format, string cacheKey)
    {
        _sawmill.Info($"Generate new audio for '{text}' speech by '{speaker}' speaker (format={format})");

        var body = new GenerateVoiceRequest
        {
            ApiToken = _apiToken,
            Text = text,
            Speaker = speaker,
            Format = format,
        };

        var reqTime = DateTime.UtcNow;
        try
        {
            var timeout = _cfg.GetCVar(GoobCVars.TTSApiTimeout);
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(timeout));
            using var response = await _httpClient.PostAsJsonAsync(_apiUrl, body, cts.Token);
            if (!response.IsSuccessStatusCode)
            {
                if (response.StatusCode == HttpStatusCode.TooManyRequests)
                {
                    _sawmill.Warning("TTS request was rate limited");
                    return null;
                }

                _sawmill.Error($"TTS request returned bad status code: {response.StatusCode}");
                return null;
            }

            var json = await response.Content.ReadFromJsonAsync<GenerateVoiceResponse>(cancellationToken: cts.Token);
            if (json.Results is not { Count: > 0 })
            {
                _sawmill.Error($"TTS API returned empty results for '{text}'");
                return null;
            }

            var firstResult = json.Results[0];
            if (string.IsNullOrEmpty(firstResult.Audio))
            {
                _sawmill.Error($"TTS API returned empty audio data for '{text}'");
                return null;
            }

            var soundData = Convert.FromBase64String(firstResult.Audio);

            if (_maxCachedCount > 0 && _cache.TryAdd(cacheKey, soundData))
            {
                _cacheKeysSeq.Enqueue(cacheKey);
                while (_cache.Count > _maxCachedCount && _cacheKeysSeq.TryDequeue(out var oldest))
                    _cache.Remove(oldest);
            }

            _sawmill.Debug($"Generated new audio for '{text}' speech by '{speaker}' speaker ({soundData.Length} bytes)");
            RequestTimings.WithLabels("Success").Observe((DateTime.UtcNow - reqTime).TotalSeconds);

            return soundData;
        }
        catch (TaskCanceledException)
        {
            RequestTimings.WithLabels("Timeout").Observe((DateTime.UtcNow - reqTime).TotalSeconds);
            _sawmill.Error($"Timeout of request generation new audio for '{text}' speech by '{speaker}' speaker");
            return null;
        }
        catch (Exception e)
        {
            RequestTimings.WithLabels("Error").Observe((DateTime.UtcNow - reqTime).TotalSeconds);
            _sawmill.Error($"Failed of request generation new sound for '{text}' speech by '{speaker}' speaker\n{e}");
            return null;
        }
    }

    public void ResetCache()
    {
        _cache.Clear();
        _cacheKeysSeq.Clear();
    }

    private static string GenerateCacheKey(string speaker, string format, string text)
    {
        var rawKey = $"{speaker}/{format}/{text.ToLowerInvariant()}";
        var bytes = System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(rawKey));
        return Convert.ToHexString(bytes);
    }

    private partial struct GenerateVoiceRequest
    {
        public GenerateVoiceRequest()
        {
        }

        [JsonPropertyName("api_token")]
        public string ApiToken { get; set; } = "";

        [JsonPropertyName("text")]
        public string Text { get; set; } = "";

        [JsonPropertyName("speaker")]
        public string Speaker { get; set; } = "";

        [JsonPropertyName("ssml")]
        public bool SSML { get; private set; } = true;

        [JsonPropertyName("word_ts")]
        public bool WordTS { get; private set; } = false;

        [JsonPropertyName("put_accent")]
        public bool PutAccent { get; private set; } = true;

        [JsonPropertyName("put_yo")]
        public bool PutYo { get; private set; } = false;

        [JsonPropertyName("sample_rate")]
        public int SampleRate { get; private set; } = 24000;

        [JsonPropertyName("format")]
        public string Format { get; set; } = "ogg";
    }

    private partial struct GenerateVoiceResponse
    {
        [JsonPropertyName("results")]
        public List<VoiceResult> Results { get; set; }

        [JsonPropertyName("original_sha1")]
        public string Hash { get; set; }
    }

    private partial struct VoiceResult
    {
        [JsonPropertyName("audio")]
        public string Audio { get; set; }
    }
}
