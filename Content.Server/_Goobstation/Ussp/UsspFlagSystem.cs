using Content.Shared._Goobstation.Ussp;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Inventory;
using Content.Shared.Maps;
using Content.Shared.Mobs.Systems;
using Content.Shared.Physics;
using Content.Shared.Popups;
using Robust.Shared.Containers;
using Robust.Shared.Map.Components;
using Robust.Shared.Timing;

namespace Content.Server._Goobstation.Ussp;

public sealed partial class UsspFlagSystem : EntitySystem
{
    [Dependency] SharedContainerSystem _containers = default!;
    [Dependency] SharedHandsSystem _hands = default!;
    [Dependency] InventorySystem _inventory = default!;
    [Dependency] EntityLookupSystem _lookup = default!;
    [Dependency] SharedMapSystem _map = default!;
    [Dependency] MobStateSystem _mobState = default!;
    [Dependency] SharedPopupSystem _popup = default!;
    [Dependency] IGameTiming _timing = default!;
    [Dependency] SharedTransformSystem _transform = default!;
    [Dependency] TurfSystem _turf = default!;

    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan Duration = TimeSpan.FromSeconds(2.5);
    private TimeSpan _next;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<UsspDeployableFlagComponent, UseInHandEvent>(OnPlant);
        SubscribeLocalEvent<UsspPlantedFlagComponent, ActivateInWorldEvent>(OnTakeDown);
    }

    private void OnPlant(Entity<UsspDeployableFlagComponent> ent, ref UseInHandEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;

        if (!_turf.TryGetTileRef(Transform(args.User).Coordinates, out var tileRef)
            || tileRef.Value.Tile.IsEmpty
            || _containers.IsEntityInContainer(args.User)
            || !TryComp<MapGridComponent>(tileRef.Value.GridUid, out var grid))
        {
            _popup.PopupEntity(Loc.GetString("ussp-flag-cannot-plant"), args.User, args.User);
            return;
        }

        var tile = tileRef.Value;
        foreach (var anchored in _map.GetAnchoredEntities(tile.GridUid, grid, tile.GridIndices))
        {
            if (!HasComp<UsspPlantedFlagComponent>(anchored))
                continue;

            _popup.PopupEntity(Loc.GetString("ussp-flag-cannot-plant"), args.User, args.User);
            return;
        }

        Spawn(ent.Comp.Planted, _map.GridTileToLocal(tile.GridUid, grid, tile.GridIndices));
        _popup.PopupEntity(Loc.GetString("ussp-flag-planted", ("user", args.User)), args.User);
        QueueDel(ent);
    }

    private void OnTakeDown(Entity<UsspPlantedFlagComponent> ent, ref ActivateInWorldEvent args)
    {
        if (args.Handled || TerminatingOrDeleted(ent) || EntityManager.IsQueuedForDeletion(ent))
            return;

        args.Handled = true;
        var item = Spawn(ent.Comp.Item, Transform(ent).Coordinates);
        QueueDel(ent);
        _hands.TryPickupAnyHand(args.User, item);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        if (now < _next)
            return;

        _next = now + Interval;

        var banners = EntityQueryEnumerator<UsspBannerComponent, TransformComponent>();
        while (banners.MoveNext(out var uid, out var banner, out var xform))
        {
            // В рюкзаке или ящике флаг не работает, только в руке или на полу.
            if (_containers.IsEntityInContainer(uid) && !_hands.IsHolding((xform.ParentUid, null), uid))
                continue;

            var coords = _transform.GetMapCoordinates(uid, xform);
            foreach (var target in _lookup.GetEntitiesInRange<InventoryComponent>(coords, banner.Radius))
            {
                if (!_mobState.IsAlive(target.Owner) || !WearsUniform(target.Owner))
                    continue;

                var isNew = !HasComp<UsspMoraleComponent>(target.Owner);
                EnsureComp<UsspMoraleComponent>(target.Owner).ExpiresAt = now + Duration;

                if (isNew)
                    _popup.PopupEntity(Loc.GetString("ussp-morale-gained"), target.Owner, target.Owner);
            }
        }

        var morale = EntityQueryEnumerator<UsspMoraleComponent>();
        while (morale.MoveNext(out var uid, out var comp))
        {
            if (comp.ExpiresAt <= now)
                RemCompDeferred<UsspMoraleComponent>(uid);
        }
    }

    private bool WearsUniform(EntityUid uid)
    {
        return Has("jumpsuit") || Has("outerClothing");

        bool Has(string slot) =>
            _inventory.TryGetSlotEntity(uid, slot, out var item) && HasComp<UsspUniformComponent>(item);
    }
}
