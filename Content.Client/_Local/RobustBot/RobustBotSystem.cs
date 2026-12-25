using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Melee.Events;
using Robust.Client.GameObjects;
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Shared.Console;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.IoC;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Network;
using Robust.Shared.Physics.Components;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Client._Local.RobustBot;

/// <summary>
/// Двухуровневый бот-робаст.
///  Уровень 1 (FSM, каждый тик, 0 мс): автоудар, аим, кайт, A* путь, нажатие клавиш движения.
///  Уровень 2 (LLM, раз в ~2 с, Task.Run): выбирает стратегию (chase/kite/hold/flee) и приоритет цели.
/// Работает ТОЛЬКО при подключении к loopback-серверу (локальная сборка).
/// </summary>
public sealed partial class RobustBotSystem : EntitySystem
{
    [Dependency] IPlayerManager _player = default!;
    [Dependency] IGameTiming _timing = default!;
    [Dependency] IInputManager _input = default!;
    [Dependency] IClientNetManager _net = default!;
    [Dependency] SharedTransformSystem _xform = default!;
    [Dependency] SharedMapSystem _map = default!;
    [Dependency] EntityLookupSystem _lookup = default!;
    [Dependency] MobStateSystem _mobState = default!;
    [Dependency] SharedMeleeWeaponSystem _melee = default!;
    [Dependency] InputSystem _inputSys = default!;

    public enum BotState { Idle, Chase, Attack, Kite, Flee }

    public bool Enabled { get; private set; }
    public BotState State { get; private set; } = BotState.Idle;

    // ---------- LLM ----------
    private const float ThinkInterval = 2.0f;
    private float _timeSinceLastThink;
    private readonly ConcurrentQueue<BotDirective> _directives = new();
    private CancellationTokenSource _cts = new();
    private int _thinking; // 0/1, чтобы не плодить параллельные запросы
    private BotDirective _directive = new("chase", "nearest");

    // ---------- Path ----------
    private List<Vector2i>? _path;
    private int _pathIndex;
    private Vector2i _pathGoal;
    private TimeSpan _nextRepath;

    // ---------- Input ----------
    private readonly Dictionary<BoundKeyFunction, bool> _held = new();

    private const float AggroRadius = 12f;
    private const float KiteDistanceFactor = 0.8f;

    public override void Shutdown()
    {
        base.Shutdown();
        SetEnabled(false);
    }

    public bool SetEnabled(bool value)
    {
        if (value && !IsLoopbackServer())
        {
            Log.Warning("RobustBot: отказ, клиент подключён не к локальному серверу.");
            return false;
        }

        Enabled = value;
        if (!value)
        {
            _cts.Cancel();
            _cts = new CancellationTokenSource();
            ReleaseAllKeys();
            State = BotState.Idle;
            _path = null;
        }

        return true;
    }

    private bool IsLoopbackServer()
    {
        var ep = _net.ServerChannel?.RemoteEndPoint;
        return ep != null && System.Net.IPAddress.IsLoopback(ep.Address);
    }

    public override void Update(float frameTime)
    {
        if (!Enabled || !_timing.IsFirstTimePredicted)
            return;

        if (_player.LocalEntity is not { } self || !Exists(self))
            return;

        if (!IsLoopbackServer())
        {
            SetEnabled(false);
            return;
        }

        // Забираем свежие решения LLM (если есть).
        while (_directives.TryDequeue(out var d))
            _directive = d;

        var selfXform = Transform(self);
        var selfPos = _xform.GetWorldPosition(selfXform);
        var reach = GetReach(self, out var weaponUid, out var weapon);

        // Единственный сбор состояния за тик
        var targets = CollectTargets(self, selfXform, selfPos);

        // ===== РЕФЛЕКС: автоудар без участия LLM =====
        TryAutoStrike(self, selfXform, selfPos, reach, weaponUid, weapon, targets);

        // ===== LLM: фоновый запрос =====
        _timeSinceLastThink += frameTime;
        if (_timeSinceLastThink >= ThinkInterval)
        {
            _timeSinceLastThink = 0f;
            RequestThink(self, selfPos, targets);
        }

        // ===== FSM =====
        RunFsm(self, selfXform, selfPos, reach, targets);
    }

    // ------------------------------------------------------------------
    //  Сбор данных ECS
    // ------------------------------------------------------------------

    private readonly record struct TargetInfo(EntityUid Uid, Vector2 Pos, float Dist, float Damage);

    private List<TargetInfo> CollectTargets(EntityUid self, TransformComponent selfXform, Vector2 selfPos)
    {
        var result = new List<TargetInfo>();
        foreach (var ent in _lookup.GetEntitiesInRange<MobStateComponent>(selfXform.Coordinates, AggroRadius))
        {
            if (ent.Owner == self || !_mobState.IsAlive(ent.Owner, ent.Comp))
                continue;

            var pos = _xform.GetWorldPosition(ent.Owner);
            var dmg = TryComp<DamageableComponent>(ent.Owner, out var dmgComp) ? (float) dmgComp.TotalDamage : 0f;
            result.Add(new TargetInfo(ent.Owner, pos, Vector2.Distance(selfPos, pos), dmg));
        }

        return result;
    }

