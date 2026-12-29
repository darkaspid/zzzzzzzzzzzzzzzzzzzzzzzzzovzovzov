using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;
using Content.Goobstation.Common.CCVar;
using Content.Shared.Chat;

namespace Content.Goobstation.Server._Zinaida;

public sealed partial class ZinaidaSystem
{
    private const int MaxLine = 220;
    private const int MaxHeard = 180;
    private const int MaxHistoryMessages = 8; // 4 пары «реплика игрока -> ответ Зинаиды»

    private static readonly Regex ThinkBlockRegex = new(
        @"<think>[\s\S]*?</think>",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex ActionRemarkRegex = new(
        @"\*[^*]{1,80}\*",
        RegexOptions.Compiled);

    private static readonly Regex SpeakerPrefixRegex = new(
        @"^(?:\[[^\]]{1,30}\]\s*)?(?:прапорщиц[аы]\s+)?(?:зинаид[аы]\s+громов[аы]|зинаида|зина|громова|прапорщица|ответ|реплика)\s*[:\-—]\s*",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex MultiSpaceRegex = new(@"\s+", RegexOptions.Compiled);

    private void Speak(Entity<ZinaidaComponent> ent, string goal, string fallbackKey, bool recordHistory = false)
    {
        var fallback = Loc.GetString(fallbackKey);
        if (!_cfg.GetCVar(GoobCVars.ZinaidaOllamaEnabled) || ZinaidaOllama.IsCircuitOpen())
        {
            SayAndRemember(ent, fallback, goal, recordHistory);
            return;
        }

        if (ent.Comp.Pending != null)
            return;

        var who = ent.Comp.Target is { } t && Exists(t) ? Name(t) : "член экипажа";
        var heard = ent.Comp.LastHeard;
        var mood = ent.Comp.State switch
        {
            ZinaidaState.Scenario => "ты в ярости, читаешь нотацию пилоту у штурвала",
            ZinaidaState.Pester => "скучаешь и ищешь повод придраться к подчинённому",
            ZinaidaState.Listen => "ждёшь внятного ответа и комментируешь его",
            _ => "ворчишь на посту",
        };

        var userPrompt =
            $"Состояние: {mood}. Собеседник: {who}.\n" +
            (heard.Length > 0 ? $"Он только что сказал: «{heard}»\n" : "") +
            $"Задача: {goal}\n" +
            "Ответь одной-двумя короткими фразами прямой речи.";

        var historySnapshot = new List<ZinaidaChatMessage>(ent.Comp.History);
        ent.Comp.LastHeard = string.Empty;

        CancelPending(ent.Comp);
        var cts = new CancellationTokenSource();
        ent.Comp.PendingCts = cts;
        ent.Comp.PendingId += 1;
        ent.Comp.PendingFallback = fallback;
        ent.Comp.RecordPendingInHistory = recordHistory;

        if (recordHistory)
        {
            PushHistory(ent.Comp, "user", heard.Length > 0 ? $"{who}: «{heard}». ({goal})" : goal);
        }

        ent.Comp.Pending = ZinaidaOllama.Chat(
            _cfg.GetCVar(GoobCVars.ZinaidaOllamaUrl),
            _cfg.GetCVar(GoobCVars.ZinaidaOllamaModel),
            Loc.GetString("zinaida-system-prompt"),
            historySnapshot,
            userPrompt,
            _cfg.GetCVar(GoobCVars.ZinaidaOllamaTimeout),
            _cfg.GetCVar(GoobCVars.ZinaidaOllamaKeepAlive),
            _cfg.GetCVar(GoobCVars.ZinaidaOllamaCircuitCooldown),
            cts.Token,
            Log);
    }

    private void FlushPending(Entity<ZinaidaComponent> ent)
    {
        if (ent.Comp.Pending is not { IsCompleted: true } task)
            return;

        ent.Comp.Pending = null;
        ent.Comp.PendingCts?.Dispose();
        ent.Comp.PendingCts = null;

#pragma warning disable RA0004
        var raw = task.IsCompletedSuccessfully ? task.Result : null;
#pragma warning restore RA0004
        var text = Sanitize(raw);
        var finalLine = text.Length > 0 ? text : ent.Comp.PendingFallback;

        if (ent.Comp.RecordPendingInHistory && finalLine.Length > 0)
            PushHistory(ent.Comp, "assistant", finalLine);

        ent.Comp.RecordPendingInHistory = false;
        if (finalLine.Length > 0)
            Say(ent, finalLine);
    }

    private void SayAndRemember(Entity<ZinaidaComponent> ent, string text, string goal, bool recordHistory)
    {
        if (recordHistory)
        {
            var heard = ent.Comp.LastHeard;
            if (heard.Length > 0)
                PushHistory(ent.Comp, "user", heard);
            else
                PushHistory(ent.Comp, "user", goal);
            PushHistory(ent.Comp, "assistant", text);
        }

        ent.Comp.LastHeard = string.Empty;
        Say(ent, text);
    }

    private void CancelPending(ZinaidaComponent comp)
    {
        if (comp.PendingCts != null)
        {
            try
            {
                comp.PendingCts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Уже освобождён.
            }
            comp.PendingCts.Dispose();
            comp.PendingCts = null;
        }

        comp.Pending = null;
        comp.RecordPendingInHistory = false;
    }

    private void ResetConversation(ZinaidaComponent comp)
    {
        comp.History.Clear();
        comp.LastHeard = string.Empty;
    }

    private static void PushHistory(ZinaidaComponent comp, string role, string content)
    {
        if (string.IsNullOrWhiteSpace(content))
            return;

        comp.History.Add(new ZinaidaChatMessage(role, content));
        while (comp.History.Count > MaxHistoryMessages)
        {
            comp.History.RemoveAt(0);
        }
    }

    private void Say(EntityUid uid, string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return;

        _chat.TrySendInGameICMessage(
            uid,
            text,
            InGameICChatType.Speak,
            ChatTransmitRange.Normal,
            checkRadioPrefix: false);
    }

    private static string TrimHeard(string raw)
    {
        var cleaned = MultiSpaceRegex.Replace(raw.Trim(), " ");
        return cleaned.Length <= MaxHeard ? cleaned : cleaned[..MaxHeard];
    }

    /// <summary>
    /// Чистит ответ модели: убирает блоки рассуждений, ремарки в звёздочках, префиксы имени,
    /// лишние кавычки и обрезает строго по границе предложения или слова.
    /// </summary>
    private static string Sanitize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return string.Empty;

        var text = ThinkBlockRegex.Replace(raw, " ");
        text = ActionRemarkRegex.Replace(text, " ");
        text = MultiSpaceRegex.Replace(text.Trim(), " ");
        text = SpeakerPrefixRegex.Replace(text, string.Empty);
        text = text.Trim(' ', '"', '\'', '«', '»', '„', '“', '”');

        if (text.Length == 0)
            return string.Empty;

        if (text.Length <= MaxLine)
            return text;

        var slice = text[..MaxLine];
        var lastSentence = slice.LastIndexOfAny(new[] { '.', '!', '?' });
        if (lastSentence >= MaxLine / 2)
            return slice[..(lastSentence + 1)].TrimEnd();

        var lastSpace = slice.LastIndexOf(' ');
        if (lastSpace > 20)
            return slice[..lastSpace].TrimEnd(',', ';', ':', '—', '-') + "…";

        return slice + "…";
    }
}
