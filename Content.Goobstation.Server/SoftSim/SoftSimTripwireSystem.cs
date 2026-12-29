// SPDX-FileCopyrightText: 2026 SoftSim contributors
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Numerics;
using Content.Goobstation.Shared.SoftSim;
using Content.Server.Explosion.EntitySystems;
using Content.Shared.Administration.Logs;
using Content.Shared.Database;
using Content.Shared.DoAfter;
using Content.Shared.Examine;
using Content.Shared.Explosion.Components;
using Content.Shared.Ghost;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Item;
using Content.Shared.Maps;
using Content.Shared.Popups;
using Content.Shared.Stacks;
using Content.Shared.Tools;
using Content.Shared.Tools.Systems;
using Content.Shared.Trigger.Components;
using Content.Shared.Trigger.Components.Triggers;
using Content.Shared.Trigger.Systems;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Server.GameObjects;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Goobstation.Server.SoftSim;

/// <summary>
/// Tripwires laid tile by tile. Anything physical that stretches a wire further than its slack
/// sets off every device in the connected run.
/// </summary>
public sealed partial class SoftSimTripwireSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private ISharedAdminLogManager _log = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private ExplosionSystem _explosion = default!;
    [Dependency] private SharedAppearanceSystem _appearance = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private SharedDoAfterSystem _doAfter = default!;
    [Dependency] private SharedGunSystem _gun = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedStackSystem _stack = default!;
    [Dependency] private SharedToolSystem _tool = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private TriggerSystem _trigger = default!;
    [Dependency] private TurfSystem _turf = default!;

    private static readonly ProtoId<ToolQualityPrototype> Cutting = "Cutting";
    private static readonly EntProtoId WirePrototype = "SoftSimTripwire";
    private static readonly EntProtoId CoilPrototype = "SoftSimTripwireCoil1";
    private static readonly SoundSpecifier DeploySound = new SoundPathSpecifier("/Audio/Items/ratchet.ogg");
    private static readonly SoundSpecifier ArmSound = new SoundPathSpecifier("/Audio/Machines/quickbeep.ogg",
        AudioParams.Default.WithVolume(-10f).WithMaxDistance(4f));
    private static readonly SoundSpecifier SnapSound = new SoundPathSpecifier("/Audio/Items/snap.ogg");
    private static readonly SoundSpecifier CutSound = new SoundPathSpecifier("/Audio/Items/wirecutter.ogg");
    private static readonly Vector2i[] Neighbors = { new(0, 1), new(0, -1), new(1, 0), new(-1, 0) };

    private record struct Contact(EntityUid Wire, Vector2 Point, Vector2 Normal);
    private record struct Burst(EntityUid Gun, EntityUid Wire, EntityUid Victim, EntityCoordinates Target, TimeSpan Until);

    private readonly Dictionary<EntityUid, Contact> _contacts = new();
    private Dictionary<EntityUid, (EntityUid Grid, Vector2 Pos)> _last = new();
    private Dictionary<EntityUid, (EntityUid Grid, Vector2 Pos)> _now = new();
    private readonly List<Burst> _bursts = new();
    private readonly List<EntityUid> _wires = new();
    private readonly HashSet<EntityUid> _nearby = new();
    private readonly HashSet<EntityUid> _seen = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<SoftSimTripwireCoilComponent, AfterInteractEvent>(OnPlace);
        SubscribeLocalEvent<SoftSimTripwireComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<SoftSimTripwireComponent, InteractUsingEvent>(OnInteractUsing);
        SubscribeLocalEvent<SoftSimTripwireComponent, InteractHandEvent>(OnInteractHand);
        SubscribeLocalEvent<SoftSimTripwireComponent, SoftSimTripwireDoAfterEvent>(OnDoAfter);
        SubscribeLocalEvent<SoftSimTripwireComponent, ExaminedEvent>(OnExamine);
        SubscribeLocalEvent<SoftSimTripwireComponent, EntRemovedFromContainerMessage>(OnRemoved);
    }

    private ContainerSlot Slot(EntityUid wire)
    {
        return _container.EnsureContainer<ContainerSlot>(wire, SoftSimTripwireComponent.ContainerId);
    }

    private void OnMapInit(Entity<SoftSimTripwireComponent> ent, ref MapInitEvent args)
    {
        Slot(ent);
        ent.Comp.ArmedAt = _timing.CurTime + ent.Comp.ArmDelay;
    }

    private void OnPlace(Entity<SoftSimTripwireCoilComponent> ent, ref AfterInteractEvent args)
    {
        if (args.Handled || !args.CanReach || _transform.GetGrid(args.ClickLocation) is not { } grid
            || !TryComp<MapGridComponent>(grid, out var gridComp))
            return;

        args.Handled = true;
        var indices = _map.TileIndicesFor(grid, gridComp, args.ClickLocation);

        if (!_map.TryGetTileRef(grid, gridComp, indices, out var tile) || _turf.IsSpace(tile)
            || FindWire(grid, gridComp, indices) != null)
        {
            _popup.PopupEntity(Loc.GetString("softsim-tripwire-cannot-place"), args.User, args.User);
            return;
        }

        if (!_stack.TryUse((ent.Owner, null), 1))
            return;

        var wire = Spawn(WirePrototype, _map.GridTileToLocal(grid, gridComp, indices));
        _audio.PlayPvs(DeploySound, wire);
        _log.Add(LogType.Construction, $"{ToPrettyString(args.User):user} laid {ToPrettyString(wire):wire}");
    }

    private EntityUid? FindWire(EntityUid grid, MapGridComponent gridComp, Vector2i indices)
    {
        var anchored = _map.GetAnchoredEntitiesEnumerator(grid, gridComp, indices);
        while (anchored.MoveNext(out var uid))
        {
            if (HasComp<SoftSimTripwireComponent>(uid.Value) && !TerminatingOrDeleted(uid.Value))
                return uid.Value;
        }

        return null;
    }

    private bool IsDevice(EntityUid uid)
    {
        return HasComp<ItemComponent>(uid)
               && (HasComp<GunComponent>(uid) || HasComp<TimerTriggerComponent>(uid)
                   || HasComp<ExplosiveComponent>(uid) || HasComp<TriggerOnUseComponent>(uid));
    }

    private void OnInteractUsing(Entity<SoftSimTripwireComponent> ent, ref InteractUsingEvent args)
    {
        if (args.Handled)
            return;

        if (_tool.HasQuality(args.Used, Cutting))
        {
            args.Handled = true;
            StartDoAfter(ent, args.User, args.Used, 1.5f);
            return;
        }

        if (!IsDevice(args.Used) || Slot(ent).ContainedEntity != null)
            return;

        args.Handled = true;
        StartDoAfter(ent, args.User, args.Used, 3f);
    }

    private void OnInteractHand(Entity<SoftSimTripwireComponent> ent, ref InteractHandEvent args)
    {
        if (args.Handled)
            return;

        // Loaded: take the device off. Bare: reel the wire back in.
        args.Handled = true;
        StartDoAfter(ent, args.User, null, Slot(ent).ContainedEntity == null ? 1.5f : 2f);
    }

    private void StartDoAfter(EntityUid wire, EntityUid user, EntityUid? used, float seconds)
    {
        _doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, user, TimeSpan.FromSeconds(seconds),
            new SoftSimTripwireDoAfterEvent(), wire, target: wire, used: used)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            NeedHand = true,
        });
    }

    private void OnDoAfter(Entity<SoftSimTripwireComponent> ent, ref SoftSimTripwireDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled)
            return;

        args.Handled = true;
        var slot = Slot(ent);

        if (args.Used is { } cutter && _tool.HasQuality(cutter, Cutting))
        {
            Cut(ent, args.User);
            return;
        }

        if (args.Used is { } used)
        {
            if (slot.ContainedEntity != null || !IsDevice(used) || !_container.Insert(used, slot))
                return;

            ent.Comp.ArmedAt = _timing.CurTime + ent.Comp.ArmDelay;
            SetState(ent, SoftSimTripwireState.Arming);
            _audio.PlayPvs(ArmSound, ent);
            _log.Add(LogType.Trigger, LogImpact.High,
                $"{ToPrettyString(args.User):user} rigged {ToPrettyString(used):device} to a tripwire at {Transform(ent).Coordinates}");
        }
        else if (slot.ContainedEntity is { } device)
        {
            if (_container.Remove(device, slot))
                _hands.PickupOrDrop(args.User, device);
        }
        else
        {
            var coil = Spawn(CoilPrototype, Transform(ent).Coordinates);
            _hands.PickupOrDrop(args.User, coil);
            QueueDel(ent);
        }
    }

    private void Cut(EntityUid wire, EntityUid user)
    {
        _log.Add(LogType.Trigger, $"{ToPrettyString(user):user} cut the tripwire {ToPrettyString(wire):wire}");
        var coordinates = Transform(wire).Coordinates;
        _audio.PlayPvs(CutSound, coordinates);
        Eject(wire);
        Spawn(CoilPrototype, coordinates);
        QueueDel(wire);
    }

    private EntityUid? Eject(EntityUid wire)
    {
        var slot = Slot(wire);
        if (slot.ContainedEntity is not { } device || !_container.Remove(device, slot))
            return null;

        return device;
    }

    private void OnExamine(Entity<SoftSimTripwireComponent> ent, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange || Slot(ent).ContainedEntity is not { } device)
            return;

        args.PushMarkup(Loc.GetString("softsim-tripwire-loaded", ("device", device)));
        args.PushMarkup(Loc.GetString(_timing.CurTime < ent.Comp.ArmedAt
            ? "softsim-tripwire-arming"
            : "softsim-tripwire-armed"));
    }

    private void SetState(EntityUid wire, SoftSimTripwireState state)
    {
        _appearance.SetData(wire, SoftSimTripwireVisuals.State, state);
    }

    // Covers every way a device can leave: hand, wirecutters, firing, deletion.
    private void OnRemoved(Entity<SoftSimTripwireComponent> ent, ref EntRemovedFromContainerMessage args)
    {
        if (args.Container.ID == SoftSimTripwireComponent.ContainerId && !TerminatingOrDeleted(ent))
            SetState(ent, SoftSimTripwireState.Empty);
    }

    /// <summary>Only runs that carry an armed device are worth watching.</summary>
    private void CollectLiveWires()
    {
        _wires.Clear();
        _seen.Clear();
        var query = EntityQueryEnumerator<SoftSimTripwireComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var comp, out var xform))
        {
            if (!xform.Anchored || _timing.CurTime < comp.ArmedAt || xform.GridUid is not { } grid
                || !_container.TryGetContainer(uid, SoftSimTripwireComponent.ContainerId, out var slot)
                || slot.ContainedEntities.Count == 0)
                continue;

            if (_appearance.TryGetData<SoftSimTripwireState>(uid, SoftSimTripwireVisuals.State, out var state)
                && state == SoftSimTripwireState.Arming)
            {
                SetState(uid, SoftSimTripwireState.Armed);
                _audio.PlayPvs(ArmSound, uid);
            }

            if (TryComp<MapGridComponent>(grid, out var gridComp) && !_seen.Contains(uid))
            {
                foreach (var wire in Run(grid, gridComp, uid))
                {
                    if (_seen.Add(wire) && TryComp<SoftSimTripwireComponent>(wire, out var other)
                        && _timing.CurTime >= other.ArmedAt)
                        _wires.Add(wire);
                }
            }
        }
    }

    private List<EntityUid> Run(EntityUid grid, MapGridComponent gridComp, EntityUid start)
    {
        var run = new List<EntityUid> { start };
        var seen = new HashSet<EntityUid> { start };
        for (var i = 0; i < run.Count; i++)
        {
            var indices = _map.TileIndicesFor(grid, gridComp, Transform(run[i]).Coordinates);
            foreach (var offset in Neighbors)
            {
                if (FindWire(grid, gridComp, indices + offset) is { } next && seen.Add(next))
                    run.Add(next);
            }
        }

        return run;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        UpdateBursts();

        _now.Clear();
        CollectLiveWires();

        foreach (var wire in _wires)
        {
            var xform = Transform(wire);
            if (TerminatingOrDeleted(wire) || xform.GridUid is not { } grid)
                continue;

            _nearby.Clear();
            _lookup.GetEntitiesInRange(xform.Coordinates, 2f, _nearby, LookupFlags.Dynamic | LookupFlags.Sundries);
            foreach (var uid in _nearby)
            {
                if (_now.ContainsKey(uid) || !TryGetPosition(uid, grid, out var position, out var body))
                    continue;

                _now[uid] = (grid, position);
                var previous = _last.TryGetValue(uid, out var last) && last.Grid == grid
                    ? last.Pos
                    : position - (-_transform.GetWorldRotation(grid)).RotateVec(body.LinearVelocity) * frameTime;

                Track(uid, grid, previous, position);
            }
        }

        (_last, _now) = (_now, _last);
    }

    private bool TryGetPosition(EntityUid uid, EntityUid grid, out Vector2 position, out PhysicsComponent body)
    {
        position = default;
        body = default!;

        if (TerminatingOrDeleted(uid) || HasComp<GhostComponent>(uid) || HasComp<SoftSimTripwireComponent>(uid)
            || !TryComp<PhysicsComponent>(uid, out var found))
            return false;

        var xform = Transform(uid);
        if (xform.Anchored || xform.ParentUid != grid) // carried, stored or on another grid
            return false;

        body = found;
        position = xform.LocalPosition;
        return true;
    }

    private void Track(EntityUid uid, EntityUid grid, Vector2 from, Vector2 to)
    {
        if ((to - from).LengthSquared() > 4f) // teleport
        {
            _contacts.Remove(uid);
            return;
        }

        if (!_contacts.TryGetValue(uid, out var contact) && !TryTouch(grid, from, to, out contact))
            return;

        if (!TryComp<SoftSimTripwireComponent>(contact.Wire, out var wire)
            || Transform(contact.Wire).GridUid != grid)
        {
            _contacts.Remove(uid);
            return;
        }

        var depth = Vector2.Dot(to - contact.Point, contact.Normal);
        if (depth > wire.Slack)
        {
            _contacts.Remove(uid);
            SetOff(contact.Wire, uid);
        }
        else if (depth < -0.05f || Vector2.DistanceSquared(to, contact.Point) > 1f)
            _contacts.Remove(uid); // backed off or slid away
        else
            _contacts[uid] = contact;
    }

    private bool TryTouch(EntityUid grid, Vector2 from, Vector2 to, out Contact contact)
    {
        contact = default;
        var motion = to - from;
        if (motion.LengthSquared() < 0.000001f || !TryComp<MapGridComponent>(grid, out var gridComp))
            return false;

        foreach (var wire in _wires)
        {
            if (TerminatingOrDeleted(wire) || Transform(wire).GridUid != grid)
                continue;

            var center = Transform(wire).LocalPosition;
            var indices = _map.TileIndicesFor(grid, gridComp, Transform(wire).Coordinates);
            foreach (var offset in Neighbors)
            {
                if (FindWire(grid, gridComp, indices + offset) == null)
                    continue;

                var arm = new Vector2(offset.X, offset.Y) * 0.5f;
                var cross = motion.X * arm.Y - motion.Y * arm.X;
                if (MathF.Abs(cross) < 0.000001f)
                    continue;

                var delta = center - from;
                var t = (delta.X * arm.Y - delta.Y * arm.X) / cross;
                var u = (delta.X * motion.Y - delta.Y * motion.X) / cross;
                if (t is < 0f or > 1f || u is < 0f or > 1f)
                    continue;

                var normal = Vector2.Normalize(new Vector2(-arm.Y, arm.X));
                if (Vector2.Dot(normal, motion) < 0f)
                    normal = -normal;

                contact = new Contact(wire, from + motion * t, normal);
                return true;
            }
        }

        return false;
    }

    private void SetOff(EntityUid touched, EntityUid victim)
    {
        var grid = Transform(touched).GridUid!.Value;
        var gridComp = Comp<MapGridComponent>(grid);
        var run = Run(grid, gridComp, touched);
        var loaded = false;

        var target = Transform(victim).Coordinates;
        foreach (var wire in run)
        {
            if (!TryComp<SoftSimTripwireComponent>(wire, out var comp)
                || _timing.CurTime < comp.ArmedAt
                || Slot(wire).ContainedEntity is not { } device)
                continue;

            loaded = true;
            comp.ArmedAt = TimeSpan.MaxValue; // spent
            _log.Add(LogType.Trigger, LogImpact.High,
                $"{ToPrettyString(victim):target} set off a tripwire with {ToPrettyString(device):device} at {Transform(wire).Coordinates}");
            Activate((wire, comp), device, victim, target);
        }

        if (!loaded)
            return;

        _audio.PlayPvs(SnapSound, Transform(touched).Coordinates);
        _popup.PopupEntity(Loc.GetString("softsim-tripwire-snap"), touched, PopupType.LargeCaution);
        if (Slot(touched).ContainedEntity == null)
            QueueDel(touched); // the wire snaps where it was pulled
    }

    private void Activate(Entity<SoftSimTripwireComponent> wire, EntityUid device, EntityUid victim,
        EntityCoordinates target)
    {
        if (HasComp<GunComponent>(device))
        {
            _bursts.Add(new Burst(device, wire, victim, target, _timing.CurTime + wire.Comp.FireTime));
            return;
        }

        if (Eject(wire) is null)
            return;

        if (TryComp<TimerTriggerComponent>(device, out var timer))
        {
            if (timer.Delay > wire.Comp.Fuse)
                _trigger.SetDelay((device, timer), wire.Comp.Fuse);

            _trigger.ActivateTimerTrigger((device, timer), victim);
        }
        else if (!_trigger.Trigger(device, victim, TriggerSystem.DefaultTriggerKey)
                 && TryComp<ExplosiveComponent>(device, out var explosive))
        {
            _explosion.TriggerExplosive(device, explosive, user: victim);
        }
    }

    private void UpdateBursts()
    {
        for (var i = _bursts.Count - 1; i >= 0; i--)
        {
            var burst = _bursts[i];
            var alive = !TerminatingOrDeleted(burst.Wire) && TryComp<GunComponent>(burst.Gun, out _);

            if (alive && _timing.CurTime < burst.Until && Slot(burst.Wire).ContainedEntity == burst.Gun
                && burst.Target.IsValid(EntityManager))
            {
                // Aim at where the intruder is now, not where the wire was tripped.
                if (!TerminatingOrDeleted(burst.Victim) && Transform(burst.Victim).GridUid == Transform(burst.Wire).GridUid)
                {
                    burst.Target = Transform(burst.Victim).Coordinates;
                    _bursts[i] = burst;
                }

                _gun.AttemptShoot(burst.Wire, (burst.Gun, Comp<GunComponent>(burst.Gun)), burst.Target);
                continue;
            }

            if (alive)
                Eject(burst.Wire);
            _bursts.RemoveAt(i);
        }
    }
}
