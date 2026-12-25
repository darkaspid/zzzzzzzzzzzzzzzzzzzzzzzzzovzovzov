// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Goobstation.Common.SpaceZone;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Atmos.Components;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.Damage.Components;
using Content.Shared.Mobs.Components;
using Content.Shared.Tag;
using Content.Shared.Construction.Components;
using Content.Shared.Item;
using Content.Shared.Physics;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Random;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Content.Shared.Throwing;

namespace Content.Goobstation.Server.SpaceZone;

/// <summary>
/// Всё, что происходит при разгерме: адиабатический туман, баротравма ушей,
/// эффект домино (стёкла/шкафы/стены -> шрапнель), обратная тяга пожара, взрыв ёмкостей под давлением.
/// Питается событием HighPressureTileEvent из AtmosphereSystem.HighPressureMovements.
/// </summary>
public sealed partial class DecompressionSystem : EntitySystem
{
    [Dependency] private SpaceStatusSystem _status = default!;
    [Dependency] private SpaceZoneSystem _zone = default!;
    [Dependency] private AtmosphereSystem _atmos = default!;
    [Dependency] private FlammableSystem _flammable = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private ThrowingSystem _throwing = default!;
    [Dependency] private TagSystem _tag = default!;
    [Dependency] private IComponentFactory _compFactory = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;

    private readonly Dictionary<(EntityUid, Vector2i), HighPressureTileEvent> _pending = new();
    private readonly HashSet<EntityUid> _set = new();
    private readonly Dictionary<EntityUid, (TimeSpan End, TimeSpan Cooldown)> _backdraft = new();
    private readonly Dictionary<EntityUid, TimeSpan> _roomSweepCooldown = new();
    private readonly Dictionary<EntityUid, HighPressureTileEvent> _sweeps = new();
    private float _acc;

    // ---- настройки ----
    private const float FogMin = 40f;          // перепад для тумана
    private const float DeafMin = 80f;         // перепад для баротравмы ушей
    private const float DominoMin = 90f;       // перепад для разрушений
    private const float WallStripMin = 160f;   // перепад для срыва обшивки со стен
    private const float LooseItemSweepMin = 50f;   // свободные предметы начинают выбрасываться
    private const float AnchoredSweepMin = 140f;   // за этот порог срывает крепления даже тяжёлым объектам
    private const float CriticalSweepMin = 220f;   // критичная разгерма: максимальная сила по всей комнате
    private const float SweepRange = 22f;          // радиус (в тайлах) от пробоя, в котором предметы затягивает
    private const float CriticalSweepRange = 44f;  // то же самое при критичной разгерме
    private const float SweepEdgeFalloff = 0.12f;  // сила на краю радиуса относительно силы у самого пробоя (0..1)
    private const float SweepOvershoot = 10f;      // на сколько тайлов предмет пролетает ДАЛЬШЕ пробоя (чтобы реально вылетел наружу)
    private const float SweepMaxSpeed = 260f;      // потолок скорости выброса
    private static readonly ProtoId<TagPrototype>[] FragileTags = { "Window" };
    private static readonly string[] WallPrototypes = { "WallSolid" };
    private const string GirderProto = "Girder";
    private const string ShardProto = "ShardGlass";
    private static readonly string[] UnbolterComponents = { "EntityStorage" };      // шкафы срывает с креплений
    private static readonly string[] RuptureComponents = { "GasTank", "IVDrip", "FireExtinguisher" };
    private static readonly ProtoId<TagPrototype>[] RuptureTags = { "Bottle" };
    private static readonly string[] PermanentStructureKeywords =
    {
        "Wall",
        "Girder",
        "Window",
        "Grille",
        "Airlock",
        "Door",
        "Cable",
        "Wire",
        "Pipe",
        "Conduit",
        "Lattice",
        "Catwalk",
    };

    public override void Initialize()
    {
        SubscribeLocalEvent<HighPressureTileEvent>(OnTile);
    }

    private void OnTile(ref HighPressureTileEvent ev)
    {
        var key = (ev.Grid, ev.Indices);
        if (!_pending.TryGetValue(key, out var old) || old.Difference < ev.Difference)
            _pending[key] = ev;
    }

    private static Vector2i DirVec(AtmosDirection d)
    {
        if (d.HasFlag(AtmosDirection.North)) return new Vector2i(0, 1);
        if (d.HasFlag(AtmosDirection.South)) return new Vector2i(0, -1);
        if (d.HasFlag(AtmosDirection.East)) return new Vector2i(1, 0);
        if (d.HasFlag(AtmosDirection.West)) return new Vector2i(-1, 0);
        return Vector2i.Zero;
    }

