using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Robust.Shared.Map;

namespace Content.Goobstation.Server._Zinaida;

public enum ZinaidaState : byte
{
    Idle,       // сидит и занимается своим
    Pester,     // идёт докапываться
    Listen,     // стоит рядом и слушает ответ собеседника
    Returning,  // возвращается на место
    Hunt,       // идёт к пилоту
    Scenario,   // концерт у штурвала
    Deathmatch, // драка через HTN
}

public sealed record ZinaidaChatMessage(string Role, string Content);

[RegisterComponent, Access(typeof(ZinaidaSystem))]
public sealed partial class ZinaidaComponent : Component
{
    [DataField] public float PesterMin = 40f;
    [DataField] public float PesterMax = 90f;
    [DataField] public float PesterRange = 14f;
    [DataField] public float ListenDuration = 16f;
    [DataField] public float BeatDelay = 8f;
    /// <summary>Сколько секунд идти пешком до пилота, прежде чем перепрыгнуть на его грид.</summary>
    [DataField] public float HuntTimeout = 35f;
    /// <summary>Сколько секунд пилот должен отсутствовать за штурвалом, прежде чем охота отменится.</summary>
    [DataField] public float PilotAbandonGrace = 6f;
    /// <summary>Пауза перед повторной охотой на того же самого пилота (защита от спавнкемпа).</summary>
    [DataField] public float PilotCooldown = 90f;
    /// <summary>Пауза перед повторным докопом до одного и того же игрока.</summary>
    [DataField] public float PesterCooldown = 60f;
    /// <summary>Сколько секунд ждать возвращения домой, прежде чем зафиксировать новое место.</summary>
    [DataField] public float ReturnTimeout = 45f;
    [DataField] public float ReplyCooldown = 5f;
    [DataField] public float EmoteMin = 25f;
    [DataField] public float EmoteMax = 55f;
    [DataField] public string Weapon = "Crowbar";

    [ViewVariables] public ZinaidaState State = ZinaidaState.Idle;
    [ViewVariables] public EntityUid? Target;
    [ViewVariables] public int Beat;
    [ViewVariables] public bool WasPossessed;
    [ViewVariables] public EntityCoordinates Home;

    public TimeSpan NextAction;
    public TimeSpan NextEmote;
    public TimeSpan NextReply;
    public TimeSpan NextUpdate;
    public TimeSpan Deadline;
    public TimeSpan ChaseDeadline;
    public TimeSpan? PilotLeftConsoleAt;

    /// <summary>Последнее, что ей сказала текущая цель.</summary>
    public string LastHeard = string.Empty;

    /// <summary>Короткая память диалога с текущей целью (для /api/chat).</summary>
    public List<ZinaidaChatMessage> History = new();

    /// <summary>Недавно облаянные цели и пилоты, чтобы не застревать на одном игроке.</summary>
    public Dictionary<EntityUid, TimeSpan> PilotCooldowns = new();
    public Dictionary<EntityUid, TimeSpan> PesterCooldowns = new();

    // Активный запрос к Ollama с отменой и номером поколения, чтобы отбросить устаревший ответ.
    public Task<string?>? Pending;
    public CancellationTokenSource? PendingCts;
    public int PendingId;
    public string PendingFallback = string.Empty;
    public bool RecordPendingInHistory;
}
