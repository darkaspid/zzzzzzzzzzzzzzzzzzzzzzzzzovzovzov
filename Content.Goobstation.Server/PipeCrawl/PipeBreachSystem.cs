// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Goobstation.Shared.PipeCrawl;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Disposal.Tube;
using Content.Server.Disposal.Unit;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.DoAfter;
using Content.Shared.Examine;
using Content.Goobstation.Maths.FixedPoint;
using Content.Shared.Popups;
using Content.Shared.SubFloor;
using Content.Shared.Tools;
using Content.Shared.Tools.Components;
using Content.Shared.Tools.Systems;
using Content.Shared.Verbs;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Goobstation.Server.PipeCrawl;

/// <summary>
/// Cutting pipes open, welding them shut and everything that happens because of the hole.
/// </summary>
public sealed partial class PipeBreachSystem : EntitySystem
{
    [Dependency] private AtmosphereSystem _atmos = default!;
    [Dependency] private DamageableSystem _damageable = default!;
    [Dependency] private DisposableSystem _disposable = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private PipeCrawlSystem _crawl = default!;
    [Dependency] private SharedAppearanceSystem _appearance = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private SharedDoAfterSystem _doAfter = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedToolSystem _tool = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private static readonly ProtoId<ToolQualityPrototype> WeldingQuality = "Welding";
    private const float KnockRange = 1.5f;
    private const float SweepDamage = 8f;
    private static readonly TimeSpan LeakInterval = TimeSpan.FromSeconds(1);