    public override void Update(float frameTime)
    {
        _acc += frameTime;
        if (_acc < 0.25f)
            return;
        _acc = 0f;

        if (_pending.Count == 0)
            return;

        var now = _timing.CurTime;
        _sweeps.Clear();
        foreach (var ev in _pending.Values)
        {
            if (!TryComp<MapGridComponent>(ev.Grid, out var grid))
                continue;

            ProcessTile(ev, grid, now);

            // Выброс предметов считаем один раз на грид и по самому сильному пробою,
            // а не по первому попавшемуся тайлу (раньше второй пробой глох из-за кулдауна).
            if (ev.ToSpace && ev.Difference >= LooseItemSweepMin
                && (!_sweeps.TryGetValue(ev.Grid, out var best) || best.Difference < ev.Difference))
            {
                _sweeps[ev.Grid] = ev;
            }
        }

        foreach (var (gridUid, sweepEv) in _sweeps)
        {
            if (TryComp<MapGridComponent>(gridUid, out var sweepGrid))
                SweepRoom(sweepEv, sweepGrid, now);
        }

        _sweeps.Clear();
        _pending.Clear();
    }

    private void ProcessTile(HighPressureTileEvent ev, MapGridComponent grid, TimeSpan now)
    {
        _set.Clear();
        _lookup.GetLocalEntitiesIntersecting(ev.Grid, ev.Indices, _set, 0f);
        var coords = _map.GridTileToLocal(ev.Grid, grid, ev.Indices);
        var dir = DirVec(ev.Direction);
        var tilePressure = _atmos.GetTileMixture(ev.Grid, null, ev.Indices)?.Pressure ?? 0f;

        var ents = new List<EntityUid>(_set);
        foreach (var uid in ents)
        {
            if (TerminatingOrDeleted(uid))
                continue;

            // --- туман и барабанные перепонки ---
            if (HasComp<SpaceStatusComponent>(uid))
            {
                if (ev.Difference >= FogMin)
                    _status.ApplyFog(uid, 7f);
                if (ev.Difference >= DeafMin)
                    _status.ApplyDeafness(uid, Math.Clamp(ev.Difference / 4f, 10f, 60f));
                continue;
            }

            // --- эффект домино ---
            if (ev.Difference >= DominoMin)
                TryDomino(uid, ev, coords, dir);

            // --- взрыв ёмкостей под давлением (комната уже почти вакуум) ---
            if (tilePressure < 25f && ev.Difference >= FogMin && _random.Prob(0.35f) && IsPressurised(uid))
                Rupture(uid, coords);
        }

        if (ev.Difference >= DominoMin)
            ShrapnelLine(ev, dir);

        if (ev.Fire)
            Backdraft(ev, grid, dir, now);
    }

