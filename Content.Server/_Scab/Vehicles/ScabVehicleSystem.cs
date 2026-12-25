using System.Linq;
using Content.Shared._Scab.Vehicles;
using Content.Shared.Actions;
using Content.Shared.DoAfter;
using Content.Shared.Examine;
using Content.Goobstation.Maths.FixedPoint;
using Content.Shared.Hands;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Content.Shared.Projectiles;
using Content.Shared.Storage;
using Content.Shared.Storage.Components;
using Content.Shared.Storage.EntitySystems;
using Content.Shared.Tools;
using Content.Shared.Tools.Systems;
using Content.Shared.Verbs;
using Robust.Shared.Audio;
using Robust.Shared.Containers;
using Robust.Shared.ContentPack;
using Robust.Shared.Physics.Events;
using Robust.Shared.Prototypes;

namespace Content.Server._Scab.Vehicles;

/// <summary>Сиденья, руление (руки), меню, осмотр, ремонт. Урон/эффекты/развал - в .Damage.cs</summary>
public sealed partial class ScabVehicleSystem : EntitySystem
{
    private static readonly ProtoId<ToolQualityPrototype> WeldingQuality = "Welding";

    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedDoAfterSystem _doAfter = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedActionsSystem _actions = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private SharedStorageSystem _storage = default!;
    [Dependency] private SharedToolSystem _tool = default!;

    private static readonly VehicleSide[] AllSides =
        { VehicleSide.North, VehicleSide.South, VehicleSide.East, VehicleSide.West };

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ScabVehicleComponent, ComponentInit>(OnInit);
        SubscribeLocalEvent<ScabVehicleComponent, GetVerbsEvent<InteractionVerb>>(OnGetVerbs);
        SubscribeLocalEvent<ScabVehicleComponent, ScabVehicleEnterDoAfterEvent>(OnEnterDoAfter);
        SubscribeLocalEvent<ScabVehicleComponent, ScabVehicleRepairDoAfterEvent>(OnRepairDoAfter);
        SubscribeLocalEvent<ScabVehicleComponent, InteractUsingEvent>(OnInteractUsing);
        SubscribeLocalEvent<ScabVehicleComponent, ExaminedEvent>(OnExamined);
        SubscribeLocalEvent<ScabVehicleComponent, PreventCollideEvent>(OnPreventCollide);

        SubscribeLocalEvent<ScabVehicleRiderComponent, ScabVehicleExitActionEvent>(OnExitAction);
        SubscribeLocalEvent<ScabVehicleRiderComponent, DidEquipHandEvent>(OnHandEquip);
        SubscribeLocalEvent<ScabVehicleRiderComponent, DidUnequipHandEvent>(OnHandUnequip);
        SubscribeLocalEvent<ScabVehicleRiderComponent, MobStateChangedEvent>(OnRiderMobState);

