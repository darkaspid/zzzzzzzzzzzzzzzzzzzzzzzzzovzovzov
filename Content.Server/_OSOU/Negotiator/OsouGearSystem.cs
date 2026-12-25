#define OSOU_BLOODSTREAM
#define OSOU_PULLER
#define OSOU_HELD_SPEED
#define OSOU_CLOTHSPEED
#define OSOU_LISTEN
#define OSOU_RADIO_CHANNELS
#define OSOU_RADIO_RECEIVE
#define OSOU_RADIO_JAM
#define OSOU_PAPER_CONTENT
#define OSOU_SUITSENSOR
#define OSOU_CABLE
#define OSOU_FLASH
#define OSOU_FOOTSTEP_EVENT
#define OSOU_DOOR
#define OSOU_WELD
#define OSOU_SILENT_STEPS
#define OSOU_EXPLOSIVE
#define OSOU_KEYS
using System.Linq;
using Robust.Server.GameObjects;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Timing;
using Content.Shared._OSOU.Negotiator;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Body.Components;
using Content.Shared.Body.Systems;
using Content.Server.Body.Components;
using Content.Server.Body.Systems;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Inventory;
using Content.Shared.Inventory.Events;
using Content.Shared.Clothing;
using Content.Shared.Clothing.Components;
using Content.Shared.Clothing.EntitySystems;
using Content.Shared.Hands;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Server.Hands.Systems;
using Content.Shared.Popups;
using Content.Server.Popups;
using Content.Shared.Stealth;
using Content.Shared.Stealth.Components;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Verbs;
using Content.Shared.DoAfter;
using Content.Shared.Doors;
using Content.Shared.Doors.Components;
using Content.Shared.Doors.Systems;
using Content.Server.Doors.Systems;
using Content.Shared.Tools.Components;
using Content.Shared.Tools.Systems;
using Content.Server.Tools;
using Content.Shared.Movement.Systems;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Events;
using Content.Shared.Weapons.Ranged;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Electrocution;
using Content.Server.Electrocution;
using Content.Shared.Item;
using Content.Shared.Item.ItemToggle;
using Content.Shared.Item.ItemToggle.Components;
using Content.Shared.Tag;
using Content.Shared.Gravity;
using Content.Shared.Medical.SuitSensor;
using Content.Server.Medical.SuitSensors;
using Content.Shared.Radio;
using Content.Shared.Radio.Components;
using Content.Shared.Radio.EntitySystems;
using Content.Server.Radio;
using Content.Server.Radio.EntitySystems;
using Content.Shared.Speech;
using Content.Shared.Speech.Components;
using Content.Shared.Chat;
using Content.Server.Chat.Systems;
using Content.Server.Chat.Managers;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Throwing;
using Content.Shared.Stunnable;
using Content.Shared.Standing;
using Content.Shared.Examine;
using Content.Shared.Audio;
using Content.Shared.Paper;
using Content.Shared.Flash;
using Content.Shared.Flash.Components;
using Content.Shared.CombatMode;
using Content.Shared.Explosion.Components;
using Content.Shared.Power;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Shared.Wires;
using Content.Shared.Actions;
using Content.Shared.Administration;
using Content.Server.Administration;
using Content.Shared.Input;
using Content.Shared.Eye;

namespace Content.Server._OSOU.Negotiator;

public sealed partial class OsouGearSystem : OsouSystemBase
{
    [Dependency] IGameTiming _timing = default!;
    [Dependency] IChatManager _chat = default!;
    [Dependency] SharedPopupSystem _popup = default!;
    [Dependency] SharedAudioSystem _audio = default!;
    [Dependency] SharedTransformSystem _xform = default!;
    [Dependency] EntityLookupSystem _lookup = default!;
    [Dependency] SharedHandsSystem _hands = default!;
    [Dependency] OsouVisorSystem _visor = default!;

    private static readonly string[] EarProtection = { "EarProtection", "HearingProtection" };