    /// <summary>
    /// Разгерма затягивает предметы к пробою. Свободные предметы и мобы летят к дыре и дальше наружу,
    /// сила падает с расстоянием, стены на пути блокируют поток, а при сильном перепаде
    /// открепляемые объекты срываются с креплений.
    /// </summary>
    private void SweepRoom(HighPressureTileEvent ev, MapGridComponent grid, TimeSpan now)
    {
        if (_roomSweepCooldown.TryGetValue(ev.Grid, out var until) && now < until)
            return;

        var critical = ev.Difference >= CriticalSweepMin;
        _roomSweepCooldown[ev.Grid] = now + TimeSpan.FromSeconds(critical ? 1f : 2f);

        var breachCoords = _map.GridTileToLocal(ev.Grid, grid, ev.Indices);
        var breachMap = breachCoords.ToMap(EntityManager, _transform);
        var range = critical ? CriticalSweepRange : SweepRange;
        var baseStrength = critical
            ? 320f
            : Math.Clamp(ev.Difference * 2.5f, 80f, 220f);

        // Берём только то, что рядом с пробоем, а не перебираем все сущности мира.
        var nearby = _lookup.GetEntitiesInRange(breachCoords, range);

        foreach (var uid in nearby)
        {
            // ВАЖНО: у самого грида GridUid == он сам, поэтому проверка по GridUid раньше пропускала
            // сам грид станции и его выбрасывало в космос. Берём только прямых детей грида
            // (это же отсекает предметы в контейнерах, руках и шкафах).
            if (uid == ev.Grid || TerminatingOrDeleted(uid))
                continue;

            var xform = Transform(uid);
            if (xform.ParentUid != ev.Grid)
                continue;

            var meta = MetaData(uid);
            if (meta.EntityPrototype == null)
                continue;

            // ни грид, ни карту трогать нельзя
            if (HasComp<MapGridComponent>(uid) || HasComp<MapComponent>(uid))
                continue;

            // Магнитные ботинки, иммунитет к давлению и т.п.: уважаем флаг компонента.
            if (TryComp<MovedByPressureComponent>(uid, out var movedByPressure) && !movedByPressure.Enabled)
                continue;

            var isLooseItem = HasComp<ItemComponent>(uid);
            var isMob = HasComp<MobStateComponent>(uid);
            var isAnchoredObject = IsToolUnanchorable(uid);
            var isPhysicsObject = TryComp<PhysicsComponent>(uid, out var physics);

            if (!isLooseItem && !isMob && !isAnchoredObject && !isPhysicsObject)
                continue;

            // Стены, тайловые структуры и прочие постоянные конструкции
            // не являются предметами и не должны превращаться в летящие мешки мусора.
            if (!isLooseItem && !isMob && !isAnchoredObject)
            {
                var prototypeId = meta.EntityPrototype.ID;
                if (IsPermanentStructurePrototype(prototypeId))
                    continue;
            }

            // Закреплённые объекты: срываем только то, что реально откручивается ключом и только
            // при сильном перепаде. Всё остальное закреплённое (стены, конструкции, машины без Anchorable)
            // остаётся на месте.
            var wasAnchored = xform.Anchored;
            if (wasAnchored)
            {
                if (!isAnchoredObject || ev.Difference < AnchoredSweepMin)
                    continue;
            }

            if (!TryComp<PhysicsComponent>(uid, out physics))
                continue;

            // Тянем к пробою, а не в одну и ту же сторону для всех.
            var entityPos = _transform.GetWorldPosition(xform);
            var toBreach = breachMap.Position - entityPos;
            var dist = MathF.Sqrt(toBreach.LengthSquared());
            if (dist > range)
                continue;

            // Поток не идёт сквозь стены: предметы в соседних отсеках не должны лететь через переборки.
            if (!HasClearPath(breachMap, entityPos, uid))
                continue;

            // Срываем с креплений только после всех проверок, чтобы не откручивать то, что всё равно не полетит.
            if (wasAnchored)
            {
                _transform.Unanchor(uid, xform);
                EnsureComp<MovedByPressureComponent>(uid);

                if (xform.Anchored)
                    continue;
            }

            // Статичные тела (не динамические) бросать нельзя.
            if (physics.BodyType == Robust.Shared.Physics.BodyType.Static)
                continue;

            var flow = dist < 0.5f
                ? ev.Direction.ToAngle().ToWorldVec()
                : toBreach / dist;
            if (flow.LengthSquared() < 0.01f)
                continue;

            // Чем ближе к пробою, тем сильнее тянет. На краю радиуса остаётся SweepEdgeFalloff от силы.
            var t = Math.Clamp(dist / range, 0f, 1f);
            var falloff = 1f - (1f - SweepEdgeFalloff) * t;

            // Небольшая вариативность сохраняет хаотичный характер потока;
            // тяжёлые предметы летят медленнее.
            var massScale = Math.Clamp(physics.Mass, 1f, 80f);
            var randomScale = _random.NextFloat(0.75f, 1.25f);
            var strength = baseStrength * falloff * randomScale / MathF.Sqrt(massScale);
            strength = Math.Clamp(strength, 4f, SweepMaxSpeed);

            // Дистанция броска = путь до пробоя + запас, чтобы предмет пролетел сквозь дыру наружу,
            // а не упал ровно на полпути (или не улетел на полкарты, если стоял рядом с дырой).
            var throwDistance = dist + SweepOvershoot;

            _physics.SetBodyStatus(uid, physics, BodyStatus.OnGround);
            _throwing.TryThrow(
                uid,
                flow * throwDistance,
                strength,
                predicted: false);
        }
    }

    /// <summary>
    /// Есть ли между точкой пробоя и сущностью непроходимая преграда (стена, окно, закрытый шлюз).
    /// </summary>
    private bool HasClearPath(MapCoordinates breach, Vector2 entityPos, EntityUid ignore)
    {
        var delta = entityPos - breach.Position;
        var length = MathF.Sqrt(delta.LengthSquared());

        // рядом с самим пробоем проверять нечего
        if (length < 1.5f)
            return true;

        // луч идёт от предмета к пробою; последние ~0.75 тайла (сам тайл дыры) не проверяем
        var ray = new CollisionRay(entityPos, -delta / length, (int) CollisionGroup.Impassable);
        foreach (var _ in _physics.IntersectRay(breach.MapId, ray, length - 0.75f, ignore, returnOnFirstHit: true))
        {
            return false;
        }

        return true;
    }

