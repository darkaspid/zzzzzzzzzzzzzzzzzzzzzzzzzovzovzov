using System.Numerics;
using Content.Shared._Goob.RailPlatform;
using Content.Shared.Projectiles;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Events;
using Robust.Shared.Timing;

namespace Content.Server._Goob.RailPlatform;

/// <summary>
/// «Посадка/высадка» платформы: сущности внутри неё перепарентиваются на грид платформы
/// (как этажи в ZLevels) и едут вместе с ней, высаживаются через двери наружу.
/// Части платформы твёрды только для своих — для внешних это призраки (PreventCollideEvent),
/// поэтому постройки не толкают и не трясут рельсовый/станционный грид.
/// </summary>
public sealed partial class GoobRailPlatformBoardingSystem : EntitySystem
{
    [Dependency] SharedTransformSystem _xform = default!;
    [Dependency] SharedMapSystem _map = default!;
    [Dependency] EntityLookupSystem _lookup = default!;
    [Dependency] IGameTiming _timing = default!;

    private TimeSpan _nextScan = TimeSpan.Zero;
    private readonly HashSet<EntityUid> _nearby = [];

    // двери в локальных координатах грида платформы: центр тайла + направление «наружу»
    private static readonly (Vector2 Pos, Vector2 Out)[] Doors =
    {
        (new Vector2(5.5f, 0.5f), new Vector2(0f, -1f)),   // AirlockShuttle (6;1)
        (new Vector2(11.5f, 0.5f), new Vector2(0f, -1f)),  // AirlockShuttle (12;1)
        (new Vector2(15.5f, 0.5f), new Vector2(0f, -1f)),  // AirlockShuttle (16;1)
        (new Vector2(11.5f, 8.5f), new Vector2(0f, 1f)),   // BlastDoor (12;9)
        (new Vector2(12.5f, 8.5f), new Vector2(0f, 1f)),   // BlastDoor (13;9)
        (new Vector2(13.5f, 8.5f), new Vector2(0f, 1f)),   // BlastDoor (14;9)
    };

    public override void Initialize()
    {
        SubscribeLocalEvent<GoobRailPlatformPartComponent, PreventCollideEvent>(OnPartPreventCollide);
        SubscribeLocalEvent<GoobRailPlatformComponent, PreventCollideEvent>(OnGridPreventCollide);
        SubscribeLocalEvent<GoobRailPlatformComponent, EntityTerminatingEvent>(OnPlatformTerminating);
    }

    /// <summary>
    /// Часть платформы твёрдая только для сущностей на её гриде. Для внешних — призрак,
    /// иначе её фикстуры толкают сущности рельсового/станционного грида.
    /// </summary>
    private void OnPartPreventCollide(Entity<GoobRailPlatformPartComponent> ent, ref PreventCollideEvent args)
    {
        var ourGrid = Transform(ent).GridUid;
        if (ourGrid == null)
            return;

        if (!TryComp<TransformComponent>(args.OtherEntity, out var otherXf) || otherXf.GridUid == ourGrid)
            return;

        // снаряды не фазят сквозь постройки — иначе можно стрелять сквозь стены платформы
        if (HasComp<ProjectileComponent>(args.OtherEntity))
            return;

        args.Cancelled = true;
    }

    /// <summary>
    /// Тайлы платформы твёрдые только для сущностей на её гриде. Для внешних грид —
    /// «призрак»: его фикстуры полностью пересекаются с рельсовым/станционным гридом,
    /// иначе контактные пары генерируются с обоими и конфликтуют.
    /// </summary>
    private void OnGridPreventCollide(Entity<GoobRailPlatformComponent> ent, ref PreventCollideEvent args)
    {
        if (!TryComp<TransformComponent>(args.OtherEntity, out var otherXf) || otherXf.GridUid == ent.Owner)
            return;

        // снаряды не фазят сквозь палубу — иначе можно стрелять сквозь пол платформы
        if (HasComp<ProjectileComponent>(args.OtherEntity))
            return;

        args.Cancelled = true;
    }

