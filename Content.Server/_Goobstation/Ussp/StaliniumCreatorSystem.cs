using Content.Shared._Goobstation.Ussp;
using Content.Shared.Actions;
using Content.Shared.Chat;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Maps;
using Content.Shared.Physics;
using Content.Shared.Popups;
using Content.Shared.Stacks;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Server._Goobstation.Ussp;

public sealed partial class StaliniumCreatorSystem : EntitySystem
{
    [Dependency] SharedActionsSystem _actions = default!;
    [Dependency] SharedHandsSystem _hands = default!;
    [Dependency] SharedMapSystem _map = default!;
    [Dependency] SharedPopupSystem _popup = default!;
    [Dependency] SharedStackSystem _stack = default!;
    [Dependency] TurfSystem _turf = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<StaliniumCreatorComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<StaliniumCreatorComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<StaliniumCreatorComponent, CreateStaliniumEvent>(OnCreate);
        SubscribeLocalEvent<StaliniumCreatorComponent, RaiseStaliniumWallEvent>(OnWall);
        SubscribeLocalEvent<EntitySpokeEvent>(OnEntitySpoke);
    }

    private void OnMapInit(Entity<StaliniumCreatorComponent> ent, ref MapInitEvent args)
    {
        _actions.AddAction(ent.Owner, ref ent.Comp.CreateActionEntity, ent.Comp.CreateAction);
        _actions.AddAction(ent.Owner, ref ent.Comp.WallActionEntity, ent.Comp.WallAction);
    }

    private void OnShutdown(Entity<StaliniumCreatorComponent> ent, ref ComponentShutdown args)
    {
        _actions.RemoveAction(ent.Owner, ent.Comp.CreateActionEntity);
        _actions.RemoveAction(ent.Owner, ent.Comp.WallActionEntity);
    }

    private void OnCreate(Entity<StaliniumCreatorComponent> ent, ref CreateStaliniumEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;
        GiveSheets(ent, ent.Comp.Amount);
        _popup.PopupEntity(Loc.GetString("ussp-stalinium-created"), ent.Owner, ent.Owner);
    }

    private void OnWall(Entity<StaliniumCreatorComponent> ent, ref RaiseStaliniumWallEvent args)
    {
        if (args.Handled)
            return;

        if (!_turf.TryGetTileRef(args.Target, out var tileRef) || tileRef.Value.Tile.IsEmpty)
        {
            _popup.PopupEntity(Loc.GetString("ussp-wall-no-floor"), ent.Owner, ent.Owner);
            return;
        }

        var tile = tileRef.Value;
        if (!TryComp<MapGridComponent>(tile.GridUid, out var grid))
            return;

        // Клик по своей стене разбирает её.
        foreach (var anchored in _map.GetAnchoredEntities(tile.GridUid, grid, tile.GridIndices))
        {
            if (!HasComp<StaliniumWallComponent>(anchored))
                continue;

            args.Handled = true;
            QueueDel(anchored);
            GiveSheets(ent, ent.Comp.Refund);
            _popup.PopupEntity(Loc.GetString("ussp-wall-removed"), ent.Owner, ent.Owner);
            return;
        }

        // MobMask: нельзя замуровать живого или поставить стену в стену.
        if (_turf.IsTileBlocked(tile, CollisionGroup.MobMask))
        {
            _popup.PopupEntity(Loc.GetString("ussp-wall-blocked"), ent.Owner, ent.Owner);
            return;
        }

        args.Handled = true;
        Spawn(ent.Comp.WallPrototype, _map.GridTileToLocal(tile.GridUid, grid, tile.GridIndices));
    }

    private void OnEntitySpoke(EntitySpokeEvent args)
    {
        var phrase = args.Message.Trim().TrimEnd('.', '!', '?', '…', ',', ';', ':').Trim();
        if (!phrase.Equals("Коммунизм хуйня", StringComparison.OrdinalIgnoreCase))
            return;

        var walls = EntityQueryEnumerator<StaliniumWallComponent>();
        while (walls.MoveNext(out var uid, out _))
            QueueDel(uid);
    }

    private void GiveSheets(Entity<StaliniumCreatorComponent> ent, int amount)
    {
        var sheet = Spawn(ent.Comp.SheetPrototype, Transform(ent).Coordinates);

        if (TryComp<StackComponent>(sheet, out var stack))
            _stack.SetCount(sheet, amount, stack);

        // Если руки заняты, стопка останется под ногами.
        _hands.TryPickupAnyHand(ent.Owner, sheet);
    }
}
