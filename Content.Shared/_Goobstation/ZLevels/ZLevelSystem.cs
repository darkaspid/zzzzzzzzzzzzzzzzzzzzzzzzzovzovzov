using System.Numerics;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Timing;

namespace Content.Shared._Goobstation.ZLevels;

public static partial class ZConfig
{
    /// <summary>Сдвиг следующего этажа относительно предыдущего (мировые координаты).</summary>
    public static readonly Vector2 LevelStride = new(0f, 512f);

    public const float ViewRange = 14f;
    public const int ClientMaxOpenings = 64;
    public const float PvsAnchorGrace = 1.5f;

    public const float FallDelayMob = 0.3f;
    public const float FallDelayThing = 0.12f;
    public const float FallDamagePerLevel = 12f;
    public const float CrushDamage = 8f;
    public const int MaxFallLevels = 4;

    // ---------------- взрывы между этажами ----------------

    /// <summary>Максимум этажей, на которые распространится взрыв (в каждую сторону).</summary>
    public const int MaxExplosionDepth = 8;
    /// <summary>Множитель интенсивности взрыва на каждый следующий этаж (через перекрытие).</summary>
    public const float ExplosionLevelFalloff = 0.45f;
    /// <summary>Минимальная интенсивность, при которой ещё есть смысл распространять взрыв выше/ниже.</summary>
    public const float ExplosionMinPropagateIntensity = 1f;

    /// <summary>Шанс/сила пробития перекрытия при взрыве СНИЗУ (потолок нижнего этажа = пол верхнего).</summary>
    public const float ExplosionCeilingBreachScale = 1.0f;
    /// <summary>Шанс/сила пробития пола при взрыве СВЕРХУ (удар в пол нижнего этажа).</summary>
    public const float ExplosionFloorBreachScale = 0.35f;

    /// <summary>Доля интенсивности тайла, уходящая через открытый проём («выброс по шахте»).</summary>
    public const float ExplosionVentFactor = 0.7f;
    /// <summary>Во сколько тайлов «растекается» выброс через проём (объём = интенсивность тайла × это).</summary>
    public const float ExplosionVentTiles = 9f;
    /// <summary>Максимум выбросов через проёмы с одного взрыва на один соседний этаж.</summary>
    public const int ExplosionVentMax = 6;
    /// <summary>Минимальная интенсивность тайла, при которой проём вообще даёт выброс.</summary>
    public const float ExplosionVentMinIntensity = 4f;

    /// <summary>Радиус (м) ударной волны по мобам на соседнем этаже (сбивание с ног).</summary>
    public const float ExplosionShockRadius = 7f;
    public const float ExplosionShockMinIntensity = 6f;

    public static readonly TimeSpan FallFxTime = TimeSpan.FromSeconds(0.45);

    public const float GasPeriod = 0.5f;
    public const int GasBudget = 16;
    public const float GasConductance = 0.6f;

    public const float ShootDownSpreadDeg = 4f;
    public const float ShootDownReach = 12f;
    public const int FloorBudget = 24;
}

/// <summary>Поднимается на упавшей сущности. Подписывайтесь для интеграции (Shitmed: урон по ногам и т.п.).</summary>
[ByRefEvent]
public partial record struct ZLandedEvent(int Levels, float Damage);

public sealed partial class ZLevelSystem : EntitySystem
{
    [Dependency] SharedMapSystem _map = default!;
    [Dependency] SharedTransformSystem _xform = default!;
    [Dependency] IGameTiming _timing = default!;

    private readonly HashSet<EntityUid> _openings = new();
    private readonly HashSet<EntityUid> _viewOpenings = new();
    private readonly Dictionary<(EntityUid, Vector2i), EntityUid> _byTile = new();
    private bool _dirty = true;
    private bool _hasUnresolved;
    private TimeSpan _retryAt;

    public IReadOnlyCollection<EntityUid> Openings => _openings;
    /// <summary>Сетевые слепки проёмов (ZOpeningViewComponent) — видны всем игрокам.</summary>
    public IReadOnlyCollection<EntityUid> ViewOpenings => _viewOpenings;

    public override void Initialize()
    {
        SubscribeLocalEvent<ZOpeningComponent, ComponentStartup>((u, _, _) => { _openings.Add(u); _dirty = true; });
        SubscribeLocalEvent<ZOpeningComponent, ComponentShutdown>((u, _, _) => { _openings.Remove(u); _dirty = true; });
        SubscribeLocalEvent<ZOpeningViewComponent, ComponentStartup>((u, _, _) => _viewOpenings.Add(u));
        SubscribeLocalEvent<ZOpeningViewComponent, ComponentShutdown>((u, _, _) => _viewOpenings.Remove(u));
    }

    public void MarkDirty() => _dirty = true;

    public EntityUid? Below(EntityUid grid) => TryComp(grid, out ZLevelGridComponent? c) ? c.Below : null;
    public EntityUid? Above(EntityUid grid) => TryComp(grid, out ZLevelGridComponent? c) ? c.Above : null;
    public int Level(EntityUid grid) => TryComp(grid, out ZLevelGridComponent? c) ? c.Level : 0;

    /// <summary>Этажи снизу вверх.</summary>
    public List<EntityUid> Chain(EntityUid grid)
    {
        var cur = grid;
        var guard = 0;
        while (Below(cur) is { } b && guard++ < 64) cur = b;
        var list = new List<EntityUid> { cur };
        while (Above(cur) is { } a && guard++ < 128) { list.Add(a); cur = a; }
        return list;
    }

