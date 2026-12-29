// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Goobstation.Shared.PipeCrawl;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Body.Systems;
using Content.Server.Disposal.Tube;
using Content.Server.NodeContainer.Nodes;
using Content.Shared._Starlight.VentCrawling;
using Content.Shared._Starlight.VentCrawling.Components;
using Content.Shared.Atmos;
using Content.Shared.Buckle.Components;
using Content.Shared.Disposal.Tube;
using Content.Shared.Hands;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction.Events;
using Content.Shared.Inventory;
using Content.Shared.Inventory.Events;
using Content.Shared.Item;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Movement.Systems;
using Content.Shared.NodeContainer;
using Content.Shared.Popups;
using Content.Shared.Stunnable;
using Content.Shared.Throwing;

using Content.Shared.Tools.Components;
using Content.Shared.VentCrawler.Tube.Components;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Goobstation.Server.PipeCrawl;

/// <summary>
/// Entering, moving through and leaving atmospherics and disposals pipes.
/// </summary>
public sealed partial class PipeCrawlSystem : EntitySystem
{
    [Dependency] private AtmosphereSystem _atmos = default!;
    [Dependency] private DisposalTubeSystem _disposals = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private PullingSystem _pulling = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedMoverController _mover = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private static readonly EntProtoId HolderPrototype = "PipeCrawlHolder";

    private const float CritterStepTime = 0.15f;
    private const int StepsPerNoise = 3;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<PipeCrawlHolderComponent, ComponentInit>(OnHolderInit);
        SubscribeLocalEvent<PipeCrawlHolderComponent, EntRemovedFromContainerMessage>(OnCrawlerRemoved);

        SubscribeLocalEvent<PipeCrawlingComponent, AttackAttemptEvent>(OnAttempt);
        SubscribeLocalEvent<PipeCrawlingComponent, InteractionAttemptEvent>(OnInteractionAttempt);
        SubscribeLocalEvent<PipeCrawlingComponent, UseAttemptEvent>(OnAttempt);
        SubscribeLocalEvent<PipeCrawlingComponent, PickupAttemptEvent>(OnAttempt);
        SubscribeLocalEvent<PipeCrawlingComponent, ThrowAttemptEvent>(OnAttempt);
        SubscribeLocalEvent<PipeCrawlingComponent, DropAttemptEvent>(OnAttempt);
        SubscribeLocalEvent<PipeCrawlingComponent, IsEquippingAttemptEvent>(OnAttempt);
        SubscribeLocalEvent<PipeCrawlingComponent, IsUnequippingAttemptEvent>(OnAttempt);