    public override void Initialize()
    {
        base.Initialize();
        // гарнитура
        SubscribeLocalEvent<OsouHeadsetComponent, ClothingGotEquippedEvent>(OnHeadsetEquipped);
        SubscribeLocalEvent<OsouHeadsetComponent, ClothingGotUnequippedEvent>(OnHeadsetUnequipped);
        SubscribeLocalEvent<OsouHeadsetComponent, OsouReadLogActionEvent>(OnReadLogAction);
        SubscribeLocalEvent<OsouHeadsetComponent, OsouToggleRecordingActionEvent>(OnToggleRecordingAction);
        SubscribeLocalEvent<OsouHeadsetComponent, OsouToggleStressActionEvent>(OnToggleStressAction);
#if OSOU_RADIO_RECEIVE
        SubscribeLocalEvent<OsouHeadsetComponent, RadioReceiveEvent>(OnRadioReceive);
#endif
#if OSOU_LISTEN
        SubscribeLocalEvent<OsouMemberComponent, ListenEvent>(OnListen);
#endif
        // мегафон / флаг / маяк / блокнот
        SubscribeLocalEvent<OsouMegaphoneComponent, UseInHandEvent>(OnMegaphoneUse);
        SubscribeLocalEvent<OsouWhiteFlagComponent, UseInHandEvent>(OnFlagUse);
        SubscribeLocalEvent<OsouBeaconComponent, UseInHandEvent>(OnBeaconUse);
        SubscribeLocalEvent<OsouNotebookComponent, GetVerbsEvent<AlternativeVerb>>(OnNotebookVerbs);
        SubscribeLocalEvent<OsouMemberComponent, EntitySpokeEvent>(OnMemberSpoke);
        SubscribeLocalEvent<OsouJammedComponent, TransformSpeechEvent>(OnJammedSpeech);
#if OSOU_RADIO_JAM
        SubscribeLocalEvent<RadioSendAttemptEvent>(OnRadioSendAttempt);
#endif
    }

    // ═════════════ ГАРНИТУРА ═════════════
    private void OnHeadsetEquipped(EntityUid uid, OsouHeadsetComponent h, ref ClothingGotEquippedEvent args)
    {
        h.Wearer = args.Wearer;
        RefreshMember(args.Wearer);
        foreach (var n in EarProtection) if (TryAddByName(uid, n)) break;   // шумоподавление 70 дБ — штатный компонент защиты слуха, если он есть
#if OSOU_LISTEN
        if (!HasComp<ActiveListenerComponent>(args.Wearer)) { EnsureComp<ActiveListenerComponent>(args.Wearer); h.AddedListener = true; }
#endif
#if OSOU_RADIO_CHANNELS
        if (!string.IsNullOrEmpty(OsouConfig.ExternalRadioChannel))
        {
            if (TryComp<EncryptionKeyHolderComponent>(uid, out var holder)) holder.Channels.Add(OsouConfig.ExternalRadioChannel);
            if (TryComp<ActiveRadioComponent>(uid, out var active)) active.Channels.Add(OsouConfig.ExternalRadioChannel);
        }
#endif
    }

    private void OnHeadsetUnequipped(EntityUid uid, OsouHeadsetComponent h, ref ClothingGotUnequippedEvent args)
    {
#if OSOU_LISTEN
        if (h.AddedListener && args.Wearer != default) RemComp<ActiveListenerComponent>(args.Wearer);
#endif
        h.AddedListener = false; h.Wearer = null;
        RefreshMember(args.Wearer);
    }

    private void Record(EntityUid headset, OsouHeadsetComponent h, string line)
    {
        if (!h.Recording) return;
        h.Log.Add($"[{_timing.CurTime:mm\\:ss}] {line}");
        while (h.Log.Count > h.MaxLog) h.Log.RemoveAt(0);

        // трансляция командиру
        var q = EntityQueryEnumerator<OsouHeadsetComponent>();
        while (q.MoveNext(out var other, out var oh))
        {
            if (!oh.CommandSink || oh.Wearer is not { } cmdr || other == headset) continue;
            if (TryComp<ActorComponent>(cmdr, out var actor))
                _chat.DispatchServerMessage(actor.PlayerSession, $"[ЗАПИСЬ ПЕРЕГОВОРОВ] {line}");
        }
    }

#if OSOU_RADIO_RECEIVE
    private void OnRadioReceive(EntityUid uid, OsouHeadsetComponent h, ref RadioReceiveEvent args)
        => Record(uid, h, $"<{args.Channel.ID}> {Name(args.MessageSource)}: {args.OriginalChatMsg.Message}");
#endif

#if OSOU_LISTEN
#if OSOU_LISTEN_REF
    private void OnListen(EntityUid uid, OsouMemberComponent m, ref ListenEvent args) => HandleListen(uid, args.Source, args.Message);
#else
    private void OnListen(EntityUid uid, OsouMemberComponent m, ListenEvent args) => HandleListen(uid, args.Source, args.Message);
#endif
    private void HandleListen(EntityUid listener, EntityUid source, string message)
    {
        if (source == listener || !TryGetHeadset(listener, out var hu, out var h)) return;
        Record(hu, h, $"(вживую) {Name(source)}: {message}");
        if (!h.StressAnalyzer || !HasComp<MobStateComponent>(source)) return;
        var now = _timing.CurTime;
        if (h.StressCooldown.TryGetValue(source, out var t) && now < t) return;
        h.StressCooldown[source] = now + TimeSpan.FromSeconds(4);
        var stress = EstimateStress(message);
        var label = stress < 30 ? "спокоен" : stress < 60 ? "напряжён" : stress < 85 ? "на взводе" : "паника / агрессия";
        _popup.PopupEntity($"Анализатор голоса — {Name(source)}: стресс {stress}% ({label})", listener, listener);
    }
#endif

