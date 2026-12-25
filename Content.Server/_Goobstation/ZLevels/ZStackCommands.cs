using System.Linq;
using System.Numerics;
using Content.Server.Administration;
using Content.Server.Atmos.Components;
using Content.Shared._Goobstation.ZLevels;
using Content.Shared.Administration;
using Content.Shared.Atmos.Components;
using Content.Shared.Gravity;
using Content.Shared.Maps;
using Robust.Shared.Console;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Random;

namespace Content.Server._Goobstation.ZLevels;

[AdminCommand(AdminFlags.Mapping)]
public sealed partial class ZStackAddCommand : IConsoleCommand
{
    [Dependency] IEntityManager _ent = default!;
    [Dependency] ITileDefinitionManager _tileDefs = default!;
    [Dependency] IRobustRandom _random = default!;

    public string Command => "zstack_add";
    public string Description => "Create an empty level above/below a grid on the SAME map (stacked grids, own atmos+gravity).";
    public string Help => "zstack_add [gridNetId] [up|down] [copyfloor] — без gridNetId берёт сетку, на которой ты стоишь";

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        EntityUid? srcN = null;
        if (args.Length > 0 && NetEntity.TryParse(args[0], out var net))
            _ent.TryGetEntity(net, out srcN);
        else if (shell.Player?.AttachedEntity is { } me)
        {
            var g = _ent.GetComponent<TransformComponent>(me).GridUid;
            if (g != null) srcN = g;
        }
        if (srcN == null || !_ent.HasComponent<MapGridComponent>(srcN.Value))
        {
            shell.WriteError(Help);
            return;
        }

        var src = srcN.Value;
        var up = !args.Contains("down");
        var z = _ent.System<ZLevelSystem>();
        var xf = _ent.System<SharedTransformSystem>();
        var map = _ent.System<SharedMapSystem>();

        var end = src;
        while ((up ? z.Above(end) : z.Below(end)) is { } next) end = next;

        var mapId = _ent.GetComponent<TransformComponent>(end).MapID;
        var grid = map.CreateGridEntity(mapId);
        xf.SetWorldPosition(grid.Owner, xf.GetWorldPosition(end) + (up ? ZConfig.LevelStride : -ZConfig.LevelStride));

        var grav = _ent.EnsureComponent<GravityComponent>(grid.Owner);
        grav.Enabled = true;
        _ent.Dirty(grid.Owner, grav);
        _ent.EnsureComponent<GridAtmosphereComponent>(grid.Owner);
        _ent.EnsureComponent<GasTileOverlayComponent>(grid.Owner);

        if (args.Contains("copyfloor") && _ent.TryGetComponent(end, out MapGridComponent? srcGrid))
        {
            var tiles = new List<(Vector2i, Tile)>();
            var breaches = new List<Vector2i>();
            var plating = _tileDefs.TryGetDefinition("Plating", out var pd) ? pd : null;
            foreach (var t in map.GetAllTiles(end, srcGrid))
            {
                var idx = t.GridIndices;
                if (t.Tile.IsEmpty) continue;
                if (_tileDefs.TryGetDefinition(t.Tile.TypeId, out var td) && td is ContentTileDefinition ctd)
                {
                    if (ctd.ID.Contains("Lattice")) { tiles.Add((idx, t.Tile)); continue; }
                    if (IsSurfaceTile(ctd))
                    {
                        tiles.Add((idx, Tile.Empty));
                        breaches.Add(idx);
                        continue;
                    }
                }
                tiles.Add((idx, plating != null ? _tileDefs.GetVariantTile(plating, _random) : t.Tile));
            }
            map.SetTiles(grid.Owner, grid.Comp, tiles);
            foreach (var idx in breaches)
                _ent.SpawnEntity("ZHoleAuto", map.GridTileToLocal(grid.Owner, grid.Comp, idx));
        }

        if (up) z.Link(end, grid.Owner); else z.Link(grid.Owner, end);
        shell.WriteLine($"New level grid: {_ent.GetNetEntity(grid.Owner)} (level {z.Level(grid.Owner)}). Use zstack_go to travel.");
    }

    /// <summary>
    /// Тайлы поверхности планет и astro-варианты: на копии этажа не переносим —
    /// вместо них пустой тайл + ZHoleAuto (можно упасть/посмотреть вниз).
    /// </summary>
    private static bool IsSurfaceTile(ContentTileDefinition ctd)
    {
        if (ctd.MapAtmosphere || (ctd.Weather && ctd.Indestructible))
            return true;
        var id = ctd.ID;
        return id == "FloorLowDesert" // в planet.yml без parent — флаги не наследует
            || id.Contains("AstroGrass")
            || id is "FloorAstroIce" or "FloorAstroSnow";
    }
}

