using System;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Content.Client._Local.RobustBot;

/// <summary>Стратегическая директива от LLM. FSM трактует её как "настроение", а не как приказ на каждый кадр.</summary>
public readonly record struct BotDirective(string Action, string Target);

public static class OllamaBridge
{
    private const string OllamaUrl = "http://localhost:11434/api/generate";
    public static string ModelName = "qwen2.5";

    public static async Task<string?> AskAIAsync(string prompt, CancellationToken ct)
    {
        // Формируем payload вручную (без JSON сериализации из-за sandbox ограничений)
        var payload = $"{{\"model\":\"{ModelName}\",\"prompt\":\"{EscapeJson(prompt)}\",\"stream\":false,\"format\":\"json\",\"options\":{{\"temperature\":0.2,\"num_predict\":60}}}}";

        try
        {
            // HttpClient недоступен в sandbox, используем альтернативный подход
            // Для работы с HTTP в sandbox Robust нужно использовать Robust.Shared.Network
            // Но в клиентском коде это сложно. Временно вернём null.
            // TODO: Реализовать через IClientNetManager или убрать HTTP зависимость
            return null;
        }
        catch (Exception)
        {
            // Таймаут / Ollama не запущена / отмена: игре это не должно мешать.
            return null;
        }
    }

    private static string EscapeJson(string s)
    {
        return s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\r", "\\r");
    }

    /// <summary>Разбор ответа вида {"action":"chase","target":"nearest"}. Всё неизвестное отбрасывается.</summary>
    public static bool TryParseDirective(string? raw, out BotDirective directive)
    {
        directive = default;
        if (string.IsNullOrWhiteSpace(raw))
            return false;

        try
        {
            // Ручной парсинг JSON (JsonDocument заблокирован в sandbox)
            var action = ExtractJsonProperty(raw, "action");
            var target = ExtractJsonProperty(raw, "target") ?? "nearest";

            if (action is not ("chase" or "kite" or "hold" or "flee"))
                return false;
            if (target is not ("nearest" or "weakest" or "strongest"))
                target = "nearest";

            directive = new BotDirective(action, target);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string? ExtractJsonProperty(string json, string propertyName)
    {
        var pattern = $"\"{propertyName}\":\"";
        var startIndex = json.IndexOf(pattern);
        if (startIndex == -1)
            return null;

        startIndex += pattern.Length;
        var endIndex = json.IndexOf("\"", startIndex);
        if (endIndex == -1)
            return null;

        return json.Substring(startIndex, endIndex - startIndex);
    }
}