        SubscribeLocalEvent<PipeCrawlingComponent, InhaleLocationEvent>(OnInhale);
        SubscribeLocalEvent<PipeCrawlingComponent, ExhaleLocationEvent>(OnExhale);
        SubscribeLocalEvent<PipeCrawlingComponent, AtmosExposedGetAirEvent>(OnGetAir);
    }

    #region Entering and leaving

    /// <summary>
    /// Checks everything that can stop <paramref name="user"/> from climbing in. Shows the reason.
    /// </summary>
    public bool CanEnter(EntityUid pipe, EntityUid user)
    {
        if (!TryComp<PipeCrawlAccessComponent>(pipe, out var access) || !access.Breached || !IsUsable(pipe))
            return false;

        if (HasComp<PipeCrawlingComponent>(user)
            || HasComp<BeingVentCrawlerComponent>(user)
            || HasComp<RelayInputMoverComponent>(user)
            || _container.IsEntityInContainer(user)
            || TryComp<BuckleComponent>(user, out var buckle) && buckle.Buckled)
            return false;

        if (_inventory.TryGetSlotEntity(user, "outerClothing", out _) || _inventory.TryGetSlotEntity(user, "back", out _))
        {
            _popup.PopupEntity(Loc.GetString("pipecrawl-too-bulky"), user, user);
            return false;
        }

        if (_hands.EnumerateHeld(user).Any())
        {
            _popup.PopupEntity(Loc.GetString("pipecrawl-hands-full"), user, user);
            return false;
        }

        return true;
    }

    public bool TryEnter(EntityUid pipe, EntityUid user)
    {
        if (!CanEnter(pipe, user) || GetNetwork(pipe) is not { } network)
            return false;

        if (TryComp<PullableComponent>(user, out var pullable))
            _pulling.TryStopPull(user, pullable);

        var holder = Spawn(HolderPrototype, Transform(pipe).Coordinates);
        var comp = Comp<PipeCrawlHolderComponent>(holder);
        comp.CurrentPipe = pipe;
        comp.Network = network;

        if (!_container.Insert(user, comp.Slot))
        {
            QueueDel(holder);
            return false;
        }

        var crawling = EnsureComp<PipeCrawlingComponent>(user);
        crawling.Holder = holder;
        Dirty(user, crawling);

        if (TryComp<VentCrawlerComponent>(user, out var vent))
        {
            comp.StepTime = CritterStepTime;
            comp.SetVentFlag = true;
            vent.InTube = true;
            Dirty(user, vent);
        }

        _mover.SetRelay(user, holder);
        return true;
    }

    /// <summary>
    /// Puts the crawler back on the grid and removes the holder.
    /// </summary>
    public void Exit(Entity<PipeCrawlHolderComponent> holder)
    {
        if (holder.Comp.Slot.ContainedEntity is { } crawler)
            _container.Remove(crawler, holder.Comp.Slot, force: true);

        QueueDel(holder);
    }

    private void OnHolderInit(Entity<PipeCrawlHolderComponent> ent, ref ComponentInit args)
    {
        ent.Comp.Slot = _container.EnsureContainer<ContainerSlot>(ent, PipeCrawlHolderComponent.ContainerId);
    }

    // Single cleanup path: covers Exit, gibbing, teleports, polymorphs and admin tools alike.
    private void OnCrawlerRemoved(Entity<PipeCrawlHolderComponent> ent, ref EntRemovedFromContainerMessage args)
    {
        if (args.Container.ID != PipeCrawlHolderComponent.ContainerId)
            return;

        var crawler = args.Entity;
        if (!TerminatingOrDeleted(crawler))
        {
            RemComp<PipeCrawlingComponent>(crawler);
            RemComp<RelayInputMoverComponent>(crawler);

            if (ent.Comp.SetVentFlag && TryComp<VentCrawlerComponent>(crawler, out var vent))
            {
                vent.InTube = false;
                Dirty(crawler, vent);
            }
        }

        QueueDel(ent);
    }

    #endregion

    #region Movement

    public override void Update(float frameTime)
    {
        var query = EntityQueryEnumerator<PipeCrawlHolderComponent, InputMoverComponent>();
        while (query.MoveNext(out var uid, out var holder, out var input))
        {
            if (holder.Slot.ContainedEntity is not { } crawler || !IsUsable(holder.CurrentPipe))
            {
                Exit((uid, holder));
                continue;
            }

            if (holder.NextPipe is { } next)
            {
                Advance((uid, holder), next, frameTime);
                continue;
            }

            Steer((uid, holder), crawler, input.HeldMoveButtons);
        }
    }

    private void Advance(Entity<PipeCrawlHolderComponent> holder, EntityUid next, float frameTime)
    {
        if (!IsUsable(next) || Transform(next).GridUid != Transform(holder.Comp.CurrentPipe).GridUid)
        {
            holder.Comp.NextPipe = null;
            _transform.SetCoordinates(holder, Transform(holder.Comp.CurrentPipe).Coordinates);
            return;
        }

        holder.Comp.Progress = MathF.Min(1f, holder.Comp.Progress + frameTime / holder.Comp.StepTime);

        var from = Transform(holder.Comp.CurrentPipe).Coordinates;
        var to = Transform(next).Coordinates;
        _transform.SetCoordinates(holder, from.Offset((to.Position - from.Position) * holder.Comp.Progress));

        if (holder.Comp.Progress < 1f)
            return;

        holder.Comp.CurrentPipe = next;
        holder.Comp.NextPipe = null;

        if (++holder.Comp.Steps % StepsPerNoise == 0)
            _audio.PlayPvs(new Robust.Shared.Audio.SoundCollectionSpecifier("VentCrawlingSounds"), holder);
    }

    private void Steer(Entity<PipeCrawlHolderComponent> holder, EntityUid crawler, MoveButtons buttons)
    {
        var wanted = GetDirections(buttons);
        var input = wanted.Count == 1 ? wanted[0] : Direction.Invalid;

        if (input != holder.Comp.LastInput || wanted.Count == 0)
            holder.Comp.ExitArmed = true;
        holder.Comp.LastInput = input;

        if (wanted.Count == 0 || _mobState.IsIncapacitated(crawler) || HasComp<StunnedComponent>(crawler))
            return;

        // With two keys held prefer turning over going straight, so corners can be taken without stopping.
        foreach (var dir in wanted.OrderBy(d => d == holder.Comp.Heading))
        {
            if (FindNeighbor(holder.Comp.CurrentPipe, dir, holder.Comp.Network) is not { } neighbor)
                continue;

            holder.Comp.NextPipe = neighbor;
            holder.Comp.Progress = 0f;
            holder.Comp.Heading = dir;
            holder.Comp.ExitArmed = false;
            return;
        }

        if (!holder.Comp.ExitArmed || input == Direction.Invalid)
            return;

        holder.Comp.ExitArmed = false;

        if (IsOpening(holder.Comp.CurrentPipe, input, holder.Comp.Network))
            Exit(holder);
    }

    private static List<Direction> GetDirections(MoveButtons buttons)
    {
        var list = new List<Direction>(4);
        if ((buttons & MoveButtons.Up) != 0)
            list.Add(Direction.North);
        if ((buttons & MoveButtons.Down) != 0)
            list.Add(Direction.South);
        if ((buttons & MoveButtons.Left) != 0)
            list.Add(Direction.West);
        if ((buttons & MoveButtons.Right) != 0)
            list.Add(Direction.East);
        return list;
    }

    #endregion

    #region Pipe topology

    public PipeCrawlNetwork? GetNetwork(EntityUid pipe)
    {
        if (HasComp<DisposalTubeComponent>(pipe))
            return PipeCrawlNetwork.Disposal;

        return GetPipeNodes(pipe).Any() ? PipeCrawlNetwork.Atmos : null;
    }

    private bool IsUsable(EntityUid pipe)
    {
        return !TerminatingOrDeleted(pipe)
               && Transform(pipe) is { Anchored: true, GridUid: not null };
    }

    public IEnumerable<PipeNode> GetPipeNodes(EntityUid uid)
    {
        if (!TryComp<NodeContainerComponent>(uid, out var nodes))
            yield break;

        foreach (var node in nodes.Nodes.Values)
        {
            if (node is PipeNode pipe)
                yield return pipe;
        }
    }

    private EntityUid? FindNeighbor(EntityUid from, Direction dir, PipeCrawlNetwork network, bool passableOnly = true)
    {
        if (network == PipeCrawlNetwork.Disposal)
            return _disposals.NextTubeFor(from, dir);

        var xform = Transform(from);
        if (xform.GridUid is not { } gridUid || !TryComp<MapGridComponent>(gridUid, out var grid))
            return null;

        var target = _map.TileIndicesFor(gridUid, grid, xform.Coordinates).Offset(dir);
        var pipeDir = ToPipeDirection(dir);

        foreach (var node in GetPipeNodes(from))
        {
            if (!node.CurrentPipeDirection.HasDirection(pipeDir))
                continue;

            var anchored = _map.GetAnchoredEntitiesEnumerator(gridUid, grid, target);
            while (anchored.MoveNext(out var other))
            {
                // Pumps, valves and filters are too narrow: only pipes and vents can be passed.
                if (passableOnly
                    && !HasComp<PipeCrawlAccessComponent>(other.Value)
                    && !HasComp<VentCrawlerTubeComponent>(other.Value))
                    continue;

                if (GetPipeNodes(other.Value).Any(o => o.CurrentPipeLayer == node.CurrentPipeLayer
                        && o.CurrentPipeDirection.HasDirection(pipeDir.GetOpposite())))
                    return other.Value;
            }
        }

        return null;
    }

    /// <summary>
    /// Whether a crawler can climb out of this pipe by pushing towards <paramref name="dir"/>,
    /// given that there is no pipe to move to that way.
    /// </summary>
    private bool IsOpening(EntityUid pipe, Direction dir, PipeCrawlNetwork network)
    {
        if (TryComp<PipeCrawlAccessComponent>(pipe, out var access) && access.Breached)
            return true;

        if (HasComp<VentCrawlerEntryComponent>(pipe))
            return !TryComp<WeldableComponent>(pipe, out var weld) || !weld.IsWelded;

        if (network == PipeCrawlNetwork.Atmos)
            // An open end has nothing attached. A pump or valve there is not an opening.
            return GetPipeNodes(pipe).Any(n => n.CurrentPipeDirection.HasDirection(ToPipeDirection(dir)))
                   && FindNeighbor(pipe, dir, network, passableOnly: false) == null;

        if (HasComp<DisposalEntryComponent>(pipe))
            return true;

        var ev = new GetDisposalsConnectableDirectionsEvent();
        RaiseLocalEvent(pipe, ref ev);
        return ev.Connectable.Contains(dir);
    }

    private static PipeDirection ToPipeDirection(Direction dir) => dir switch
    {
        Direction.North => PipeDirection.North,
        Direction.South => PipeDirection.South,
        Direction.East => PipeDirection.East,
        Direction.West => PipeDirection.West,
        _ => PipeDirection.None,
    };

    #endregion

    #region Restrictions and breathing

    private void OnAttempt<T>(Entity<PipeCrawlingComponent> ent, ref T args) where T : CancellableEntityEventArgs
    {
        args.Cancel();
    }

    private void OnInteractionAttempt(Entity<PipeCrawlingComponent> ent, ref InteractionAttemptEvent args)
    {
        args.Cancelled = true;
    }

    private void OnInhale(Entity<PipeCrawlingComponent> ent, ref InhaleLocationEvent args)
    {
        args.Gas = GetBreathable(ent) ?? args.Gas;
    }

    private void OnExhale(Entity<PipeCrawlingComponent> ent, ref ExhaleLocationEvent args)
    {
        args.Gas = GetBreathable(ent) ?? args.Gas;
    }

    private void OnGetAir(Entity<PipeCrawlingComponent> ent, ref AtmosExposedGetAirEvent args)
    {
        if (args.Handled || GetBreathable(ent) is not { } gas)
            return;

        args.Gas = gas;
        args.Handled = true;
    }

    /// <summary>Atmos pipes mean breathing whatever they carry. Disposals are just room air.</summary>
    private GasMixture? GetBreathable(Entity<PipeCrawlingComponent> ent)
    {
        if (!TryComp<PipeCrawlHolderComponent>(ent.Comp.Holder, out var holder))
            return null;

        if (holder.Network == PipeCrawlNetwork.Atmos)
            return GetPipeNodes(holder.CurrentPipe).FirstOrDefault()?.Air;

        return _atmos.GetTileMixture((ent.Comp.Holder, Transform(ent.Comp.Holder)), excite: true);
    }

    #endregion
}