    private TimeSpan _nextLeak;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<PipeCrawlAccessComponent, GetVerbsEvent<AlternativeVerb>>(OnAlternativeVerbs);
        SubscribeLocalEvent<PipeCrawlAccessComponent, ExaminedEvent>(OnExamined);
        SubscribeLocalEvent<PipeCrawlAccessComponent, PipeBreachDoAfterEvent>(OnBreached);
        SubscribeLocalEvent<PipeCrawlAccessComponent, PipeSealDoAfterEvent>(OnSealed);
        SubscribeLocalEvent<PipeCrawlAccessComponent, PipeEnterDoAfterEvent>(OnEnter);
        SubscribeLocalEvent<PipeCrawlAccessComponent, PipePullOutDoAfterEvent>(OnPulledOut);
    }

    private void OnAlternativeVerbs(Entity<PipeCrawlAccessComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract || !IsExposed(ent))
            return;

        var user = args.User;
        var welder = args.Using is { } used && _tool.HasQuality(used, WeldingQuality) ? used : (EntityUid?) null;

        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("pipecrawl-verb-knock"),
            Act = () => Knock(ent, user),
        });

        if (welder is { } tool)
        {
            args.Verbs.Add(new AlternativeVerb
            {
                Text = Loc.GetString(ent.Comp.Breached ? "pipecrawl-verb-seal" : "pipecrawl-verb-breach"),
                Priority = 1,
                Act = () => _tool.UseTool(tool,
                    user,
                    ent.Owner,
                    ent.Comp.Breached ? ent.Comp.SealTime : ent.Comp.BreachTime,
                    WeldingQuality,
                    ent.Comp.Breached ? new PipeSealDoAfterEvent() : new PipeBreachDoAfterEvent(),
                    ent.Comp.FuelCost),
            });
        }

        if (!ent.Comp.Breached)
            return;

        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("pipecrawl-verb-enter"),
            Priority = 2,
            Act = () =>
            {
                if (!_crawl.CanEnter(ent, user))
                    return;

                var time = HasComp<Content.Shared._Starlight.VentCrawling.VentCrawlerComponent>(user) ? 1.5f : 4f;
                StartDoAfter(user, time, new PipeEnterDoAfterEvent(), ent);
            },
        });

        if (GetOccupants(ent, 0.5f).Any())
        {
            args.Verbs.Add(new AlternativeVerb
            {
                Text = Loc.GetString("pipecrawl-verb-pull"),
                Act = () => StartDoAfter(user, 4f, new PipePullOutDoAfterEvent(), ent),
            });
        }
    }

    private void StartDoAfter(EntityUid user, float seconds, DoAfterEvent ev, EntityUid pipe)
    {
        _doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, user, seconds, ev, pipe, pipe)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
        });
    }

    private void OnExamined(Entity<PipeCrawlAccessComponent> ent, ref ExaminedEvent args)
    {
        if (ent.Comp.Breached)
            args.PushMarkup(Loc.GetString("pipecrawl-examine-breached"));
    }

    private void OnBreached(Entity<PipeCrawlAccessComponent> ent, ref PipeBreachDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled || ent.Comp.Breached || !IsExposed(ent))
            return;

        args.Handled = true;
        SetBreached(ent, true);
        _popup.PopupEntity(Loc.GetString("pipecrawl-breached"), ent);
    }

    private void OnSealed(Entity<PipeCrawlAccessComponent> ent, ref PipeSealDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled || !ent.Comp.Breached)
            return;

        args.Handled = true;
        SetBreached(ent, false);
        _popup.PopupEntity(Loc.GetString("pipecrawl-sealed"), ent);
    }

    private void OnEnter(Entity<PipeCrawlAccessComponent> ent, ref PipeEnterDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled)
            return;

        args.Handled = _crawl.TryEnter(ent, args.User);
    }

    private void OnPulledOut(Entity<PipeCrawlAccessComponent> ent, ref PipePullOutDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled || !ent.Comp.Breached)
            return;

        args.Handled = true;
        foreach (var holder in GetOccupants(ent, 0.5f).ToList())
        {
            _crawl.Exit(holder);
        }
    }

    private void SetBreached(Entity<PipeCrawlAccessComponent> ent, bool breached)
    {
        ent.Comp.Breached = breached;
        Dirty(ent);
        _appearance.SetData(ent, PipeCrawlVisuals.Breached, breached);
    }

    /// <summary>Anchored and not hidden under floor tiles.</summary>
    private bool IsExposed(EntityUid pipe)
    {
        return Transform(pipe).Anchored
               && _crawl.GetNetwork(pipe) != null
               && (!TryComp<SubFloorHideComponent>(pipe, out var hide) || !hide.IsUnderCover);
    }

    private IEnumerable<Entity<PipeCrawlHolderComponent>> GetOccupants(EntityUid pipe, float range)
    {
        var origin = _transform.GetMapCoordinates(pipe);
        var network = _crawl.GetNetwork(pipe);
        var query = EntityQueryEnumerator<PipeCrawlHolderComponent>();

        while (query.MoveNext(out var uid, out var holder))
        {
            var position = _transform.GetMapCoordinates(uid);
            if (holder.Network == network
                && position.MapId == origin.MapId
                && (position.Position - origin.Position).Length() <= range)
                yield return (uid, holder);
        }
    }

    private void Knock(Entity<PipeCrawlAccessComponent> ent, EntityUid user)
    {
        _audio.PlayPvs(ent.Comp.KnockSound, ent);
        _popup.PopupEntity(Loc.GetString("pipecrawl-knock"), ent, user);

        foreach (var holder in GetOccupants(ent, KnockRange))
        {
            if (holder.Comp.Slot.ContainedEntity is { } crawler)
                _popup.PopupEntity(Loc.GetString("pipecrawl-knock-inside"), holder, crawler, PopupType.LargeCaution);
        }
    }

    public override void Update(float frameTime)
    {
        UpdateDisposals();

        if (_timing.CurTime < _nextLeak)
            return;

        _nextLeak = _timing.CurTime + LeakInterval;

        var query = EntityQueryEnumerator<PipeCrawlAccessComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var access, out var xform))
        {
            if (access.Breached && xform.Anchored)
                Leak((uid, access), xform);
        }
    }

    private void Leak(Entity<PipeCrawlAccessComponent> ent, TransformComponent xform)
    {
        if (_crawl.GetPipeNodes(ent).FirstOrDefault() is not { } node
            || _atmos.GetTileMixture((ent.Owner, xform), excite: true) is not { } tile)
            return;

        var pipe = node.Air;
        if (pipe.Pressure <= tile.Pressure)
            return;

        _atmos.Merge(tile, pipe.RemoveRatio(ent.Comp.LeakRatio));
    }

    private void UpdateDisposals()
    {
        // Flushed garbage drags along anyone crawling in its way.
        var crawlers = EntityQueryEnumerator<PipeCrawlHolderComponent>();
        while (crawlers.MoveNext(out var uid, out var holder))
        {
            if (holder.Network != PipeCrawlNetwork.Disposal
                || holder.Slot.ContainedEntity is not { } crawler
                || GetFlush(holder.CurrentPipe) is not { } flush)
                continue;

            Sweep((uid, holder), crawler, flush);
        }

        // Garbage may fall out of the hole.
        var pipes = EntityQueryEnumerator<PipeCrawlAccessComponent, DisposalTubeComponent>();
        while (pipes.MoveNext(out var uid, out var access, out _))
        {
            if (!access.Breached || GetFlush(uid) is not { } flush || access.LastSpillRoll == flush.Owner)
                continue;

            access.LastSpillRoll = flush.Owner;
            if (_random.Prob(access.SpillChance))
                _disposable.ExitDisposals(flush, flush.Comp);
        }
    }

    private Entity<DisposalHolderComponent>? GetFlush(EntityUid tube)
    {
        if (!TryComp<DisposalTubeComponent>(tube, out var comp) || comp.Contents == null)
            return null;

        foreach (var content in comp.Contents.ContainedEntities)
        {
            if (TryComp<DisposalHolderComponent>(content, out var holder) && !holder.IsExitingDisposals)
                return (content, holder);
        }

        return null;
    }

    private void Sweep(Entity<PipeCrawlHolderComponent> holder, EntityUid crawler, Entity<DisposalHolderComponent> flush)
    {
        _crawl.Exit(holder);

        if (!_container.Insert(crawler, flush.Comp.Container))
            return;

        EnsureComp<BeingDisposedComponent>(crawler).Holder = flush;
        _damageable.TryChangeDamage(crawler,
            new DamageSpecifier { DamageDict = { { "Blunt", FixedPoint2.New(SweepDamage) } } });
        _popup.PopupEntity(Loc.GetString("pipecrawl-swept"), flush, crawler, PopupType.LargeCaution);
    }
}
