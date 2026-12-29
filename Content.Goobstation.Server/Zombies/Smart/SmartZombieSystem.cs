// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Goobstation.Common.CCVar;
using Content.Server.Buckle.Systems;
using Content.Server.Chat.Systems;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Pathfinding;
using Content.Server.NPC.Systems;
using Content.Shared.CombatMode;
using Content.Shared.Damage.Systems;
using Content.Shared.Examine;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Movement.Systems;
using Content.Shared.NPC;
using Content.Shared.NPC.Systems;
using Content.Shared.Stealth;
using Content.Shared.Weapons.Melee;
using Content.Shared.Zombies;
using Robust.Server.Player;
using Robust.Shared.Configuration;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Goobstation.Server.Zombies.Smart;

public sealed partial class SmartZombieSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IPlayerManager _players = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private BuckleSystem _buckle = default!;
    [Dependency] private ChatSystem _chat = default!;
    [Dependency] private PullingSystem _pulling = default!;
    [Dependency] private DamageableSystem _damageable = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private ExamineSystemShared _examine = default!;
    [Dependency] private HTNSystem _htn = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private MovementSpeedModifierSystem _speed = default!;
    [Dependency] private NpcFactionSystem _faction = default!;
    [Dependency] private NPCSteeringSystem _steering = default!;
    [Dependency] private PathfindingSystem _pathfinding = default!;
    [Dependency] private SharedCombatModeSystem _combat = default!;
    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private SharedMeleeWeaponSystem _melee = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private SharedStealthSystem _stealth = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private const string SmartRoot = "SmartZombieCompound";
    private const string VanillaRoot = "SimpleHostileCompound";

    private bool _enabled;
    private int _thinksPerTick;
    private float _visionRange;
    private float _hearing;
    private float _pressureDamage;
    private float _frenzySpeed;

    private TimeSpan _nextSweep;
    private TimeSpan _nextHordeUpdate;

    private readonly List<MapCoordinates> _playerPositions = new();
    private readonly List<(EntityUid Uid, SmartZombieComponent Comp)> _awake = new();
    private int _cursor;

    public override void Initialize()
    {
        base.Initialize();

        Subs.CVar(_cfg, GoobCVars.SmartZombieEnabled, v => { _enabled = v; _nextSweep = TimeSpan.Zero; }, true);
        Subs.CVar(_cfg, GoobCVars.SmartZombieThinksPerTick, v => _thinksPerTick = Math.Max(1, v), true);
        Subs.CVar(_cfg, GoobCVars.SmartZombieVisionRange, v => _visionRange = v, true);
        Subs.CVar(_cfg, GoobCVars.SmartZombieHearing, v => _hearing = v, true);
        Subs.CVar(_cfg, GoobCVars.SmartZombiePressureDamage, v => _pressureDamage = v, true);
        Subs.CVar(_cfg, GoobCVars.SmartZombieFrenzySpeed, v => _frenzySpeed = v, true);

        SubscribeLocalEvent<EntityZombifiedEvent>(OnZombified);
        SubscribeLocalEvent<SmartZombieComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<SmartZombieComponent, RefreshMovementSpeedModifiersEvent>(OnRefreshSpeed);

        InitializeSenses();
    }

    private void OnZombified(ref EntityZombifiedEvent args)
    {
        if (_enabled)
            TryAdopt(args.Target);
    }

    private void TryAdopt(EntityUid uid)
    {
        // Чужие кастомные мозги (боссы и т.п.) не трогаем.
        if (HasComp<SmartZombieComponent>(uid)
            || !TryComp<HTNComponent>(uid, out var htn)
            || htn.RootTask.Task.Id != VanillaRoot)
            return;

        var comp = AddComp<SmartZombieComponent>(uid);
        comp.NextThink = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(0f, 0.5f));

        htn.Blackboard.SetValue(NPCBlackboard.NavSmash, true);
        htn.Blackboard.SetValue(NPCBlackboard.NavPry, true);
        htn.Blackboard.SetValue(NPCBlackboard.NavClimb, true);
        htn.Blackboard.SetValue(NPCBlackboard.NavInteract, true);
        SetRoot(htn, SmartRoot);
    }

    private void SetRoot(HTNComponent htn, string root)
    {
        htn.PlanningToken?.Cancel();
        htn.PlanningToken = null;
        htn.PlanningJob = null;

        if (htn.Plan != null)
            _htn.ShutdownPlan(htn);

        htn.RootTask = new HTNCompoundTask { Task = root };
        _htn.Replan(htn);
    }

    private void OnShutdown(Entity<SmartZombieComponent> ent, ref ComponentShutdown args)
    {
        ent.Comp.RouteCancel?.Cancel();

        if (TerminatingOrDeleted(ent))
            return;

        _steering.Unregister(ent);
        ent.Comp.SpeedScale = 1f;
        _speed.RefreshMovementSpeedModifiers(ent);
    }

    /// <summary>Остановить всё: NPC уснул (смерть, игрок вселился).</summary>
    public void Halt(EntityUid uid)
    {
        if (TerminatingOrDeleted(uid) || !TryComp<SmartZombieComponent>(uid, out var comp))
            return;

        _steering.Unregister(uid);
        _combat.SetInCombatMode(uid, false);
        comp.State = ZombieState.Idle;
        comp.Target = null;
        comp.Barrier = null;
        SetSpeed((uid, comp), 1f);
    }

    private void OnRefreshSpeed(Entity<SmartZombieComponent> ent, ref RefreshMovementSpeedModifiersEvent args)
    {
        args.ModifySpeed(ent.Comp.SpeedScale, ent.Comp.SpeedScale);
    }

    private void SetSpeed(Entity<SmartZombieComponent> ent, float scale)
    {
        if (MathHelper.CloseTo(ent.Comp.SpeedScale, scale))
            return;

        ent.Comp.SpeedScale = scale;
        _speed.RefreshMovementSpeedModifiers(ent);
    }

    /// <summary>Подхватывает зомби из прототипов, админ-спавна и после переключения CVar.</summary>
    private void Sweep()
    {
        if (_enabled)
        {
            var missing = new List<EntityUid>();
            var zombies = EntityQueryEnumerator<ZombieComponent, HTNComponent>();
            while (zombies.MoveNext(out var uid, out _, out _))
            {
                if (!HasComp<SmartZombieComponent>(uid))
                    missing.Add(uid);
            }

            foreach (var uid in missing)
                TryAdopt(uid);
        }

        var stale = new List<EntityUid>();
        var smart = EntityQueryEnumerator<SmartZombieComponent>();
        while (smart.MoveNext(out var uid, out _))
        {
            if (!_enabled || !HasComp<ZombieComponent>(uid))
                stale.Add(uid);
        }

        foreach (var uid in stale)
        {
            if (TryComp<HTNComponent>(uid, out var htn) && htn.RootTask.Task.Id == SmartRoot)
                SetRoot(htn, VanillaRoot);

            RemComp<SmartZombieComponent>(uid);
        }
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var now = _timing.CurTime;

        if (now >= _nextSweep)
        {
            _nextSweep = now + TimeSpan.FromSeconds(3);
            Sweep();
        }

        if (!_enabled)
            return;

        _awake.Clear();
        var query = EntityQueryEnumerator<SmartZombieComponent, ActiveNPCComponent>();
        while (query.MoveNext(out var uid, out var comp, out _))
        {
            if (!_mobState.IsIncapacitated(uid))
                _awake.Add((uid, comp));
        }

        if (_awake.Count == 0)
            return;

        if (now >= _nextHordeUpdate)
        {
            _nextHordeUpdate = now + TimeSpan.FromSeconds(1);
            CachePlayers();
            UpdateHordes();
        }

        CountBarrierAttackers();
        DeliverCalls(now);

        // Дорогое обдумывание идёт по кругу с бюджетом, чтобы никто не голодал.
        var thinks = 0;
        for (var i = 0; i < _awake.Count && thinks < _thinksPerTick; i++)
        {
            _cursor = (_cursor + 1) % _awake.Count;
            var (uid, comp) = _awake[_cursor];

            if (comp.NextThink > now)
                continue;

            thinks++;
            comp.NextThink = now + ThinkDelay(uid);
            Think((uid, comp), now);
        }

        // Удары дешёвые и должны быть отзывчивыми, поэтому каждый тик.
        foreach (var (uid, comp) in _awake)
        {
            Strike((uid, comp), now);
        }
    }

    private void CachePlayers()
    {
        _playerPositions.Clear();
        foreach (var session in _players.Sessions)
        {
            if (session.AttachedEntity is { } entity && !TerminatingOrDeleted(entity))
                _playerPositions.Add(_transform.GetMapCoordinates(entity));
        }
    }

    /// <summary>LOD: вдали от игроков думаем редко.</summary>
    private TimeSpan ThinkDelay(EntityUid uid)
    {
        var pos = _transform.GetMapCoordinates(uid);
        foreach (var player in _playerPositions)
        {
            if (player.MapId == pos.MapId && (player.Position - pos.Position).LengthSquared() < 35f * 35f)
                return TimeSpan.FromSeconds(_random.NextFloat(0.25f, 0.4f));
        }

        return TimeSpan.FromSeconds(2);
    }

    private float Distance(MapCoordinates a, MapCoordinates b)
    {
        return a.MapId == b.MapId ? (a.Position - b.Position).Length() : float.MaxValue;
    }
}