    /// <summary>Эвристика: КАПС, «!», повторы, обилие коротких фраз и мат-маркеры.</summary>
    public static int EstimateStress(string msg)
    {
        if (string.IsNullOrWhiteSpace(msg)) return 0;
        var letters = msg.Count(char.IsLetter);
        var caps = letters == 0 ? 0f : msg.Count(char.IsUpper) / (float) letters;
        var excl = Math.Min(1f, msg.Count(c => c == '!') / 3f);
        var ques = Math.Min(1f, msg.Count(c => c == '?') / 4f);
        var len = Math.Min(1f, msg.Length / 140f);
        var rude = new[] { "блять", "сука", "хуй", "fuck", "shit", "убью", "kill", "die", "сдохни" }.Count(w => msg.Contains(w, StringComparison.OrdinalIgnoreCase));
        var repeat = msg.Contains("...") ? 0.1f : 0f;
        var score = caps * 45f + excl * 30f + ques * 10f + len * 8f + Math.Min(rude, 3) * 12f + repeat * 20f;
        return (int) Math.Clamp(score, 3f, 100f);
    }

    private bool TryGetHeadset(EntityUid wearer, out EntityUid headset, out OsouHeadsetComponent comp)
    {
        headset = default; comp = default!;
        if (!Inv.TryGetSlotEntity(wearer, "ears", out var e) || !TryComp<OsouHeadsetComponent>(e, out var c)) return false;
        headset = e.Value; comp = c; return true;
    }

    private void OnReadLogAction(EntityUid uid, OsouHeadsetComponent h, OsouReadLogActionEvent args)
    {
        if (h.Wearer is not { } w) return;
        _popup.PopupEntity(h.Log.Count == 0 ? "Запись пуста." : string.Join("\n", h.Log.TakeLast(6)), w, w);
    }

    private void OnToggleRecordingAction(EntityUid uid, OsouHeadsetComponent h, OsouToggleRecordingActionEvent args)
        => h.Recording = !h.Recording;

    private void OnToggleStressAction(EntityUid uid, OsouHeadsetComponent h, OsouToggleStressActionEvent args)
        => h.StressAnalyzer = !h.StressAnalyzer;

    // ═════════════ МЕГАФОН ═════════════
    private void OnMegaphoneUse(EntityUid uid, OsouMegaphoneComponent m, UseInHandEvent args)
    {
        if (args.Handled) return;
        args.Handled = true;
        m.Active = !m.Active;
        _popup.PopupEntity(m.Active ? "Громкоговоритель включён: ваш голос проходит сквозь стены, чужие реплики и рации подавляются." : "Громкоговоритель выключен.", args.User, args.User);
    }

    private bool TryGetActiveMegaphone(EntityUid user, out OsouMegaphoneComponent mega)
    {
        foreach (var item in _hands.EnumerateHeld(user))
            if (TryComp<OsouMegaphoneComponent>(item, out var m) && m.Active) { mega = m; return true; }
        mega = default!; return false;
    }