        InitializeDamage();
    }

    private void OnInit(Entity<ScabVehicleComponent> ent, ref ComponentInit args)
    {
        foreach (var seat in ent.Comp.Seats)
        {
            var slot = _container.EnsureContainer<ContainerSlot>(ent, ScabVehicleConst.SeatContainer(seat.Id));
            slot.ShowContents = false;
            slot.OccludesLight = false;
        }

        foreach (var part in ent.Comp.Parts)
        {
            if (part.Health < 0)
                part.Health = part.MaxHealth;
        }
    }

    // ------------------------------------------------------------------ меню

    private void OnGetVerbs(Entity<ScabVehicleComponent> ent, ref GetVerbsEvent<InteractionVerb> args)
    {
        var user = args.User;
        if (ent.Comp.Wrecked || !_mobState.IsAlive(user))
            return;

        var isRider = TryComp<ScabVehicleRiderComponent>(user, out var rider) && rider.Vehicle == ent.Owner;

        if (isRider)
        {
            args.Verbs.Add(new InteractionVerb
            {
                Text = Loc.GetString("scab-vehicle-verb-exit"),
                Icon = ScabVehicleConst.ScabIcon,
                Priority = 10,
                Act = () => Unseat(user),
            });

            foreach (var seat in ent.Comp.Seats)
            {
                if (seat.Id == rider!.SeatId || !IsSeatFree(ent, seat))
                    continue;

                var target = seat;
                args.Verbs.Add(new InteractionVerb
                {
                    Text = Loc.GetString("scab-vehicle-verb-switch", ("seat", Loc.GetString(seat.Name))),
                    Icon = ScabVehicleConst.ScabIcon,
                    Priority = 5,
                    Act = () => Seat(user, ent, target.Id),
                });
            }
            return;
        }

        if (!args.CanAccess || !args.CanInteract)
            return;

        foreach (var seat in ent.Comp.Seats)
        {
            var target = seat;
            var free = IsSeatFree(ent, seat);
            args.Verbs.Add(new InteractionVerb
            {
                Text = Loc.GetString(seat.EnterVerb),
                Icon = ScabVehicleConst.ScabIcon,
                Priority = 10,
                Disabled = !free,
                Message = free ? null : Loc.GetString("scab-vehicle-seat-occupied"),
                Act = () => TryStartEnter(user, ent, target),
            });
        }

        if (HasComp<StorageComponent>(ent))
        {
            var usable = TrunkUsable(ent.Comp);
            args.Verbs.Add(new InteractionVerb
            {
                Text = Loc.GetString("scab-vehicle-verb-trunk"),
                Icon = ScabVehicleConst.ScabIcon,
                Priority = 8,
                Disabled = !usable,
                Message = usable ? null : Loc.GetString("scab-vehicle-trunk-broken"),
                Act = () => _storage.OpenStorageUI(ent, user),
            });
        }
    }

    private static bool TrunkUsable(ScabVehicleComponent comp)
    {
        var trunks = comp.Parts.Where(p => p.Kind == VehiclePartKind.Trunk).ToList();
        return trunks.Count == 0 || trunks.Any(p => !p.Destroyed);
    }

    // ------------------------------------------------------------------ места

    private bool IsSeatFree(Entity<ScabVehicleComponent> ent, VehicleSeat seat)
    {
        return _container.TryGetContainer(ent, ScabVehicleConst.SeatContainer(seat.Id), out var c)
               && c is ContainerSlot { ContainedEntity: null };
    }

    private void TryStartEnter(EntityUid user, Entity<ScabVehicleComponent> ent, VehicleSeat seat)
    {
        if (!IsSeatFree(ent, seat))
        {
            _popup.PopupEntity(Loc.GetString("scab-vehicle-seat-occupied"), ent, user);
            return;
        }

        var doAfter = new DoAfterArgs(EntityManager, user, ent.Comp.EnterDelay,
            new ScabVehicleEnterDoAfterEvent(seat.Id), ent, ent)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            DistanceThreshold = 2f,
        };
        _doAfter.TryStartDoAfter(doAfter);
    }

    private void OnEnterDoAfter(Entity<ScabVehicleComponent> ent, ref ScabVehicleEnterDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled)
            return;
        args.Handled = true;
        Seat(args.User, ent, args.SeatId);
    }

    public bool Seat(EntityUid user, Entity<ScabVehicleComponent> ent, string seatId)
    {
        var seat = ent.Comp.Seats.FirstOrDefault(s => s.Id == seatId);
        if (seat == null || ent.Comp.Wrecked)
            return false;

        if (!_container.TryGetContainer(ent, ScabVehicleConst.SeatContainer(seatId), out var c)
            || c is not ContainerSlot slot
            || slot.ContainedEntity != null)
        {
            _popup.PopupEntity(Loc.GetString("scab-vehicle-seat-occupied"), ent, user);
            return false;
        }

        if (HasComp<ScabVehicleRiderComponent>(user))
            Unseat(user, eject: false);

        if (!_container.Insert(user, slot))
            return false;

        var rider = EnsureComp<ScabVehicleRiderComponent>(user);
        rider.Vehicle = ent;
        rider.SeatId = seatId;
        rider.Steering = false;
        _actions.AddAction(user, ref rider.ExitActionEntity, ent.Comp.ExitAction);

        RefreshSteering(user, rider, notify: false);
        return true;
    }

    public void Unseat(EntityUid user, bool eject = true)
    {
        if (!TryComp<ScabVehicleRiderComponent>(user, out var rider))
            return;

        SetSteering(user, rider, false, false);
        _actions.RemoveAction(user, rider.ExitActionEntity);
        RemComp<ScabVehicleRiderComponent>(user);

        var vehicle = rider.Vehicle;
        if (TerminatingOrDeleted(vehicle) || !TryComp<ScabVehicleComponent>(vehicle, out var veh))
            return;

        if (_container.TryGetContainer(vehicle, ScabVehicleConst.SeatContainer(rider.SeatId), out var c))
            _container.Remove(user, c);

        var seat = veh.Seats.FirstOrDefault(s => s.Id == rider.SeatId);
        if (eject && seat != null)
        {
            var xform = Transform(vehicle);
            var offset = _transform.GetWorldRotation(xform).RotateVec(seat.ExitOffset);
            _transform.SetWorldPosition(user, _transform.GetWorldPosition(xform) + offset);
        }
    }

    private void OnExitAction(Entity<ScabVehicleRiderComponent> ent, ref ScabVehicleExitActionEvent args)
    {
        args.Handled = true;
        Unseat(ent);
    }

    private void OnRiderMobState(Entity<ScabVehicleRiderComponent> ent, ref MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Alive)
            Unseat(ent);
    }

    private void EjectAll(Entity<ScabVehicleComponent> ent, bool injure)
    {
        foreach (var seat in ent.Comp.Seats)
        {
            if (!_container.TryGetContainer(ent, ScabVehicleConst.SeatContainer(seat.Id), out var c)
                || c is not ContainerSlot { ContainedEntity: { } occupant })
                continue;

            Unseat(occupant);
            if (injure)
                DamageOccupantBlunt(occupant, 15);
        }
    }

    // ------------------------------------------------------------------ руление

    private void OnHandEquip(Entity<ScabVehicleRiderComponent> ent, ref DidEquipHandEvent args)
        => RefreshSteering(ent, ent.Comp, notify: true);

    private void OnHandUnequip(Entity<ScabVehicleRiderComponent> ent, ref DidUnequipHandEvent args)
        => RefreshSteering(ent, ent.Comp, notify: true);

    /// <summary>Рулить может водитель, у которого есть хотя бы одна свободная рука. Обе заняты - руль отпущен.</summary>
    private void RefreshSteering(EntityUid user, ScabVehicleRiderComponent rider, bool notify)
    {
        if (!TryComp<ScabVehicleComponent>(rider.Vehicle, out var veh))
            return;

        var seat = veh.Seats.FirstOrDefault(s => s.Id == rider.SeatId);
        var enable = seat is { IsDriver: true }
                     && !veh.Wrecked
                     && _mobState.IsAlive(user)
                     && _hands.TryGetEmptyHand(user, out _);

        SetSteering(user, rider, enable, notify && seat is { IsDriver: true });
    }

    private void SetSteering(EntityUid user, ScabVehicleRiderComponent rider, bool enable, bool notify)
    {
        if (rider.Steering == enable)
            return;

        rider.Steering = enable;

        if (TryComp<ScabVehicleDriveComponent>(rider.Vehicle, out var drive))
        {
            drive.Driver = enable ? user : null;
            Dirty(rider.Vehicle, drive);
        }

        if (TryComp<ScabVehicleComponent>(rider.Vehicle, out var vehComp))
            UpdateLights((rider.Vehicle, vehComp));

        if (notify)
            _popup.PopupEntity(Loc.GetString(enable ? "scab-vehicle-steer-on" : "scab-vehicle-steer-off"), user, user);
    }

    // ------------------------------------------------------------------ эффективность

    private static float AvgOrOne(IEnumerable<float> values)
    {
        var list = values.ToList();
        return list.Count == 0 ? 1f : list.Average();
    }

    public float GetSpeedMultiplier(ScabVehicleComponent comp)
    {
        if (comp.Wrecked)
            return 0f;

        var engine = AvgOrOne(comp.Parts.Where(p => p.Kind == VehiclePartKind.Engine)
            .Select(p => p.Destroyed ? 0f : 0.3f + 0.7f * p.Fraction));
        var wheels = AvgOrOne(comp.Parts.Where(p => IsRunning(p.Kind))
            .Select(p => p.Destroyed ? 0.15f : 0.4f + 0.6f * p.Fraction));
        var frame = AvgOrOne(comp.Parts.Where(p => p.Kind == VehiclePartKind.Chassis)
            .Select(p => 0.6f + 0.4f * p.Fraction));

        return engine * wheels * frame;
    }

    private static bool IsRunning(VehiclePartKind kind) => kind is VehiclePartKind.Wheels or VehiclePartKind.Tracks;

    public float GetSteerMultiplier(ScabVehicleComponent comp)
    {
        if (comp.Wrecked)
            return 0f;

        return AvgOrOne(comp.Parts.Where(p => IsRunning(p.Kind))
            .Select(p => p.Destroyed ? 0.2f : 0.5f + 0.5f * p.Fraction));
    }

    private void UpdateDrive(Entity<ScabVehicleComponent> ent)
    {
        if (!TryComp<ScabVehicleDriveComponent>(ent, out var drive))
            return;

        drive.Efficiency = GetSpeedMultiplier(ent.Comp);
        drive.SteerEfficiency = GetSteerMultiplier(ent.Comp);
        Dirty(ent.Owner, drive);
    }

    // ------------------------------------------------------------------ стрельба из машины

    private void OnPreventCollide(Entity<ScabVehicleComponent> ent, ref PreventCollideEvent args)
    {
        if (!TryComp<ProjectileComponent>(args.OtherEntity, out var proj) || proj.Shooter is not { } shooter)
            return;

        if (TryComp<ScabVehicleRiderComponent>(shooter, out var rider) && rider.Vehicle == ent.Owner)
            args.Cancelled = true;
    }

    // ------------------------------------------------------------------ осмотр

    private void OnExamined(Entity<ScabVehicleComponent> ent, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;

        args.PushMarkup(Loc.GetString("scab-vehicle-examine-header",
            ("integrity", (int) (GetIntegrity(ent.Comp) * 100f))));

        foreach (var part in ent.Comp.Parts)
        {
            var f = part.Fraction;
            var color = part.Destroyed ? "#8b0000" : f > 0.66f ? "#7fbf3f" : f > 0.33f ? "#e0c030" : "#e05030";
            args.PushMarkup(Loc.GetString("scab-vehicle-examine-part",
                ("part", Loc.GetString(part.Name)),
                ("side", Loc.GetString("scab-vehicle-side-" + part.Side.ToString().ToLowerInvariant())),
                ("color", color),
                ("percent", (int) (f * 100f))));
        }
    }

    // ------------------------------------------------------------------ ремонт

    private void OnInteractUsing(Entity<ScabVehicleComponent> ent, ref InteractUsingEvent args)
    {
        if (args.Handled || ent.Comp.Wrecked || !_tool.HasQuality(args.Used, WeldingQuality))
            return;

        args.Handled = true;

        if (!ent.Comp.Parts.Any(p => p.Health < p.MaxHealth))
        {
            _popup.PopupEntity(Loc.GetString("scab-vehicle-nothing-to-repair"), ent, args.User);
            return;
        }

        _tool.UseTool(args.Used, args.User, ent, ent.Comp.RepairTime, WeldingQuality,
            new ScabVehicleRepairDoAfterEvent(), fuel: 5f);
    }

    private void OnRepairDoAfter(Entity<ScabVehicleComponent> ent, ref ScabVehicleRepairDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled)
            return;
        args.Handled = true;

        var part = ent.Comp.Parts.Where(p => p.Health < p.MaxHealth).OrderBy(p => p.Fraction).FirstOrDefault();
        if (part == null)
            return;

        part.Health = part.Destroyed
            ? part.MaxHealth * 0.2f
            : FixedPoint2.Min(part.MaxHealth, part.Health + FixedPoint2.New(ent.Comp.RepairPerWeld));

        _popup.PopupEntity(Loc.GetString("scab-vehicle-repaired", ("part", Loc.GetString(part.Name))), ent, args.User);
        UpdateDrive(ent);
        UpdateVisuals(ent);
        UpdateLights(ent);

        args.Repeat = ent.Comp.Parts.Any(p => p.Health < p.MaxHealth);
    }
}