    private float GetReach(EntityUid self, out EntityUid weaponUid, out MeleeWeaponComponent? weapon)
    {
        if (_melee.TryGetWeapon(self, out weaponUid, out weapon))
            return weapon.Range;

        weaponUid = default;
        weapon = null;
        return 1.0f;
    }

    // ------------------------------------------------------------------
    //  Рефлекс: удар
    // ------------------------------------------------------------------

    private void TryAutoStrike(EntityUid self, TransformComponent selfXform, Vector2 selfPos, float reach,
        EntityUid weaponUid, MeleeWeaponComponent? weapon, List<TargetInfo> targets)
    {
        if (weapon == null || weapon.NextAttack > _timing.CurTime)
            return;

        // Любое живое существо в радиусе руки: бьём ближайшее, не спрашивая нейросеть.
        TargetInfo? best = null;
        foreach (var t in targets)
        {
            if (t.Dist <= reach && (best == null || t.Dist < best.Value.Dist))
                best = t;
        }

        if (best is not { } target)
            return;

        // Аим: координаты удара = позиция цели.
        var targetCoords = _xform.GetMoverCoordinates(target.Uid);

        RaisePredictiveEvent(new LightAttackEvent(
            GetNetEntity(target.Uid),
            GetNetEntity(weaponUid),
            GetNetCoordinates(targetCoords)));
    }

    // ------------------------------------------------------------------
    //  FSM
    // ------------------------------------------------------------------

    private void RunFsm(EntityUid self, TransformComponent selfXform, Vector2 selfPos, float reach, List<TargetInfo> targets)
    {
        if (targets.Count == 0)
        {
            State = BotState.Idle;
            ReleaseAllKeys();
            return;
        }

        var target = PickTarget(targets);

        State = _directive.Action switch
        {
            "flee" => BotState.Flee,
            "hold" => target.Dist <= reach ? BotState.Attack : BotState.Idle,
            "kite" => target.Dist < reach * KiteDistanceFactor ? BotState.Kite : BotState.Chase,
            _ => target.Dist <= reach * 0.9f ? BotState.Attack : BotState.Chase,
        };

        switch (State)
        {
            case BotState.Idle:
            case BotState.Attack:
                SetMove(Vector2.Zero); // стоим и бьём (рефлекс уже сработал выше)
                break;

            case BotState.Chase:
                MoveAlongPath(selfXform, selfPos, target.Pos);
                break;

            case BotState.Kite:
            case BotState.Flee:
                var away = selfPos - target.Pos;
                SetMove(away.LengthSquared() > 0.001f ? Vector2.Normalize(away) : Vector2.Zero);
                _path = null;
                break;
        }
    }

    private TargetInfo PickTarget(List<TargetInfo> targets)
    {
        return _directive.Target switch
        {
            "weakest" => targets.OrderByDescending(t => t.Damage).First(),   // больше урона = слабее
            "strongest" => targets.OrderBy(t => t.Damage).First(),
            _ => targets.OrderBy(t => t.Dist).First(),
        };
    }

    // ------------------------------------------------------------------
    //  A* + движение
    // ------------------------------------------------------------------

    private void MoveAlongPath(TransformComponent selfXform, Vector2 selfPos, Vector2 targetPos)
    {
        if (selfXform.GridUid is not { } gridUid || !TryComp<MapGridComponent>(gridUid, out var grid))
        {
            // Вне грида (космос): просто летим прямо.
            SetMove(Direction(selfPos, targetPos));
            return;
        }

        var startTile = _map.CoordinatesToTile(gridUid, grid, selfXform.Coordinates);
        var goalTile = _map.WorldToTile(gridUid, grid, targetPos);

        if (_path == null || _pathGoal != goalTile || _timing.CurTime > _nextRepath)
        {
            _path = GridAStar.FindPath(startTile, goalTile, t => IsTileBlocked(gridUid, grid, t));
            _pathGoal = goalTile;
            _pathIndex = 0;
            _nextRepath = _timing.CurTime + TimeSpan.FromSeconds(0.5);
        }

        if (_path == null || _path.Count == 0)
        {
            SetMove(Direction(selfPos, targetPos));
            return;
        }

        while (_pathIndex < _path.Count - 1 &&
               Vector2.Distance(selfPos, TileCenter(gridUid, grid, _path[_pathIndex])) < 0.35f)
            _pathIndex++;

        SetMove(Direction(selfPos, TileCenter(gridUid, grid, _path[_pathIndex])));
    }

    private Vector2 TileCenter(EntityUid gridUid, MapGridComponent grid, Vector2i tile)
    {
        var local = new Vector2((tile.X + 0.5f) * grid.TileSize, (tile.Y + 0.5f) * grid.TileSize);
        return Vector2.Transform(local, _xform.GetWorldMatrix(gridUid));
    }