    public void Link(EntityUid lower, EntityUid upper)
    {
        var l = EnsureComp<ZLevelGridComponent>(lower);
        var u = EnsureComp<ZLevelGridComponent>(upper);
        l.Above = upper;
        u.Below = lower;
        Dirty(lower, l);
        // пересчёт номеров этажей вверх по цепочке
        var level = l.Level;
        var cur = upper;
        var guard = 0;
        while (guard++ < 64 && TryComp(cur, out ZLevelGridComponent? c))
        {
            c.Level = ++level;
            Dirty(cur, c);
            if (c.Above is not { } next) break;
            cur = next;
        }

        // все этажи обязаны иметь одинаковый поворот и строго кратный LevelStride сдвиг,
        // иначе вид вниз, падение и взрывы «съезжают» относительно друг друга
        AlignChain(lower);
    }

    /// <summary>
    /// Выравнивает все этажи цепочки по <paramref name="anchor"/>: тот же мировой поворот,
    /// позиция = позиция якоря + (разница этажей) × <see cref="ZConfig.LevelStride"/>.
    /// </summary>
    public void AlignChain(EntityUid anchor)
    {
        var rot = _xform.GetWorldRotation(anchor);
        var basePos = _xform.GetWorldPosition(anchor);
        var baseLevel = Level(anchor);

        foreach (var g in Chain(anchor))
        {
            if (g == anchor)
                continue;

            var want = basePos + ZConfig.LevelStride * (Level(g) - baseLevel);
            _xform.SetWorldPosition(g, want);
            _xform.SetWorldRotation(g, rot);
        }
    }

    public Vector2 LocalOf(EntityUid grid, Vector2 world) => Vector2.Transform(world, _xform.GetInvWorldMatrix(grid));

    /// <summary>Мировая точка на этаже `from` → мировая точка на этаже `to` с тем же локальным XY.</summary>
    public Vector2 Project(EntityUid from, EntityUid to, Vector2 world)
        => Vector2.Transform(LocalOf(from, world), _xform.GetWorldMatrix(to));

    public EntityCoordinates Mirror(EntityUid from, EntityUid to, Vector2 world) => new(to, LocalOf(from, world));

    public Vector2i TileOf(EntityUid grid, Vector2 world)
        => TryComp(grid, out MapGridComponent? g) ? _map.WorldToTile(grid, g, world) : default;

    /// <summary>
    /// Грид и тайл проёма. Сначала явная привязка (<see cref="ZOpeningComponent.Bound"/>), иначе по трансформу.
    /// </summary>
    public bool TryPlacement(EntityUid uid, ZOpeningComponent op, out EntityUid grid, out Vector2i tile)
    {
        grid = default;
        tile = default;

        if (op.Bound && op.Grid is { } bg && !Deleted(bg) && HasComp<MapGridComponent>(bg))
        {
            grid = bg;
            tile = op.Tile;
            return true;
        }

        if (!TryComp(uid, out TransformComponent? xf) || xf.GridUid is not { } g || !TryComp(g, out MapGridComponent? mg))
            return false;

        grid = g;
        tile = _map.CoordinatesToTile(g, mg, xf.Coordinates);
        return true;
    }

    /// <summary>Грид, которому принадлежит проём (или null).</summary>
    public EntityUid? OpeningGrid(EntityUid uid, ZOpeningComponent op)
        => TryPlacement(uid, op, out var g, out _) ? g : null;

    /// <summary>Мировая позиция центра тайла проёма (не зависит от того, куда движок переподчинил сущность).</summary>
    public Vector2 OpeningWorld(EntityUid uid, ZOpeningComponent op)
    {
        if (TryPlacement(uid, op, out var g, out var t) && TryComp(g, out MapGridComponent? mg))
            return _xform.ToMapCoordinates(_map.GridTileToLocal(g, mg, t)).Position;

        return _xform.GetWorldPosition(uid);
    }

    /// <summary>Привязать проём к гриду/тайлу (сервер; после вызова проём переживает пустой тайл).</summary>
    public void Bind(EntityUid uid, ZOpeningComponent op, EntityUid grid, Vector2i tile)
    {
        op.Bound = true;
        op.Grid = grid;
        op.Tile = tile;
        Dirty(uid, op);
        _dirty = true;
    }

    /// <summary>O(1) поиск проёма по тайлу (индекс пересобирается лениво).</summary>
    public bool TryOpening(EntityUid grid, Vector2i tile, out Entity<ZOpeningComponent> ent)
    {
        if (_dirty || (_hasUnresolved && _timing.CurTime >= _retryAt)) Rebuild();
        if (_byTile.TryGetValue((grid, tile), out var uid) && TryComp(uid, out ZOpeningComponent? op))
        {
            ent = (uid, op);
            return true;
        }
        ent = default;
        return false;
    }

    private void Rebuild()
    {
        _dirty = false;
        _hasUnresolved = false;
        _byTile.Clear();
        foreach (var u in _openings)
        {
            if (!TryComp(u, out ZOpeningComponent? op) || !TryPlacement(u, op, out var g, out var tile))
            {
                // ещё не привязан к гриду — повторим позже (с паузой, а не на каждый запрос)
                _hasUnresolved = true;
                continue;
            }
            _byTile[(g, tile)] = u;
        }

        if (_hasUnresolved)
            _retryAt = _timing.CurTime + TimeSpan.FromSeconds(1);
    }
}