    private void OnMemberSpoke(EntityUid uid, OsouMemberComponent c, EntitySpokeEvent args)
    {
        if (!TryGetActiveMegaphone(uid, out var mega)) return;
        var origin = _xform.GetMapCoordinates(uid);
        var text = $"[МЕГАФОН] {Name(uid)}: {args.Message}";
        foreach (var session in Filter.Broadcast().Recipients)
        {
            if (session.AttachedEntity is not { } e || e == uid) continue;
            var pos = _xform.GetMapCoordinates(e);
            if (pos.MapId != origin.MapId || (pos.Position - origin.Position).Length() > mega.Range) continue;
            _chat.DispatchServerMessage(session, text);
        }
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var now = _timing.CurTime;

        // глушилка: пока мегафон активен, соседи без экипировки ОСОУ «захлёбываются»
        var qm = EntityQueryEnumerator<OsouMegaphoneComponent, TransformComponent>();
        while (qm.MoveNext(out var uid, out var m, out var xf))
        {
            if (!m.Active || now < m.NextJam) continue;
            m.NextJam = now + TimeSpan.FromSeconds(1);
            foreach (var ent in _lookup.GetEntitiesInRange<MobStateComponent>(xf.Coordinates, m.JamRange))
            {
                if (IsMember(ent.Owner) || Transform(uid).ParentUid == ent.Owner) continue;
                EnsureComp<OsouJammedComponent>(ent.Owner).Until = now + TimeSpan.FromSeconds(2.5);
            }
        }
        var qj = EntityQueryEnumerator<OsouJammedComponent>();
        while (qj.MoveNext(out var e, out var j)) if (now >= j.Until) RemCompDeferred<OsouJammedComponent>(e);
    }

    private void OnJammedSpeech(EntityUid uid, OsouJammedComponent c, TransformSpeechEvent args)
        => args.Message = "— ...!";

#if OSOU_RADIO_JAM
    private void OnRadioSendAttempt(ref RadioSendAttemptEvent ev)
    {
        var src = ev.RadioSource;
        if (HasComp<OsouJammedComponent>(src) || HasComp<OsouJammedComponent>(Transform(src).ParentUid))
            ev.Cancelled = true;
    }
#endif

    // ═════════════ БЕЛЫЙ ФЛАГ ═════════════
    private void OnFlagUse(EntityUid uid, OsouWhiteFlagComponent f, UseInHandEvent args)
    {
        if (args.Handled) return;
        args.Handled = true;
        var now = _timing.CurTime;
        if (now < f.NextWave) return;
        f.NextWave = now + TimeSpan.FromSeconds(3);
        _popup.PopupEntity($"{Name(args.User)} поднимает белый флаг: «Готов к переговорам!»", args.User, PopupType.Large);
    }

    // ═════════════ АВАРИЙНЫЙ МАЯК ═════════════
    private void OnBeaconUse(EntityUid uid, OsouBeaconComponent b, UseInHandEvent args)
    {
        if (args.Handled) return;
        args.Handled = true;
        var now = _timing.CurTime;
        if (now < b.Next) { _popup.PopupEntity("Маяк перезаряжается.", args.User, args.User); return; }
        b.Next = now + b.Cooldown;

        var coords = Transform(args.User).Coordinates;
        _visor.SpawnMark(coords, OsouMarkType.Beacon, args.User, b.MarkLifetime);
        _audio.PlayPvs(new SoundPathSpecifier("/Audio/Effects/beep1.ogg"), uid);

        var pos = _xform.GetMapCoordinates(args.User);
        var text = $"[АВАРИЙНЫЙ МАЯК] {Name(args.User)} запрашивает эвакуацию! Координаты: {pos.Position.X:F0}, {pos.Position.Y:F0}.";
        var q = EntityQueryEnumerator<OsouMemberComponent, ActorComponent>();
        while (q.MoveNext(out _, out _, out var actor)) _chat.DispatchServerMessage(actor.PlayerSession, text);
    }

    // ═════════════ БЛОКНОТ ═════════════
    private void OnNotebookVerbs(EntityUid uid, OsouNotebookComponent n, GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract) return;
        var user = args.User;
        args.Verbs.Add(new AlternativeVerb
        {
            Text = "Записать ход переговоров",
            Priority = 1,
            Act = () =>
            {
                if (!TryGetHeadset(user, out _, out var h) || h.Log.Count == 0)
                { _popup.PopupEntity("Нет записей гарнитуры.", user, user); return; }
#if OSOU_PAPER_CONTENT
                if (TryComp<PaperComponent>(uid, out var paper))
                {
                    paper.Content = "Протокол переговоров ОСОУ\n\n" + string.Join("\n", h.Log);
                    Dirty(uid, paper);
                    _popup.PopupEntity("Протокол записан в блокнот.", user, user);
                    return;
                }
#endif
                _popup.PopupEntity("Этот предмет не умеет хранить текст.", user, user);
            }
        });
    }
}
