using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace Content.Goobstation.Server._Zinaida;

/// <summary>
/// Лёгкий клиент Ollama (/api/chat) с поддержкой контекста диалога и circuit breaker.
/// Не обращается к игровому состоянию, безопасен в фоне.
/// </summary>
public static class ZinaidaOllama
{
    private static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };
    private static readonly object CircuitLock = new();
    private static int _consecutiveFailures;
    private static DateTimeOffset _circuitOpenUntil = DateTimeOffset.MinValue;

    private const int FailureThreshold = 2;

    private sealed record ChatMsg(
        [property: JsonPropertyName("role")] string Role,
        [property: JsonPropertyName("content")] string Content);

    private sealed record Options(
        [property: JsonPropertyName("temperature")] float Temperature,
        [property: JsonPropertyName("top_p")] float TopP,
        [property: JsonPropertyName("repeat_penalty")] float RepeatPenalty,
        [property: JsonPropertyName("num_predict")] int NumPredict,
        [property: JsonPropertyName("stop")] string[] Stop);

    private sealed record ChatRequest(
        [property: JsonPropertyName("model")] string Model,
        [property: JsonPropertyName("messages")] List<ChatMsg> Messages,
        [property: JsonPropertyName("stream")] bool Stream,
        [property: JsonPropertyName("keep_alive")] string KeepAlive,
        [property: JsonPropertyName("options")] Options Options);

    private sealed record ChatResponse(
        [property: JsonPropertyName("message")] ChatMsg? Message);

    private static readonly string[] StopSequences =
    {
        "\n\n",
        "Игрок:",
        "Собеседник:",
        "Пользователь:",
        "Пилот:",
    };

    public static bool IsCircuitOpen()
    {
        lock (CircuitLock)
        {
            return DateTimeOffset.UtcNow < _circuitOpenUntil;
        }
    }

    private static void RecordSuccess()
    {
        lock (CircuitLock)
        {
            _consecutiveFailures = 0;
            _circuitOpenUntil = DateTimeOffset.MinValue;
        }
    }

    private static void RecordFailure(float cooldownSeconds, ISawmill log, string reason)
    {
        bool opened;
        lock (CircuitLock)
        {
            _consecutiveFailures += 1;
            if (_consecutiveFailures >= FailureThreshold)
            {
                _circuitOpenUntil = DateTimeOffset.UtcNow.AddSeconds(Math.Max(5f, cooldownSeconds));
                _consecutiveFailures = 0;
                opened = true;
            }
            else
            {
                opened = false;
            }
        }

        if (opened)
            log.Warning($"Ollama отключена на {cooldownSeconds:0}с после сбоев: {reason}");
        else
            log.Warning($"Ollama не ответила: {reason}");
    }

    /// <returns>Текст модели или null при ошибке, отмене или открытом circuit breaker.</returns>
    public static async Task<string?> Chat(
        string url,
        string model,
        string systemPrompt,
        IReadOnlyList<ZinaidaChatMessage> history,
        string userPrompt,
        float timeoutSeconds,
        string keepAlive,
        float circuitCooldownSeconds,
        CancellationToken externalToken,
        ISawmill log)
    {
        if (IsCircuitOpen() || externalToken.IsCancellationRequested)
            return null;

        try
        {
            using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(Math.Max(1f, timeoutSeconds)));
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(externalToken, timeoutCts.Token);

            var messages = new List<ChatMsg>(history.Count + 2)
            {
                new("system", systemPrompt),
            };

            foreach (var entry in history)
            {
                messages.Add(new ChatMsg(entry.Role, entry.Content));
            }

            messages.Add(new ChatMsg("user", userPrompt));

            var request = new ChatRequest(
                model,
                messages,
                false,
                string.IsNullOrWhiteSpace(keepAlive) ? "10m" : keepAlive,
                new Options(0.85f, 0.9f, 1.15f, 80, StopSequences));

            var endpoint = $"{url.TrimEnd('/')}/api/chat";
            using var reply = await Http.PostAsJsonAsync(endpoint, request, linkedCts.Token)
                .ConfigureAwait(false);
            reply.EnsureSuccessStatusCode();

            var body = await reply.Content.ReadFromJsonAsync<ChatResponse>(linkedCts.Token)
                .ConfigureAwait(false);

            var text = body?.Message?.Content;
            if (string.IsNullOrWhiteSpace(text))
                return null;

            RecordSuccess();
            return text;
        }
        catch (OperationCanceledException) when (externalToken.IsCancellationRequested)
        {
            // Обычная отмена при смене состояния/смерти — не считаем сбоем Ollama.
            return null;
        }
        catch (Exception e)
        {
            RecordFailure(circuitCooldownSeconds, log, e.Message);
            return null;
        }
    }
}
