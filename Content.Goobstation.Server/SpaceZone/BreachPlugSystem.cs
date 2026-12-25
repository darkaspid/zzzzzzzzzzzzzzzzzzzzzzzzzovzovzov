// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Goobstation.Common.SpaceZone;
using Content.Server.Atmos.EntitySystems;
using System.Numerics;
using Content.Shared.Atmos.Components;
using Content.Shared.Humanoid;
using Content.Shared.Inventory;
using Content.Shared.Popups;
using Content.Shared.Pulling.Events;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Random;

namespace Content.Goobstation.Server.SpaceZone;

/// <summary>
/// Эффект пробки: человека затягивает в пробоину, он затыкает дыру (спавним невидимый герметичный блок),
/// ломает рёбра и рвёт костюм. Вытащить нельзя, пока давление в отсеке не сравняется с вакуумом.
/// </summary>
public sealed partial class BreachPlugSystem : EntitySystem
{
    [Dependency] private SpaceZoneSystem _zone = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private IRobustRandom _random = default!;

    private const string PlugProto = "SpaceZoneBreachPlug";
    private const float PlugMinDifference = 70f;
    private static readonly Vector2i[] Dirs = { new(1, 0), new(-1, 0), new(0, 1), new(0, -1) };

    private readonly List<HighPressureTileEvent> _queue = new();
    private readonly HashSet<EntityUid> _set = new();
    private float _acc;

    public override void Initialize()
    {
        SubscribeLocalEvent<HighPressureTileEvent>(OnTile);
        SubscribeLocalEvent<BreachPluggedComponent, BeingPulledAttemptEvent>(OnPullAttempt);
        SubscribeLocalEvent<BreachPluggedComponent, ComponentShutdown>(OnShutdown);
    }

    private void OnTile(ref HighPressureTileEvent ev)
    {
        if (ev.ToSpace && ev.Difference >= PlugMinDifference)
            _queue.Add(ev);
    }

    private void OnPullAttempt(Entity<BreachPluggedComponent> ent, ref BeingPulledAttemptEvent args)
    {
        args.Cancel();
        _popup.PopupEntity("Тело намертво вдавлено в рваные края обшивки. Не вытащить.", ent, args.Puller);
    }

    private void OnShutdown(Entity<BreachPluggedComponent> ent, ref ComponentShutdown args)
    {
        if (Exists(ent.Comp.Plug))
            QueueDel(ent.Comp.Plug);
        if (TryComp<MovedByPressureComponent>(ent, out var m))
            m.Enabled = true;
    }

    public override void Update(float frameTime)
    {
        _acc += frameTime;
        if (_acc < 0.25f)
            return;
        var dt = _acc;
        _acc = 0f;

        foreach (var ev in _queue)
            TryPlug(ev);
        _queue.Clear();

        var query = EntityQueryEnumerator<BreachPluggedComponent>();
        while (query.MoveNext(out var uid, out var plug))
        {
            plug.NextDamage -= dt;
            plug.NextCheck -= dt;

            if (plug.NextDamage <= 0f)
            {
                plug.NextDamage = 3f;
                _zone.Hurt(uid, "Blunt", 6f);   // рёбра
                _zone.Hurt(uid, "Slash", 3f);   // рваные края
                TearSuit(uid);
            }

            if (plug.NextCheck <= 0f)
            {
                plug.NextCheck = 1f;
                if (RoomEqualised(plug))
                {
                    _popup.PopupEntity("Давление выровнялось — вас больше ничто не держит.", uid, uid);
                    RemCompDeferred<BreachPluggedComponent>(uid);
                }
            }
        }
    }

    private void TryPlug(HighPressureTileEvent ev)
    {
        if (!TryComp<MapGridComponent>(ev.Grid, out var grid))
            return;

        _set.Clear();
        _lookup.GetLocalEntitiesIntersecting(ev.Grid, ev.Indices, _set, 0f);
        foreach (var uid in _set)
        {
            if (!HasComp<HumanoidAppearanceComponent>(uid) || HasComp<BreachPluggedComponent>(uid) || !_random.Prob(0.6f))
                continue;

            var coords = _map.GridTileToLocal(ev.Grid, grid, ev.Indices);
            var plugEnt = Spawn(PlugProto, coords);

            _transform.SetCoordinates(uid, coords);
            _physics.SetLinearVelocity(uid, Vector2.Zero);
            if (TryComp<MovedByPressureComponent>(uid, out var m))
                m.Enabled = false;

            var comp = EnsureComp<BreachPluggedComponent>(uid);
            comp.Plug = plugEnt;
            comp.Grid = ev.Grid;
            comp.Tile = ev.Indices;
            comp.NextDamage = 0.5f;
            comp.NextCheck = 2f;

            _zone.Knockout(uid, 4f);
            _popup.PopupEntity("Вас затягивает в пробоину и вдавливает в рваную обшивку — вы затыкаете дыру!", uid, uid, PopupType.LargeCaution);
            break; // одна пробка на тайл
        }
    }

    private void TearSuit(EntityUid uid)
    {
        if (_inventory.TryGetSlotEntity(uid, "outerClothing", out var suit))
            _zone.Hurt(suit.Value, "Slash", 12f);
    }

    private bool RoomEqualised(BreachPluggedComponent plug)
    {
        if (!TryComp<MapGridComponent>(plug.Grid, out var grid))
            return true;
        foreach (var d in Dirs)
        {
            var p = _zone.TilePressure(plug.Grid, grid, plug.Tile + d);
            if (p != null && p.Value >= SpaceZoneSystem.VacuumKpa)
                return false;
        }
        return true;
    }
}