[AdminCommand(AdminFlags.Mapping)]
public sealed partial class ZStackLinkCommand : IConsoleCommand
{
    [Dependency] IEntityManager _ent = default!;
    public string Command => "zstack_link";
    public string Description => "Link two existing grids as lower/upper levels.";
    public string Help => "zstack_link <lowerGridNetId> <upperGridNetId>";

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length < 2 || !NetEntity.TryParse(args[0], out var a) || !NetEntity.TryParse(args[1], out var b)
            || !_ent.TryGetEntity(a, out var lo) || !_ent.TryGetEntity(b, out var up))
        {
            shell.WriteError(Help);
            return;
        }
        _ent.System<ZLevelSystem>().Link(lo.Value, up.Value);
        shell.WriteLine("Linked.");
    }
}

[AdminCommand(AdminFlags.Mapping)]
public sealed partial class ZStackInfoCommand : IConsoleCommand
{
    [Dependency] IEntityManager _ent = default!;
    public string Command => "zstack_info";
    public string Description => "Show the level stack of a grid.";
    public string Help => "zstack_info <gridNetId>";

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length < 1 || !NetEntity.TryParse(args[0], out var n) || !_ent.TryGetEntity(n, out var g))
        {
            shell.WriteError(Help);
            return;
        }
        var z = _ent.System<ZLevelSystem>();
        foreach (var l in z.Chain(g.Value)) shell.WriteLine($"level {z.Level(l)}: {_ent.GetNetEntity(l)}");
    }
}

[AdminCommand(AdminFlags.Mapping)]
public sealed partial class ZStackGoCommand : IConsoleCommand
{
    [Dependency] IEntityManager _ent = default!;
    public string Command => "zstack_go";
    public string Description => "Move your entity one level up/down (same XY).";
    public string Help => "zstack_go <up|down>";

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (shell.Player?.AttachedEntity is not { } me || args.Length < 1) { shell.WriteError(Help); return; }
        var xf = _ent.System<SharedTransformSystem>();
        var z = _ent.System<ZLevelSystem>();
        var form = _ent.GetComponent<TransformComponent>(me);
        if (form.GridUid is not { } g) { shell.WriteError("Not on a grid."); return; }
        var to = args[0] == "down" ? z.Below(g) : z.Above(g);
        if (to == null) { shell.WriteError("No such level."); shell.WriteLine($"grid={_ent.GetNetEntity(g)} level={z.Level(g)}"); return; }
        var before = xf.GetWorldPosition(form);
        var dest = z.Mirror(g, to.Value, before);
        shell.WriteLine($"grid={_ent.GetNetEntity(g)}(lvl {z.Level(g)}) -> {_ent.GetNetEntity(to.Value)}(lvl {z.Level(to.Value)}) pos {before} -> {_xformWorld(xf, dest)}");
        xf.SetCoordinates(me, dest);
        shell.WriteLine($"now at {_xformWorld(xf, _ent.GetComponent<TransformComponent>(me).Coordinates)}");
    }

    private Vector2 _xformWorld(SharedTransformSystem xf, EntityCoordinates c)
        => xf.ToMapCoordinates(c).Position;
}

[AdminCommand(AdminFlags.Fun)]
public sealed partial class ZFallCheckCommand : IConsoleCommand
{
    [Dependency] IEntityManager _ent = default!;
    public string Command => "zfall_check";
    public string Description => "Explain why your entity won't fall through a breach.";
    public string Help => "zfall_check";

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (shell.Player?.AttachedEntity is not { } me) { shell.WriteError(Help); return; }
        var why = _ent.System<ZFallSystem>().Explain(me);
        var xf = _ent.GetComponent<TransformComponent>(me);
        if (xf.GridUid is { } g)
        {
            var z = _ent.System<ZLevelSystem>();
            shell.WriteLine($"grid={_ent.GetNetEntity(g)} level={z.Level(g)} chain=[{string.Join(", ", z.Chain(g).Select(l => $"{_ent.GetNetEntity(l)}:L{z.Level(l)}"))}]");
        }
        shell.WriteLine(why == null ? "OK: will fall" : $"blocked: {why}");
    }
}

