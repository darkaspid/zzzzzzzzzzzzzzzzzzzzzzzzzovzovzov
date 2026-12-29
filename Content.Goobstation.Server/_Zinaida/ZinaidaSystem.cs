using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Content.Goobstation.Common.CCVar;
using Content.Server.Chat.Systems;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Pathfinding;
using Content.Server.NPC.Systems;
using Content.Shared.Buckle;
using Content.Shared.Buckle.Components;
using Content.Shared.Chat;
using Content.Shared.Damage.Systems;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC;
using Content.Shared.NPC.Components;
using Content.Shared.NPC.Systems;
using Content.Shared.Shuttles.Components;
using Robust.Shared.Configuration;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Goobstation.Server._Zinaida;

/// <summary>
/// Прапорщица Зинаида Громова: сидит, делает эмоции, докапывается до прохожих с памятью диалога,
/// и устраивает 8-шаговый разнос пилоту за консолью шаттла.
/// HTN подключается только на время драки и корректно снимается при победе, смерти или вселении админа.
/// </summary>
public sealed partial class ZinaidaSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private ChatSystem _chat = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private HTNSystem _htn = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private NPCSteeringSystem _steering = default!;
    [Dependency] private NpcFactionSystem _faction = default!;
    [Dependency] private SharedBuckleSystem _buckle = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private const float TalkRange = 2.6f;
    private const float HearRange = 7f;
    private const float ListenBreakRange = 8.5f;
    private const float UpdateInterval = 0.25f;

    // Не срабатывает на «магазин», «бензин», «резина», но ловит обращения к Зинаиде и прапорщице.
    private static readonly Regex AddressRegex = new(
        @"(?<![\p{L}\p{N}])(зин(?:а|очк\p{L}*|ул\p{L}*|аид\p{L}*|к\p{L}*|ой|у|ы|е)?|громов(?:а|ой|у|ы|е)?|прапор(?:щиц\p{L}*)?)(?![\p{L}\p{N}])",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly (string Goal, string KeyPrefix, int Variants)[] Beats =
    {
        ("Громко представься: ты прапорщик морской пехоты.", "zinaida-beat-intro", 3),
        ("Заяви, что сама сядешь за штурвал, а пилот вылетит. Похвастайся танком на родине.", "zinaida-beat-wheel", 3),
        ("Внезапно очень вежливо попроси один кредит на дорогу.", "zinaida-beat-credit", 3),
        ("Снова командным голосом прикажи немедленно взлетать.", "zinaida-beat-start", 3),
        ("Начни муштровать пилота, как новобранца.", "zinaida-beat-drill", 3),
        ("Нелепо пригрози пилоту, что будет плохо, если не послушается.", "zinaida-beat-threat", 3),
        ("Потребуй позывной пилота, чтобы накатать жалобу.", "zinaida-beat-number", 3),
        ("Объяви пилота уволенным и предупреди, что сейчас начнётся рукопашная.", "zinaida-beat-fired", 3),
    };

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ZinaidaComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<ZinaidaComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<ZinaidaComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<ZinaidaComponent, DamageChangedEvent>(OnDamaged);
        SubscribeLocalEvent<EntitySpokeEvent>(OnSpoke);
    }

    private void OnMapInit(Entity<ZinaidaComponent> ent, ref MapInitEvent args)
    {
        InitDefaults(ent);
    }

    private void OnStartup(Entity<ZinaidaComponent> ent, ref ComponentStartup args)
    {
        // Если админ выдал компонент на лету (без MapInit), всё равно корректно инициализируем.
        if (!ent.Comp.Home.IsValid(EntityManager))
            InitDefaults(ent);
    }

    private void OnShutdown(Entity<ZinaidaComponent> ent, ref ComponentShutdown args)
    {
        CancelPending(ent.Comp);
        ent.Comp.History.Clear();
        ent.Comp.PilotCooldowns.Clear();
        ent.Comp.PesterCooldowns.Clear();
    }

    private void InitDefaults(Entity<ZinaidaComponent> ent)
    {
        var now = _timing.CurTime;
        ent.Comp.Home = Transform(ent).Coordinates;
        ent.Comp.NextAction = now + RandomPause(ent.Comp);
        ent.Comp.NextEmote = now + RandomEmotePause(ent.Comp);
        EnsureComp<ActiveNPCComponent>(ent);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var now = _timing.CurTime;

        var query = EntityQueryEnumerator<ZinaidaComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (now < comp.NextUpdate)
                continue;

            comp.NextUpdate = now + TimeSpan.FromSeconds(UpdateInterval);
            var ent = (uid, comp);

            var possessed = HasComp<ActorComponent>(uid);
            var alive = _mobState.IsAlive(uid);

            // Админ вселился: полностью отключаем ИИ (включая HTN и агро), чтобы не мешать управлению.
            if (possessed)
            {
                if (!comp.WasPossessed)
                {
                    SuspendAi(ent);
                    comp.WasPossessed = true;
                }
                continue;
            }

            if (comp.WasPossessed)
            {
                comp.WasPossessed = false;
                comp.Home = Transform(uid).Coordinates;
                comp.State = ZinaidaState.Idle;
                comp.Target = null;
                comp.NextAction = now + RandomPause(comp);
                comp.NextEmote = now + RandomEmotePause(comp);
                EnsureComp<ActiveNPCComponent>(uid);
            }

            if (!alive)
            {
                SuspendAi(ent);
                continue;
            }

            FlushPending(ent);

            if (comp.State is ZinaidaState.Idle or ZinaidaState.Pester or ZinaidaState.Listen or ZinaidaState.Returning
                && _cfg.GetCVar(GoobCVars.ZinaidaHuntEnabled)
                && TryFindPilot(uid, comp, now, out var pilot))
            {
                StartHunt(ent, pilot, now);
                continue;
            }

            switch (comp.State)
            {
                case ZinaidaState.Idle:
                    UpdateIdle(ent, now);
                    break;
                case ZinaidaState.Pester:
                    UpdatePester(ent, now);
                    break;
                case ZinaidaState.Listen:
                    UpdateListen(ent, now);
                    break;
                case ZinaidaState.Returning:
                    UpdateReturning(ent, now);
                    break;
                case ZinaidaState.Hunt:
                    UpdateHunt(ent, now);
                    break;
                case ZinaidaState.Scenario:
                    UpdateScenario(ent, now);
                    break;
                case ZinaidaState.Deathmatch:
                    UpdateDeathmatch(ent, now);
                    break;
            }
        }
    }

    private void SuspendAi(Entity<ZinaidaComponent> ent)
    {
        CancelPending(ent.Comp);
        _steering.Unregister(ent);
        ClearHostilesAndHtn(ent);
        ent.Comp.Target = null;
        ent.Comp.Beat = 0;
        ent.Comp.LastHeard = string.Empty;
        ent.Comp.PilotLeftConsoleAt = null;
        ent.Comp.History.Clear();
        ent.Comp.State = ZinaidaState.Idle;
    }

    private void UpdateIdle(Entity<ZinaidaComponent> ent, TimeSpan now)
    {
        if (now >= ent.Comp.NextEmote)
        {
            ent.Comp.NextEmote = now + RandomEmotePause(ent.Comp);
            TrySit(ent);
            EmoteRandom(ent, "zinaida-emote", 8);
        }

        if (now < ent.Comp.NextAction)
            return;

        ent.Comp.NextAction = now + RandomPause(ent.Comp);

        if (TryFindVictim(ent, now, out var victim))
        {
            ResetConversation(ent.Comp);
            ent.Comp.Target = victim;
            ent.Comp.Deadline = now + TimeSpan.FromSeconds(25);
            ent.Comp.State = ZinaidaState.Pester;
        }
    }

    private void UpdatePester(Entity<ZinaidaComponent> ent, TimeSpan now)
    {
        if (!IsValidTarget(ent, ent.Comp.Target, requireAlive: true) || now > ent.Comp.Deadline)
        {
            GoHome(ent, now);
            return;
        }

        var target = ent.Comp.Target!.Value;
        if (!Approach(ent, target))
            return;

        ent.Comp.PesterCooldowns[target] = now + TimeSpan.FromSeconds(ent.Comp.PesterCooldown);
        Speak(
            ent,
            "Докопайся до этого человека по пустяку: форма, выправка, причёска или работа.",
            PickLocKey("zinaida-pester", 10),
            recordHistory: true);

        ent.Comp.State = ZinaidaState.Listen;
        ent.Comp.Deadline = now + TimeSpan.FromSeconds(ent.Comp.ListenDuration);
        ent.Comp.NextAction = now;
    }

    private void UpdateListen(Entity<ZinaidaComponent> ent, TimeSpan now)
    {
        if (!IsValidTarget(ent, ent.Comp.Target, requireAlive: true))
        {
            GoHome(ent, now);
            return;
        }

        var target = ent.Comp.Target!.Value;
        if (!InSameMapDistance(ent, target, ListenBreakRange))
        {
            GoHome(ent, now);
            return;
        }

        // Не уходим, пока ждём ответ от Ollama на собственную фразу.
        if (ent.Comp.Pending == null && now > ent.Comp.Deadline)
        {
            GoHome(ent, now);
        }
    }

    private void UpdateReturning(Entity<ZinaidaComponent> ent, TimeSpan now)
    {
        if (now < ent.Comp.NextAction)
            return;

        var coords = Transform(ent).Coordinates;
        var home = ent.Comp.Home;
        var arrived = home.IsValid(EntityManager)
                      && Exists(home.EntityId)
                      && Transform(ent).MapID == Transform(home.EntityId).MapID
                      && coords.TryDistance(EntityManager, home, out var distance)
                      && distance < 1.5f;

        if (arrived || !home.IsValid(EntityManager) || now > ent.Comp.Deadline)
        {
            if (!arrived)
                ent.Comp.Home = coords;

            _steering.Unregister(ent);
            TrySit(ent);
            ResetConversation(ent.Comp);
            ent.Comp.Target = null;
            ent.Comp.State = ZinaidaState.Idle;
            ent.Comp.NextAction = now + RandomPause(ent.Comp);
            ent.Comp.NextEmote = now + RandomEmotePause(ent.Comp);
            return;
        }

        MoveTo(ent, home);
    }

    private void GoHome(Entity<ZinaidaComponent> ent, TimeSpan now)
    {
        CancelPending(ent.Comp);
        _steering.Unregister(ent);
        ResetConversation(ent.Comp);
        ent.Comp.Target = null;
        ent.Comp.Beat = 0;
        ent.Comp.PilotLeftConsoleAt = null;
        ent.Comp.State = ZinaidaState.Returning;
        ent.Comp.NextAction = now;
        ent.Comp.Deadline = now + TimeSpan.FromSeconds(ent.Comp.ReturnTimeout);
    }

    private void StartHunt(Entity<ZinaidaComponent> ent, EntityUid pilot, TimeSpan now)
    {
        CancelPending(ent.Comp);
        ResetConversation(ent.Comp);
        ent.Comp.State = ZinaidaState.Hunt;
        ent.Comp.Target = pilot;
        ent.Comp.Beat = 0;
        ent.Comp.PilotLeftConsoleAt = null;
        ent.Comp.Deadline = now + TimeSpan.FromSeconds(ent.Comp.HuntTimeout);
        ent.Comp.ChaseDeadline = now + TimeSpan.FromSeconds(ent.Comp.HuntTimeout);
        Say(ent, Loc.GetString(PickLocKey("zinaida-hunt", 4)));
    }

    private void UpdateHunt(Entity<ZinaidaComponent> ent, TimeSpan now)
    {
        if (!IsValidTarget(ent, ent.Comp.Target, requireAlive: true))
        {
            GoHome(ent, now);
            return;
        }

        var target = ent.Comp.Target!.Value;

        // Если пилот бросил штурвал и не вернулся за время grace period — отменяем охоту.
        if (CheckPilotAbandoned(ent, target, now))
            return;

        // Защита от прыжка на другую карту (например, во время FTL).
        var entXform = Transform(ent);
        var targetXform = Transform(target);
        if (entXform.MapID != targetXform.MapID)
        {
            ent.Comp.PilotCooldowns[target] = now + TimeSpan.FromSeconds(ent.Comp.PilotCooldown * 0.5f);
            GoHome(ent, now);
            return;
        }

        // Пешком между гридами не пройти, поэтому на шаттл она «запрыгивает» после проверки карты.
        if (entXform.GridUid != targetXform.GridUid || now > ent.Comp.Deadline)
        {
            TeleportToTarget(ent, target);
            ent.Comp.State = ZinaidaState.Scenario;
            ent.Comp.NextAction = now;
            ent.Comp.ChaseDeadline = now + TimeSpan.FromSeconds(ent.Comp.HuntTimeout);
            return;
        }

        if (!Approach(ent, target))
            return;

        ent.Comp.State = ZinaidaState.Scenario;
        ent.Comp.NextAction = now;
        ent.Comp.ChaseDeadline = now + TimeSpan.FromSeconds(ent.Comp.HuntTimeout);
    }

    private void UpdateScenario(Entity<ZinaidaComponent> ent, TimeSpan now)
    {
        if (!IsValidTarget(ent, ent.Comp.Target, requireAlive: true))
        {
            GoHome(ent, now);
            return;
        }

        var target = ent.Comp.Target!.Value;

        if (Transform(ent).MapID != Transform(target).MapID)
        {
            GoHome(ent, now);
            return;
        }

        // Пилот убежал: догоняем с отдельным таймером, чтобы не путать с BeatDelay.
        if (!Approach(ent, target))
        {
            if (Transform(ent).GridUid != Transform(target).GridUid || now > ent.Comp.ChaseDeadline)
            {
                TeleportToTarget(ent, target);
                ent.Comp.ChaseDeadline = now + TimeSpan.FromSeconds(ent.Comp.HuntTimeout);
            }
            return;
        }

        ent.Comp.ChaseDeadline = now + TimeSpan.FromSeconds(ent.Comp.HuntTimeout);

        if (now < ent.Comp.NextAction || ent.Comp.Pending != null)
            return;

        if (ent.Comp.Beat >= Beats.Length)
        {
            StartDeathmatch(ent, target);
            return;
        }

        var beatIndex = ent.Comp.Beat;
        var (goal, keyPrefix, variants) = Beats[ent.Comp.Beat++];
        var enrichedGoal = $"[Шаг {beatIndex + 1} из {Beats.Length}] {goal}";
        Speak(ent, enrichedGoal, PickLocKey(keyPrefix, variants), recordHistory: true);
        ent.Comp.NextAction = now + TimeSpan.FromSeconds(ent.Comp.BeatDelay);
    }

    private bool CheckPilotAbandoned(Entity<ZinaidaComponent> ent, EntityUid target, TimeSpan now)
    {
        var stillPiloting = TryComp<PilotComponent>(target, out var pilot) && pilot.Console != null;
        if (stillPiloting)
        {
            ent.Comp.PilotLeftConsoleAt = null;
            return false;
        }

        ent.Comp.PilotLeftConsoleAt ??= now;
        if (now - ent.Comp.PilotLeftConsoleAt.Value < TimeSpan.FromSeconds(ent.Comp.PilotAbandonGrace))
            return false;

        ent.Comp.PilotCooldowns[target] = now + TimeSpan.FromSeconds(ent.Comp.PilotCooldown * 0.5f);
        Say(ent, Loc.GetString(PickLocKey("zinaida-hunt-abandoned", 3)));
        GoHome(ent, now);
        return true;
    }

    private void TeleportToTarget(Entity<ZinaidaComponent> ent, EntityUid target)
    {
        Unsit(ent);
        _steering.Unregister(ent);
        _transform.SetCoordinates(ent, Transform(target).Coordinates);
        _chat.TrySendInGameICMessage(
            ent,
            Loc.GetString(PickLocKey("zinaida-jump-emote", 2)),
            InGameICChatType.Emote,
            ChatTransmitRange.Normal);
    }

    private void StartDeathmatch(Entity<ZinaidaComponent> ent, EntityUid target)
    {
        var alreadyFighting = ent.Comp.State == ZinaidaState.Deathmatch;
        CancelPending(ent.Comp);
        ent.Comp.State = ZinaidaState.Deathmatch;
        ent.Comp.Target = target;
        ent.Comp.PilotLeftConsoleAt = null;
        _steering.Unregister(ent);
        Unsit(ent);

        if (!alreadyFighting)
            Say(ent, Loc.GetString(PickLocKey("zinaida-deathmatch", 4)));

        EnsureWeapon(ent);
        Aggro(ent, target);

        var htn = EnsureComp<HTNComponent>(ent);
        htn.RootTask = new HTNCompoundTask { Task = "SimpleHostileCompound" };
        htn.Blackboard.SetValue(NPCBlackboard.Owner, ent.Owner);
        htn.Blackboard.SetValue(NPCBlackboard.NavInteract, true);
        htn.Blackboard.SetValue(NPCBlackboard.NavPry, true);
        _htn.Replan(htn);
    }

    private void EnsureWeapon(Entity<ZinaidaComponent> ent)
    {
        var activeItem = _hands.GetActiveItem(ent.Owner);
        if (activeItem != null && MetaData(activeItem.Value).EntityPrototype?.ID == ent.Comp.Weapon)
            return;

        var weapon = Spawn(ent.Comp.Weapon, Transform(ent).Coordinates);
        if (!_hands.TryPickupAnyHand(ent, weapon))
            QueueDel(weapon);
    }

    private void Aggro(EntityUid uid, EntityUid target)
    {
        EnsureComp<FactionExceptionComponent>(uid);
        _faction.AggroEntity(uid, target);
    }

    private void ClearHostilesAndHtn(EntityUid uid)
    {
        if (TryComp<FactionExceptionComponent>(uid, out var exception))
        {
            foreach (var hostile in new List<EntityUid>(exception.Hostiles))
            {
                _faction.DeAggroEntity((uid, exception), hostile);
            }
        }

        RemComp<HTNComponent>(uid);
    }

    private void UpdateDeathmatch(Entity<ZinaidaComponent> ent, TimeSpan now)
    {
        if (ent.Comp.Target is { } target && Exists(target) && !TerminatingOrDeleted(target) && _mobState.IsAlive(target))
            return;

        if (ent.Comp.Target is { } defeated)
            ent.Comp.PilotCooldowns[defeated] = now + TimeSpan.FromSeconds(ent.Comp.PilotCooldown);

        ClearHostilesAndHtn(ent);
        EnsureComp<ActiveNPCComponent>(ent);
        Say(ent, Loc.GetString(PickLocKey("zinaida-victory", 4)));
        GoHome(ent, now);
    }

    private void OnDamaged(Entity<ZinaidaComponent> ent, ref DamageChangedEvent args)
    {
        if (!args.DamageIncreased || args.Origin is not { } attacker || attacker == ent.Owner
            || HasComp<ActorComponent>(ent) || !_mobState.IsAlive(ent) || !_mobState.IsAlive(attacker))
            return;

        if (ent.Comp.State == ZinaidaState.Deathmatch)
            Aggro(ent, attacker);
        else
            StartDeathmatch(ent, attacker);
    }

    private void OnSpoke(EntitySpokeEvent args)
    {
        if (string.IsNullOrWhiteSpace(args.Message) || !HasComp<ActorComponent>(args.Source))
            return;

        var now = _timing.CurTime;
        var sourceXform = Transform(args.Source);
        var query = EntityQueryEnumerator<ZinaidaComponent, TransformComponent>();

        while (query.MoveNext(out var uid, out var comp, out var xform))
        {
            if (args.Source == uid
                || comp.State == ZinaidaState.Deathmatch
                || HasComp<ActorComponent>(uid)
                || !_mobState.IsAlive(uid))
                continue;

            if (xform.MapID != sourceXform.MapID
                || !xform.Coordinates.TryDistance(EntityManager, sourceXform.Coordinates, out var distance)
                || distance > HearRange)
                continue;

            var isCurrentTarget = args.Source == comp.Target;
            var addressed = AddressRegex.IsMatch(args.Message);

            // В сценарии и на охоте слушаем только самого пилота, чтобы прохожие не сбивали контекст.
            if (comp.State is ZinaidaState.Scenario or ZinaidaState.Hunt)
            {
                if (!isCurrentTarget)
                    continue;
                comp.LastHeard = TrimHeard(args.Message);
                continue;
            }

            if (!isCurrentTarget && !addressed)
                continue;

            comp.LastHeard = TrimHeard(args.Message);

            if (now < comp.NextReply || comp.Pending != null)
                continue;

            comp.NextReply = now + TimeSpan.FromSeconds(comp.ReplyCooldown);

            var ent = (uid, comp);
            var previousTarget = comp.Target;
            if (!isCurrentTarget)
            {
                ResetConversation(comp);
                comp.Target = args.Source;
            }

            Speak(ent, "Ответь на его слова в своём духе.", PickLocKey("zinaida-reply", 10), recordHistory: true);

            if (comp.State == ZinaidaState.Listen && isCurrentTarget)
            {
                comp.Deadline = now + TimeSpan.FromSeconds(comp.ListenDuration);
            }
            else if (comp.State == ZinaidaState.Idle)
            {
                // Не привязываемся навечно к случайному прохожему, если не перешли в диалог.
                comp.Target = previousTarget;
            }
        }
    }

    private bool TryFindPilot(EntityUid self, ZinaidaComponent comp, TimeSpan now, out EntityUid pilot)
    {
        PruneCooldowns(comp.PilotCooldowns, now);
        var map = Transform(self).MapID;
        var query = EntityQueryEnumerator<PilotComponent, ActorComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var pilotComp, out _, out var xform))
        {
            if (uid == self || pilotComp.Console == null || xform.MapID != map || !_mobState.IsAlive(uid))
                continue;

            if (comp.PilotCooldowns.TryGetValue(uid, out var until) && now < until)
                continue;

            pilot = uid;
            return true;
        }

        pilot = default;
        return false;
    }

    private bool TryFindVictim(Entity<ZinaidaComponent> ent, TimeSpan now, out EntityUid victim)
    {
        PruneCooldowns(ent.Comp.PesterCooldowns, now);
        var xform = Transform(ent);
        var candidates = new List<EntityUid>();

        foreach (var entity in _lookup.GetEntitiesInRange<ActorComponent>(xform.Coordinates, ent.Comp.PesterRange))
        {
            var owner = entity.Owner;
            if (owner == ent.Owner || !_mobState.IsAlive(owner))
                continue;

            if (Transform(owner).GridUid != xform.GridUid)
                continue;

            if (ent.Comp.PesterCooldowns.TryGetValue(owner, out var until) && now < until)
                continue;

            candidates.Add(owner);
        }

        if (candidates.Count == 0)
        {
            victim = default;
            return false;
        }

        victim = _random.Pick(candidates);
        return true;
    }

    private void PruneCooldowns(Dictionary<EntityUid, TimeSpan> dict, TimeSpan now)
    {
        if (dict.Count == 0)
            return;

        List<EntityUid>? toRemove = null;
        foreach (var (uid, until) in dict)
        {
            if (now >= until || TerminatingOrDeleted(uid))
            {
                toRemove ??= new List<EntityUid>();
                toRemove.Add(uid);
            }
        }

        if (toRemove == null)
            return;

        foreach (var uid in toRemove)
        {
            dict.Remove(uid);
        }
    }

    private bool IsValidTarget(EntityUid self, EntityUid? targetOpt, bool requireAlive)
    {
        if (targetOpt is not { } target || target == self || TerminatingOrDeleted(target))
            return false;

        return !requireAlive || _mobState.IsAlive(target);
    }

    private bool InSameMapDistance(EntityUid a, EntityUid b, float maxDistance)
    {
        var xa = Transform(a);
        var xb = Transform(b);
        return xa.MapID == xb.MapID
               && xa.Coordinates.TryDistance(EntityManager, xb.Coordinates, out var dist)
               && dist <= maxDistance;
    }

    private bool Approach(Entity<ZinaidaComponent> ent, EntityUid target)
    {
        var xform = Transform(target);
        if (Transform(ent).Coordinates.TryDistance(EntityManager, xform.Coordinates, out var distance)
            && distance <= TalkRange)
        {
            _steering.Unregister(ent);
            return true;
        }

        MoveTo(ent, xform.Coordinates);
        return false;
    }

    private void MoveTo(EntityUid uid, EntityCoordinates coordinates)
    {
        Unsit(uid);
        EnsureComp<ActiveNPCComponent>(uid);
        var steering = _steering.Register(uid, coordinates);
        steering.Range = 1.25f;
        steering.Flags |= PathFlags.Interact | PathFlags.Access | PathFlags.Prying;
    }

    private void TrySit(EntityUid uid)
    {
        if (!TryComp<BuckleComponent>(uid, out var buckle) || buckle.Buckled)
            return;

        foreach (var strap in _lookup.GetEntitiesInRange<StrapComponent>(Transform(uid).Coordinates, 1.3f))
        {
            if (_buckle.TryBuckle(uid, uid, strap, buckle, popup: false))
                return;
        }
    }

    private void Unsit(EntityUid uid)
    {
        if (TryComp<BuckleComponent>(uid, out var buckle) && buckle.Buckled)
            _buckle.Unbuckle((uid, buckle), null);
    }

    private void EmoteRandom(EntityUid uid, string prefix, int variants)
    {
        _chat.TrySendInGameICMessage(
            uid,
            Loc.GetString(PickLocKey(prefix, variants)),
            InGameICChatType.Emote,
            ChatTransmitRange.Normal);
    }

    private string PickLocKey(string prefix, int variants)
    {
        return variants <= 1 ? prefix : $"{prefix}-{_random.Next(1, variants + 1)}";
    }

    private TimeSpan RandomPause(ZinaidaComponent comp)
    {
        var min = Math.Max(5f, comp.PesterMin);
        var max = Math.Max(min, comp.PesterMax);
        return TimeSpan.FromSeconds(_random.NextFloat(min, max));
    }

    private TimeSpan RandomEmotePause(ZinaidaComponent comp)
    {
        var min = Math.Max(8f, comp.EmoteMin);
        var max = Math.Max(min, comp.EmoteMax);
        return TimeSpan.FromSeconds(_random.NextFloat(min, max));
    }
}
