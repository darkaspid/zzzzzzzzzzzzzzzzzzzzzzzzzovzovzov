using Content.Goobstation.Maths.FixedPoint;
using System.Numerics;
using Content.Shared._Goobstation.ZLevels;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.Maps;
using Content.Shared.Mobs.Components;
using Content.Shared.Popups;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Map.Events;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._Goobstation.ZLevels;

/// <summary>
/// Дыры в полу: пустой тайл на этаже, под которым есть этаж → авто-проём, всё заякоренное отвязывается и падает.
/// Обработка идёт из очереди с лимитом на тик (нет цепных скачков тикрейта). Стекло ломается от урона.
///
/// Авто-проём ВСЕГДА явно привязан к гриду/тайлу (<see cref="ZOpeningComponent.Bound"/>): когда плитка уничтожена,
/// движок переподчиняет сущность на пустом тайле карте, и без привязки пробоина «стояла в космосе без грида».
///
/// Взрывы соседних этажей не ломают плитку, а ставят проём поверх целой плитки (<see cref="QueueBreach"/>).
/// Такой проём закрывается, когда поверх кладут новую плитку (пластина → пол), а решётка (lattice) дыру НЕ закрывает.
/// </summary>
public sealed partial class ZFloorSystem : EntitySystem
{
    [Dependency] SharedMapSystem _map = default!;
    [Dependency] SharedTransformSystem _xform = default!;
    [Dependency] EntityLookupSystem _lookup = default!;
    [Dependency] ZLevelSystem _z = default!;
    [Dependency] SharedAudioSystem _audio = default!;
    [Dependency] SharedPopupSystem _popup = default!;
    [Dependency] DamageableSystem _damage = default!;
    [Dependency] IPrototypeManager _proto = default!;
    [Dependency] IRobustRandom _random = default!;
    [Dependency] ITileDefinitionManager _tileDefs = default!;

    private enum FloorOp : byte { Breach, BlastBreach, Heal }

    private static readonly SoundSpecifier CrashSound = new SoundPathSpecifier("/Audio/Effects/bang.ogg");
    private static readonly string[] DebrisProtos = { "PartRodMetal1", "FloorTileItemSteel", "ShardGlass" };

    private readonly Queue<(EntityUid Grid, Vector2i Tile, FloorOp Op)> _queue = new();
    private readonly HashSet<(EntityUid, Vector2i, FloorOp)> _queued = new();

    public override void Initialize()
    {
        SubscribeLocalEvent<TileChangedEvent>(OnTile);
        SubscribeLocalEvent<ZOpeningComponent, DamageChangedEvent>(OnGlassDamage);
    }

    /// <summary>
    /// Поставить проём поверх ЦЕЛОЙ плитки (взрыв соседнего этажа). Плитка остаётся — проём привязан к гриду.
    /// </summary>
    public void QueueBreach(EntityUid grid, Vector2i tile)
        => Enqueue(grid, tile, FloorOp.BlastBreach);

    private void Enqueue(EntityUid grid, Vector2i tile, FloorOp op)
    {
        if (_queued.Add((grid, tile, op)))
            _queue.Enqueue((grid, tile, op));
    }

    private void OnTile(ref TileChangedEvent ev)
    {
        var grid = ev.Entity.Owner;
        if (!HasComp<ZLevelGridComponent>(grid)) return;

        foreach (var c in ev.Changes)
        {
            if (c.NewTile.IsEmpty)
            {
                if (!c.OldTile.IsEmpty)
                    Enqueue(grid, c.GridIndices, FloorOp.Breach);
                continue;
            }

            if (c.OldTile.IsEmpty)
            {
                // решётка дыру не закрывает: сквозь неё всё равно видно и падают
                if (!IsLattice(c.NewTile))
                    Enqueue(grid, c.GridIndices, FloorOp.Heal);
                continue;
            }

            // плитка поверх плитки: пол, положенный на пластину, чинит пробоину
            if (c.OldTile.TypeId != c.NewTile.TypeId && IsPlacedOver(c.NewTile, c.OldTile))
                Enqueue(grid, c.GridIndices, FloorOp.Heal);
        }
    }

    private bool IsLattice(Tile tile)
        => _tileDefs[tile.TypeId] is ContentTileDefinition def && def.ID.Contains("Lattice");