    private bool IsTileBlocked(EntityUid gridUid, MapGridComponent grid, Vector2i tile)
    {
        if (_map.GetTileRef(gridUid, grid, tile).Tile.IsEmpty)
            return true; // космос

        foreach (var anchored in _map.GetAnchoredEntities(gridUid, grid, tile))
        {
            if (TryComp<PhysicsComponent>(anchored, out var phys) && phys.CanCollide && phys.Hard)
                return true;
        }

        return false;
    }

    private static Vector2 Direction(Vector2 from, Vector2 to)
    {
        var d = to - from;
        return d.LengthSquared() > 0.0001f ? Vector2.Normalize(d) : Vector2.Zero;
    }

    // ------------------------------------------------------------------
    //  LLM (фон)
    // ------------------------------------------------------------------

    private void RequestThink(EntityUid self, Vector2 selfPos, List<TargetInfo> targets)
    {
        if (Interlocked.Exchange(ref _thinking, 1) == 1)
            return; // предыдущий запрос ещё думает

        // Контекст собираем в потоке игры, в фон уходит только готовая строка.
        var selfDmg = TryComp<DamageableComponent>(self, out var d) ? (float) d.TotalDamage : 0f;

        // Ручное формирование JSON (System.Text.Json заблокирован в sandbox)
        var enemiesJson = new StringBuilder();
        enemiesJson.Append("[");
        var enemies = targets.OrderBy(t => t.Dist).Take(5).ToList();
        for (int i = 0; i < enemies.Count; i++)
        {
            var t = enemies[i];
            enemiesJson.Append($"{{\"dist\":{MathF.Round(t.Dist, 1)},\"dmg\":{MathF.Round(t.Damage, 1)}}}");
            if (i < enemies.Count - 1)
                enemiesJson.Append(",");
        }
        enemiesJson.Append("]");

        var ctx = $"{{\"hp_damage\":{MathF.Round(selfDmg, 1)},\"pos\":[{MathF.Round(selfPos.X, 1)},{MathF.Round(selfPos.Y, 1)}],\"enemies\":{enemiesJson}}}";

        var prompt = "Ты бот-робаст в SS14: давишь всё живое. Ситуация: " + ctx +
                     ". Выбери стратегию. JSON: {\"action\":\"chase|kite|hold|flee\",\"target\":\"nearest|weakest|strongest\"}";
        var ct = _cts.Token;

        Task.Run(async () =>
        {
            try
            {
                var raw = await OllamaBridge.AskAIAsync(prompt, ct);
                if (!ct.IsCancellationRequested && OllamaBridge.TryParseDirective(raw, out var directive))
                    _directives.Enqueue(directive); // разберёт главный поток в Update
            }
            finally
            {
                Interlocked.Exchange(ref _thinking, 0);
            }
        }, ct);
    }

    // ------------------------------------------------------------------
    //  Актуатор: эмуляция нажатий клавиш движения (0 мс)
    //  ВНИМАНИЕ: единственное место, зависящее от версии Robust. Подгоните под свой форк.
    // ------------------------------------------------------------------

    private void SetMove(Vector2 dir)
    {
        Press(EngineKeyFunctions.MoveUp, dir.Y > 0.35f);
        Press(EngineKeyFunctions.MoveDown, dir.Y < -0.35f);
        Press(EngineKeyFunctions.MoveRight, dir.X > 0.35f);
        Press(EngineKeyFunctions.MoveLeft, dir.X < -0.35f);
    }

    private void Press(BoundKeyFunction function, bool down)
    {
        if (_held.TryGetValue(function, out var cur) && cur == down)
            return;

        _held[function] = down;

        var message = new ClientFullInputCmdMessage(
            _timing.CurTick,
            _timing.TickFraction,
            _input.NetworkBindMap.KeyFunctionID(function),
            default,
            default,
            down ? BoundKeyState.Down : BoundKeyState.Up,
            default);

        _inputSys.HandleInputCommand(_player.LocalSession, function, message);
    }

    private void ReleaseAllKeys()
    {
        foreach (var fn in _held.Keys.ToList())
            Press(fn, false);
    }
}

/// <summary>Консольная команда: robustbot [on|off]</summary>
public sealed partial class RobustBotCommand : IConsoleCommand
{
    public string Command => "robustbot";
    public string Description => "Включает/выключает локального бота-робаста (только loopback-сервер).";
    public string Help => "robustbot [on|off]";

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        var sys = IoCManager.Resolve<IEntityManager>().System<RobustBotSystem>();
        var want = args.Length > 0 ? args[0] == "on" : !sys.Enabled;

        if (!sys.SetEnabled(want) && want)
            shell.WriteError("Отказ: подключитесь к локальному серверу (127.0.0.1).");
        else
            shell.WriteLine(sys.Enabled ? "RobustBot: ON" : "RobustBot: OFF");
    }
}
