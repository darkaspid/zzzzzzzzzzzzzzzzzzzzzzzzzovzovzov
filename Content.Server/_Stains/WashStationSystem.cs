using Content.Server.Power.EntitySystems;
using Content.Server.Forensics;
using Content.Shared._Stains;
using Content.Shared.DoAfter;
using Content.Shared.Fluids;
using Content.Shared.Forensics.Components;
using Content.Shared.Interaction;
using Content.Shared.Inventory;
using Content.Shared.Item;
using Content.Shared.Popups;
using Content.Shared.Power;
using Content.Shared.Verbs;
using Content.Shared.Chemistry.Components;
using Robust.Server.GameObjects;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Timing;

namespace Content.Server._Stains;

public sealed partial class WashStationSystem : EntitySystem
{
    [Dependency] IGameTiming _timing = default!;
    [Dependency] EntityLookupSystem _lookup = default!;
    [Dependency] InventorySystem _inventory = default!;
    [Dependency] SharedAppearanceSystem _appearance = default!;
    [Dependency] SharedAudioSystem _audio = default!;
    [Dependency] SharedContainerSystem _containers = default!;
    [Dependency] SharedDoAfterSystem _doAfter = default!;
    [Dependency] SharedPopupSystem _popup = default!;
    [Dependency] SharedPuddleSystem _puddle = default!;
    [Dependency] StainSystem _stains = default!;

    private const string Storage = "storagebase";
    private static readonly SoundSpecifier Splash = new SoundPathSpecifier("/Audio/Effects/Fluids/watersplash.ogg");
    private static readonly SoundSpecifier Swirl = new SoundPathSpecifier("/Audio/Effects/Fluids/waterswirl.ogg");

    private static readonly StainZone[] Zones =
        { StainZone.Head, StainZone.Torso, StainZone.Hands, StainZone.Legs, StainZone.Feet };