    private void TryDomino(EntityUid uid, HighPressureTileEvent ev, EntityCoordinates coords, Vector2i dir)
    {
        var chance = Math.Min(0.35f, ev.Difference / 600f);

        if (_tag.HasAnyTag(uid, FragileTags) && _random.Prob(chance))
        {
            // внутренние стеклянные перегородки: вылетают осколками в сторону дыры
            var pos = Transform(uid).Coordinates;
            QueueDel(uid);
            for (var i = 0; i < 2; i++)
                Fling(Spawn(ShardProto, pos), ev);
            return;
        }

        var protoId = MetaData(uid).EntityPrototype?.ID;
        if (protoId != null && ev.Difference >= WallStripMin && Array.IndexOf(WallPrototypes, protoId) >= 0 && _random.Prob(chance / 4f))
        {
            // стена теряет обшивку -> каркас
            var pos = Transform(uid).Coordinates;
            QueueDel(uid);
            Spawn(GirderProto, pos);
            return;
        }

        if (Transform(uid).Anchored && IsToolUnanchorable(uid) && HasAnyComp(uid, UnbolterComponents) && _random.Prob(chance))
        {
            // шкаф срывает с креплений и несёт к дыре
            _transform.Unanchor(uid);
            EnsureComp<MovedByPressureComponent>(uid);
        }
    }

    private bool IsToolUnanchorable(EntityUid uid)
    {
        if (!TryComp<AnchorableComponent>(uid, out var anchorable))
            return false;
        if ((anchorable.Flags & AnchorableFlags.Unanchorable) == 0)
            return false;
        if (anchorable.Tool != "Anchoring")
            return false;

        var prototypeId = MetaData(uid).EntityPrototype?.ID;
        return prototypeId == null || !IsPermanentStructurePrototype(prototypeId);
    }

    private static bool IsPermanentStructurePrototype(string prototypeId)
    {
        foreach (var keyword in PermanentStructureKeywords)
        {
            if (prototypeId.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private bool HasAnyComp(EntityUid uid, string[] names)
    {
        foreach (var name in names)
        {
            if (_compFactory.TryGetRegistration(name, out var reg, true) && HasComp(uid, reg.Type))
                return true;
        }
        return false;
    }

    private bool IsPressurised(EntityUid uid) => HasAnyComp(uid, RuptureComponents) || _tag.HasAnyTag(uid, RuptureTags);

    private void Fling(EntityUid uid, HighPressureTileEvent ev)
    {
        var vec = ev.Direction.ToAngle().ToWorldVec() + _random.NextVector2(0.4f);
        _throwing.TryThrow(uid, vec.Normalized() * 9f, 14f, predicted: false);
    }

    /// <summary>Облако шрапнели: все, кто на линии потока (до 5 тайлов к пробою), получают осколочные раны.</summary>
    private void ShrapnelLine(HighPressureTileEvent ev, Vector2i dir)
    {
        if (dir == Vector2i.Zero || !_random.Prob(0.5f))
            return;

        var set = new HashSet<EntityUid>();
        for (var step = 0; step <= 5; step++)
        {
            set.Clear();
            _lookup.GetLocalEntitiesIntersecting(ev.Grid, ev.Indices + dir * step, set, 0f);
            foreach (var mob in set)
            {
                if (HasComp<MobStateComponent>(mob))
                    _zone.Hurt(mob, "Slash", _random.NextFloat(4f, 10f) * Math.Min(2f, ev.Difference / 100f));
            }
        }
    }

    /// <summary>Обратная тяга: первые секунды после разгерма огонь раздувает в газовый факел к пробою.</summary>
    private void Backdraft(HighPressureTileEvent ev, MapGridComponent grid, Vector2i dir, TimeSpan now)
    {
        if (dir == Vector2i.Zero)
            return;

        _backdraft.TryGetValue(ev.Grid, out var state);
        if (now >= state.Cooldown)
        {
            state = (now + TimeSpan.FromSeconds(3), now + TimeSpan.FromSeconds(28));
            _backdraft[ev.Grid] = state;
        }
        if (now > state.End)
            return; // потухло от нехватки кислорода

        var set = new HashSet<EntityUid>();
        for (var step = 0; step <= 6; step++)
        {
            var tile = ev.Indices + dir * step;
            set.Clear();
            _lookup.GetLocalEntitiesIntersecting(ev.Grid, tile, set, 0f);
            foreach (var mob in set)
            {
                if (!HasComp<MobStateComponent>(mob) || !TryComp<FlammableComponent>(mob, out var flam))
                    continue;
                _flammable.AdjustFireStacks(mob, 2f, flam);
                _flammable.Ignite(mob, mob, flam);
                _zone.Hurt(mob, "Heat", 3f);
            }
            // огненный факел поддерживает сам себя на пути потока
            _atmos.HotspotExpose(ev.Grid, tile, 1500f, 400f, null, true);
        }
    }

    private void Rupture(EntityUid uid, EntityCoordinates coords)
    {
        var pos = Transform(uid).Coordinates;
        var glass = _tag.HasAnyTag(uid, RuptureTags);
        QueueDel(uid);
        if (glass)
            Spawn(ShardProto, pos);

        foreach (var mob in _lookup.GetEntitiesInRange<MobStateComponent>(pos, 1.5f))
            _zone.Hurt(mob, "Piercing", glass ? 6f : 14f);
    }
}