[AdminCommand(AdminFlags.Fun)]
public sealed partial class ZFloorBreachCommand : IConsoleCommand
{
    [Dependency] IEntityManager _ent = default!;
    public string Command => "zfloor_breach";
    public string Description => "Remove floor tiles in a radius (everything on them falls).";
    public string Help => "zfloor_breach <gridNetId> <tileX> <tileY> [radius]";

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length < 3 || !NetEntity.TryParse(args[0], out var n) || !_ent.TryGetEntity(n, out var g)
            || !int.TryParse(args[1], out var x) || !int.TryParse(args[2], out var y)
            || !_ent.TryGetComponent(g.Value, out MapGridComponent? grid))
        {
            shell.WriteError(Help);
            return;
        }
        var r = args.Length > 3 && int.TryParse(args[3], out var rr) ? rr : 1;
        var tiles = new List<(Vector2i, Tile)>();
        for (var dx = -r; dx <= r; dx++)
        for (var dy = -r; dy <= r; dy++)
            if (dx * dx + dy * dy <= r * r) tiles.Add((new Vector2i(x + dx, y + dy), Tile.Empty));
        _ent.System<SharedMapSystem>().SetTiles(g.Value, grid, tiles);
    }
}

[AdminCommand(AdminFlags.Mapping)]
public sealed partial class ZStackRemoveCommand : IConsoleCommand
{
    [Dependency] IEntityManager _ent = default!;

    public string Command => "zstack_remove";
    public string Description => "Remove a level grid: unlinks its neighbors and moves its contents to the level below (or above).";
    public string Help => "zstack_remove [gridNetId] — без gridNetId берёт сетку, на которой ты стоишь";

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        EntityUid? srcN = null;
        if (args.Length > 0 && NetEntity.TryParse(args[0], out var net))
            _ent.TryGetEntity(net, out srcN);
        else if (shell.Player?.AttachedEntity is { } me)
        {
            var g = _ent.GetComponent<TransformComponent>(me).GridUid;
            if (g != null) srcN = g;
        }
        if (srcN == null || !_ent.HasComponent<MapGridComponent>(srcN.Value))
        {
            shell.WriteError(Help);
            return;
        }

        var grid = srcN.Value;
        var z = _ent.System<ZLevelSystem>();
        var xf = _ent.System<SharedTransformSystem>();

        // 1) разорвать связи с соседями (стек разъединяется, а не сшивается)
        EntityUid? below = null, above = null;
        if (_ent.TryGetComponent(grid, out ZLevelGridComponent? gc))
        {
            below = gc.Below;
            above = gc.Above;
            if (above is { } a && _ent.TryGetComponent(a, out ZLevelGridComponent? ac) && ac.Below == grid)
            {
                ac.Below = null;
                _ent.Dirty(a, ac);
            }
            if (below is { } b && _ent.TryGetComponent(b, out ZLevelGridComponent? bc) && bc.Above == grid)
            {
                bc.Above = null;
                _ent.Dirty(b, bc);
            }
        }
        var dest = below ?? above;

        // 2) прямые дети сетки (всё, что стоит/привязано к её тайлам) переносим на соседний этаж
        //    в тех же локальных координатах; их потомки (контейнеры и т.п.) следуют сами.
        //    Проёмы и их слепки удаляем — они принадлежат удаляемому этажу.
        var moved = 0;
        var doomed = new List<EntityUid>();
        var movers = new List<(EntityUid Uid, EntityCoordinates Coords)>();
        foreach (var uid in _ent.GetEntities())
        {
            if (uid == grid || !_ent.TryGetComponent(uid, out TransformComponent? t) || t.ParentUid != grid)
                continue;
            if (_ent.HasComponent<ZOpeningComponent>(uid) || _ent.HasComponent<ZOpeningViewComponent>(uid))
            {
                doomed.Add(uid);
                continue;
            }
            var world = xf.GetWorldPosition(uid);
            EntityCoordinates coords;
            if (dest is { } d)
                coords = z.Mirror(grid, d, world);
            else
                coords = xf.ToCoordinates(new MapCoordinates(world, t.MapID));
            movers.Add((uid, coords));
        }
        foreach (var (uid, coords) in movers)
        {
            xf.SetCoordinates(uid, coords);
            moved++;
        }
        foreach (var uid in doomed) _ent.QueueDeleteEntity(uid);

        // 3) сама сетка
        _ent.QueueDeleteEntity(grid);
        shell.WriteLine($"Removed level grid {_ent.GetNetEntity(grid)} (level {z.Level(grid)}): moved {moved} entities, deleted {doomed.Count} openings, neighbors unlinked.");
    }
}