    private float _accumulator;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<WashStationComponent, InteractUsingEvent>(OnInteractUsing);
        SubscribeLocalEvent<WashStationComponent, ActivateInWorldEvent>(OnActivate);
        SubscribeLocalEvent<WashStationComponent, GetVerbsEvent<AlternativeVerb>>(OnVerbs);
        SubscribeLocalEvent<WashStationComponent, WashDoAfterEvent>(OnWashed);
        SubscribeLocalEvent<WashStationComponent, PowerChangedEvent>(OnPower);
        SubscribeLocalEvent<WashStationComponent, ContainerIsRemovingAttemptEvent>(OnRemoveAttempt);
        SubscribeLocalEvent<WashStationComponent, ContainerIsInsertingAttemptEvent>(OnInsertAttempt);
    }

    private void OnInteractUsing(Entity<WashStationComponent> ent, ref InteractUsingEvent args)
    {
        // Only dirty things are washed, everything else (buckets, glasses) works with the sink as before.
        if (args.Handled || ent.Comp.Kind != WashStationKind.Sink
            || !TryComp<StainableComponent>(args.Used, out var stain) || stain.Stains.Count == 0)
            return;

        args.Handled = StartWash(ent, args.User, args.Used, 6f);
    }

    private void OnActivate(Entity<WashStationComponent> ent, ref ActivateInWorldEvent args)
    {
        if (args.Handled || !args.Complex)
            return;

        switch (ent.Comp.Kind)
        {
            case WashStationKind.Sink:
                StartWash(ent, args.User, null, 3f);
                break;
            case WashStationKind.Shower:
                SetRunning(ent, !ent.Comp.Running, ent.Comp.ShowerTime);
                break;
            default:
                return; // the washer opens its storage instead
        }

        args.Handled = true;
    }

    private void OnVerbs(Entity<WashStationComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract || ent.Comp.Kind != WashStationKind.Washer || ent.Comp.Running)
            return;

        var user = args.User;
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("stain-verb-start-washer"),
            Act = () =>
            {
                if (ent.Comp.Running)
                    return;

                if (!this.IsPowered(ent.Owner, EntityManager))
                {
                    _popup.PopupEntity(Loc.GetString("stain-popup-no-power"), ent, user);
                    return;
                }

                SetRunning(ent, true, ent.Comp.CycleTime);
            },
        });
    }

    private bool StartWash(EntityUid station, EntityUid user, EntityUid? used, float seconds)
    {
        _audio.PlayPvs(Splash, station);
        return _doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, user, seconds, new WashDoAfterEvent(),
            station, target: station, used: used)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            NeedHand = true,
        });
    }

    private void OnWashed(Entity<WashStationComponent> ent, ref WashDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled)
            return;
        args.Handled = true;

        if (args.Used is { } item)
        {
            // Plain water struggles with dried blood; soap does the rest.
            var soap = false;
            foreach (var held in _containers.GetAllContainers(args.User))
            {
                foreach (var contained in held.ContainedEntities)
                    soap |= HasComp<CleansForensicsComponent>(contained);
            }

            _stains.Wash(item, soap ? 30f : 7f);
        }
        else
        {
            foreach (var zone in new[] { StainZone.Hands, StainZone.Head })
            {
                _stains.Wash(_stains.Outermost(args.User, zone), 8f, zone);
                _stains.Wash(args.User, 8f, zone);
            }
        }

        _popup.PopupEntity(Loc.GetString("stain-popup-washed"), ent, args.User);
    }

    private void SetRunning(Entity<WashStationComponent> ent, bool running, TimeSpan duration)
    {
        ent.Comp.Running = running;
        ent.Comp.EndsAt = _timing.CurTime + duration;
        _appearance.SetData(ent, WashStationVisuals.Running, running);
        ent.Comp.Sound = _audio.Stop(ent.Comp.Sound);

        if (running)
        {
            var sound = ent.Comp.Kind == WashStationKind.Washer ? Swirl : Splash;
            ent.Comp.Sound = _audio.PlayPvs(sound, ent, AudioParams.Default.WithLoop(true).WithVolume(-4f))?.Entity;
        }
    }

    private void OnPower(Entity<WashStationComponent> ent, ref PowerChangedEvent args)
    {
        if (!args.Powered && ent.Comp.Kind == WashStationKind.Washer && ent.Comp.Running)
            SetRunning(ent, false, TimeSpan.Zero);
    }

    private void OnRemoveAttempt(Entity<WashStationComponent> ent, ref ContainerIsRemovingAttemptEvent args)
    {
        if (ent.Comp.Running && args.Container.ID == Storage && !TerminatingOrDeleted(ent))
            args.Cancel();
    }

    private void OnInsertAttempt(Entity<WashStationComponent> ent, ref ContainerIsInsertingAttemptEvent args)
    {
        if (ent.Comp.Running && args.Container.ID == Storage)
            args.Cancel();
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        _accumulator += frameTime;
        if (_accumulator < 0.5f)
            return;
        _accumulator -= 0.5f;

        var running = new List<Entity<WashStationComponent>>();
        var query = EntityQueryEnumerator<WashStationComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (comp.Running)
                running.Add((uid, comp));
        }

        foreach (var station in running)
        {
            if (station.Comp.Kind == WashStationKind.Shower)
                Shower(station);

            if (_timing.CurTime < station.Comp.EndsAt)
                continue;

            SetRunning(station, false, TimeSpan.Zero);
            if (station.Comp.Kind != WashStationKind.Washer
                || !_containers.TryGetContainer(station, Storage, out var drum))
                continue;

            foreach (var item in drum.ContainedEntities)
                _stains.Wash(item, 100f);

            _popup.PopupEntity(Loc.GetString("stain-popup-washer-done"), station);
        }
    }

    private void Shower(Entity<WashStationComponent> ent)
    {
        var coords = Transform(ent).Coordinates;

        foreach (var mob in _lookup.GetEntitiesInRange<StainTargetComponent>(coords, 0.5f))
        {
            foreach (var zone in Zones)
            {
                var outer = _stains.Outermost(mob, zone);
                _stains.Wash(outer, 0.7f, zone);
                // Water gets through clothes only weakly.
                _stains.Wash(mob, outer == mob.Owner ? 1f : 0.2f, zone);
            }

            foreach (var slot in new[] { "jumpsuit", "back", "belt", "neck" })
            {
                if (_inventory.TryGetSlotEntity(mob, slot, out var item))
                    _stains.Wash(item.Value, 0.25f);
            }
        }

        foreach (var item in _lookup.GetEntitiesInRange<ItemComponent>(coords, 0.5f))
        {
            if (!_containers.IsEntityInContainer(item))
                _stains.Wash(item, 0.7f);
        }

        if (_timing.CurTime < ent.Comp.NextPuddle)
            return;

        ent.Comp.NextPuddle = _timing.CurTime + TimeSpan.FromSeconds(5);
        _puddle.TrySpillAt(coords, new Solution("Water", 3), out _, false);
    }
}