    /// <summary>При удалении платформы высаживаем пассажиров на рельсовый грид.</summary>
    private void OnPlatformTerminating(Entity<GoobRailPlatformComponent> ent, ref EntityTerminatingEvent args)
    {
        if (ent.Comp.RailGrid is not { } rail || !Exists(rail))
            return;

        var invRail = _xform.GetInvWorldMatrix(rail);
        var moved = new List<EntityUid>();
        var query = EntityQueryEnumerator<TransformComponent>();
        while (query.MoveNext(out var e, out var xf))
        {
            if (e == ent.Owner || xf.GridUid != ent.Owner || xf.Anchored || HasComp<MapGridComponent>(e))
                continue;

            moved.Add(e);
        }

        foreach (var e in moved)
        {
            var xf = Transform(e);
            var local = Vector2.Transform(_xform.GetWorldPosition(xf), invRail);
            _xform.SetCoordinates(e, xf, new EntityCoordinates(rail, local));
        }
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (_timing.CurTime < _nextScan)
            return;

        _nextScan = _timing.CurTime + TimeSpan.FromMilliseconds(200);

        var query = EntityQueryEnumerator<GoobRailPlatformComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var plat, out var xform))
            Scan(uid, plat, xform);
    }

    private void Scan(EntityUid uid, GoobRailPlatformComponent plat, TransformComponent pxform)
    {
        var inv = _xform.GetInvWorldMatrix(uid);
        var world = _xform.GetWorldMatrix(uid);

        // мировый AABB платформы для поиска кандидатов
        var min = new Vector2(float.MaxValue);
        var max = new Vector2(float.MinValue);
        foreach (var c in new[] { new Vector2(0f, 0f), new Vector2(27f, 0f), new Vector2(27f, 9f), new Vector2(0f, 9f) })
        {
            var w = Vector2.Transform(c, world);
            min = Vector2.Min(min, w);
            max = Vector2.Max(max, w);
        }

        _nearby.Clear();
        _lookup.GetEntitiesIntersecting(pxform.MapID, new Box2(min, max).Enlarged(0.5f), _nearby);

        foreach (var e in _nearby)
        {
            if (e == uid || !TryComp<TransformComponent>(e, out var xf) || xf.Anchored || HasComp<MapGridComponent>(e)
                || HasComp<Content.Shared.Ghost.GhostComponent>(e))
                continue;

            // только «рыхлые» сущности прямо на гриде: не в контейнерах, не на мебели, не пристёгнутые
            var grid = xf.GridUid;
            if (grid == null || xf.ParentUid != grid)
                continue;

            var worldPos = _xform.GetWorldPosition(xf);
            var local = Vector2.Transform(worldPos, inv);

            if (grid == uid)
            {
                TryAlight(e, xf, uid, plat, world, local);
                continue;
            }

            TryBoard(e, xf, uid, plat, local);
        }
    }

    /// <summary>Сущность снаружи в тамбуре -> на грид платформы (мировая позиция сохраняется).</summary>
    private void TryBoard(EntityUid e, TransformComponent xf, EntityUid platform, GoobRailPlatformComponent plat, Vector2 local)
    {
        foreach (var (pos, outward) in Doors)
        {
            // салонная сторона створа; между зонами посадки (< -0.15) и высадки (> 0.2) зазор-гистерезис
            var dx = MathF.Abs(local.X - pos.X);
            var outDist = Vector2.Dot(local - pos, outward);
            if (dx < 0.65f && outDist is < -0.15f and > -1.6f)
            {
                _xform.SetCoordinates(e, xf, new EntityCoordinates(platform, local));
                return;
            }
        }
    }

    /// <summary>Пассажир в тамбуре -> на ближайший грид с полом снаружи двери.</summary>
    private void TryAlight(EntityUid e, TransformComponent xf, EntityUid platform, GoobRailPlatformComponent plat, Matrix3x2 world, Vector2 local)
    {
        foreach (var (pos, outward) in Doors)
        {
            // прошёл внешнюю половину створа двери -> покидает платформу
            var dx = MathF.Abs(local.X - pos.X);
            var outDist = Vector2.Dot(local - pos, outward);
            if (dx >= 0.65f || outDist is < 0.2f or > 1.2f)
                continue;

            var exitLocal = pos + outward * 1.4f;
            var exitWorld = Vector2.Transform(exitLocal, world);
            if (TryFindExitGrid(platform, xf.MapID, exitWorld, out var exitGrid, out var exitGridLocal))
                _xform.SetCoordinates(e, xf, new EntityCoordinates(exitGrid, exitGridLocal));
            else
                _xform.SetCoordinates(e, xf, new EntityCoordinates(_map.GetMapOrInvalid(xf.MapID), exitWorld));

            return;
        }
    }

    /// <summary>Ищет на карте грид с непустым тайлом в точке выхода из двери.</summary>
    private bool TryFindExitGrid(EntityUid platform, MapId mapId, Vector2 worldPos, out EntityUid grid, out Vector2 local)
    {
        var query = EntityQueryEnumerator<MapGridComponent, TransformComponent>();
        while (query.MoveNext(out var g, out var gridComp, out var gx))
        {
            if (g == platform || gx.MapID != mapId)
                continue;

            var localPos = Vector2.Transform(worldPos, _xform.GetInvWorldMatrix(g));
            var tile = new Vector2i((int)MathF.Floor(localPos.X), (int)MathF.Floor(localPos.Y));
            if (_map.GetTileRef(g, gridComp, tile).Tile.IsEmpty)
                continue;

            grid = g;
            local = localPos;
            return true;
        }

        grid = default;
        local = default;
        return false;
    }
}
