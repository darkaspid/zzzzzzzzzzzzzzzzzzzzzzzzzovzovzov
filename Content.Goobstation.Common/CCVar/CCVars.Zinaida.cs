using Robust.Shared.Configuration;

namespace Content.Goobstation.Common.CCVar;

public sealed partial class GoobCVars
{
    /// <summary>Спрашивать реплики у Ollama. Если выключено или Ollama недоступна, идут заготовки.</summary>
    public static readonly CVarDef<bool> ZinaidaOllamaEnabled =
        CVarDef.Create("zinaida.ollama_enabled", true, CVar.SERVERONLY);

    public static readonly CVarDef<string> ZinaidaOllamaUrl =
        CVarDef.Create("zinaida.ollama_url", "http://127.0.0.1:11434", CVar.SERVERONLY);

    public static readonly CVarDef<string> ZinaidaOllamaModel =
        CVarDef.Create("zinaida.ollama_model", "qwen2.5:7b", CVar.SERVERONLY);

    public static readonly CVarDef<float> ZinaidaOllamaTimeout =
        CVarDef.Create("zinaida.ollama_timeout", 8f, CVar.SERVERONLY);

    /// <summary>Сколько держать модель в памяти Ollama между запросами (например, "10m" или "0").</summary>
    public static readonly CVarDef<string> ZinaidaOllamaKeepAlive =
        CVarDef.Create("zinaida.ollama_keep_alive", "10m", CVar.SERVERONLY);

    /// <summary>Пауза (сек) после серии сбоев Ollama, чтобы не ждать таймаут на каждой реплике.</summary>
    public static readonly CVarDef<float> ZinaidaOllamaCircuitCooldown =
        CVarDef.Create("zinaida.ollama_circuit_cooldown", 60f, CVar.SERVERONLY);

    /// <summary>Реагировать ли на игроков за консолью шаттла.</summary>
    public static readonly CVarDef<bool> ZinaidaHuntEnabled =
        CVarDef.Create("zinaida.hunt_enabled", true, CVar.SERVERONLY);
}