    private bool IsPlacedOver(Tile newTile, Tile oldTile)
    {
        if (_tileDefs[newTile.TypeId] is not ContentTileDefinition nd
            || _tileDefs[oldTile.TypeId] is not ContentTileDefinition od)
            return false;

        return nd.BaseTurf is { } baseTurf && baseTurf.Id == od.ID;
    }

    public override void Update(float frameTime)
    {
        for (var i = 0; i < ZConfig.FloorBudget && _queue.TryDequeue(out var q); i++)
        {
            var (grid, idx, op) = q;
            _queued.Remove((grid, idx, op));

            if (Deleted(grid) || !TryComp(grid, out MapGridComponent? g)) continue;

            switch (op)
            {
                case FloorOp.Breach:
                    Breach(grid, g, idx, false);
                    break;
                case FloorOp.BlastBreach:
                    // за время в очереди плитку могли разрушить — тогда проём уже есть, а дубль не нужен
                    Breach(grid, g, idx, true);
                    break;
                case FloorOp.Heal:
                    if (_z.TryOpening(grid, idx, out var o) && o.Comp.AutoGenerated)
                        QueueDel(o);
                    break;
            }
        }
    }

    private void Breach(EntityUid grid, MapGridComponent g, Vector2i idx, bool fromBlast)
    {
        if (_z.Below(grid) is not { } below) return;

        var center = _map.GridTileToLocal(grid, g, idx);
        var fresh = false;
        if (!_z.TryOpening(grid, idx, out _))
        {
            var hole = Spawn("ZHoleAuto", center);
            if (TryComp(hole, out ZOpeningComponent? op))
                _z.Bind(hole, op, grid, idx); // ключевая строчка: проём принадлежит гриду, даже если тайл пуст
            else
                _z.MarkDirty();
            fresh = true;
        }

        var mp = _xform.ToMapCoordinates(center);
        foreach (var e in _lookup.GetEntitiesInRange(mp.MapId, mp.Position, 0.45f, LookupFlags.Static | LookupFlags.Dynamic))
        {
            var xf = Transform(e);
            if (!xf.Anchored || xf.GridUid != grid || HasComp<ZNoFallComponent>(e)
                || HasComp<ZOpeningComponent>(e) || HasComp<MapGridComponent>(e)) continue;
            _xform.Unanchor(e, xf); // оборудование теперь свободно и упадёт
        }

        if (fresh && fromBlast)
            Debris(grid, below, center);
    }

    /// <summary>Обломки перекрытия: сыпятся на нижний этаж и бьют тех, кто стоит под пробоиной.</summary>
    private void Debris(EntityUid grid, EntityUid below, EntityCoordinates center)
    {
        var world = _xform.ToMapCoordinates(center).Position;
        var lower = _z.Mirror(grid, below, world);

        _audio.PlayPvs(CrashSound, lower, AudioParams.Default.WithVolume(-3f));

        var count = _random.Next(1, 4);
        for (var i = 0; i < count; i++)
        {
            var id = _random.Pick(DebrisProtos);
            if (!_proto.HasIndex<EntityPrototype>(id)) continue;
            Spawn(id, lower.Offset(new Vector2(_random.NextFloat(-0.45f, 0.45f), _random.NextFloat(-0.45f, 0.45f))));
        }

        foreach (var mob in _lookup.GetEntitiesInRange<MobStateComponent>(lower, 0.7f))
        {
            _damage.TryChangeDamage(mob.Owner,
                new DamageSpecifier(_proto.Index<DamageTypePrototype>("Blunt"), FixedPoint2.New(_random.Next(6, 15))));
            _popup.PopupEntity(Loc.GetString("zlevel-debris-hit"), mob.Owner, mob.Owner, PopupType.MediumCaution);
        }
    }

    private void OnGlassDamage(EntityUid uid, ZOpeningComponent op, DamageChangedEvent args)
    {
        if (op.Kind != ZOpeningKind.Glass || op.Broken || args.Damageable.TotalDamage.Float() < op.GlassHealth) return;
        op.Broken = true;
        Dirty(uid, op);
        var coords = Transform(uid).Coordinates;
        _audio.PlayPvs(new SoundPathSpecifier("/Audio/Effects/Glass/glassbr1.ogg"), coords);
        if (_proto.HasIndex<EntityPrototype>("ShardGlass")) Spawn("ShardGlass", coords);
    }
}
