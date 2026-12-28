// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Goobstation.Shared.Mind.Components;
using Content.Server.Atmos.EntitySystems;
using Content.Server.GameTicking;
using Content.Server.Pinpointer;
using Content.Server.Shuttles.Components;
using Content.Server.Shuttles.Systems;
using Content.Shared._Goobstation.RoundEndReport;
using Content.Shared.Atmos.Components;
using Content.Shared.Bed.Cryostorage;
using Content.Shared.Body.Components;
using Content.Shared.Body.Events;
using Content.Shared.Body.Systems;
using Content.Shared.CCVar;
using Content.Shared.Cuffs.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.GameTicking;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Mind;
using Content.Shared.Mind.Components;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Objectives.Systems;
using Content.Shared.Roles;
using Content.Shared.Roles.Jobs;
using Content.Shared.SSDIndicator;
using Content.Shared.Station;
using Content.Shared.Weapons.Melee.Events;
using Robust.Shared.Configuration;

namespace Content.Server._Goobstation.RoundEndReport;

public sealed partial class RoundEndReportSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private GameTicker _ticker = default!;
    [Dependency] private SharedMindSystem _mind = default!;
    [Dependency] private SharedRoleSystem _roles = default!;
    [Dependency] private SharedJobSystem _jobs = default!;
    [Dependency] private SharedObjectivesSystem _objectives = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedStationSystem _station = default!;
    [Dependency] private SharedBloodstreamSystem _bloodstream = default!;
    [Dependency] private AtmosphereSystem _atmos = default!;
    [Dependency] private NavMapSystem _navMap = default!;
    [Dependency] private EmergencyShuttleSystem _emergency = default!;

    /// <summary>How far back damage counts towards the immediate cause of death.</summary>
    private static readonly TimeSpan CauseWindow = TimeSpan.FromMinutes(2);

    /// <summary>How long a wound can still be blamed for a death (bleeding out, suffocating in crit).</summary>
    private static readonly TimeSpan BlameWindow = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Deaths waiting for their cause. A mob can change state before the fatal damage event reaches us,
    /// so the cause is resolved on the next update.
    /// </summary>
    private readonly List<PendingDeath> _pending = new();

    private sealed record PendingDeath(
        RoundEndDeath Death,
        RoundEndBodyTrackerComponent Body,
        EntityUid Mind,
        string Victim);

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<MindContainerComponent, DamageChangedEvent>(OnDamageChanged);
        SubscribeLocalEvent<MindContainerComponent, AttackedEvent>(OnAttacked);
        SubscribeLocalEvent<MindContainerComponent, MobStateChangedEvent>(OnMobStateChanged);
        SubscribeLocalEvent<RoundEndBodyTrackerComponent, BeingGibbedEvent>(OnGibbed);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ => _pending.Clear());
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        ResolvePending();
    }

    // Post-round brawls must not rewrite anyone's history.
    private bool Tracking => _ticker.RunLevel == GameRunLevel.InRound && _cfg.GetCVar(RoundEndReportCVars.Enabled);

    #region Tracking

    /// <summary>
    /// Returns the body tracker, creating it only for mobs that belong or belonged to a player.
    /// </summary>
    private bool TryGetBody(EntityUid uid, out RoundEndBodyTrackerComponent body)
    {
        body = default!;

        if (!HasComp<MobStateComponent>(uid))
            return false;

        if (TryComp<MindContainerComponent>(uid, out var container) && container.Mind is { } mind)
        {
            body = EnsureComp<RoundEndBodyTrackerComponent>(uid);
            body.Mind = mind;
            return true;
        }

        if (!TryComp<RoundEndBodyTrackerComponent>(uid, out var existing))
            return false;

        body = existing;
        return true;
    }

    /// <summary>
    /// The mind this body still represents. Null if that player has moved on to another body.
    /// </summary>
    private EntityUid? OwnerOf(EntityUid uid, RoundEndBodyTrackerComponent body)
    {
        if (body.Mind is not { } mind || TerminatingOrDeleted(mind))
            return null;

        if (TryComp<MindLastMobComponent>(mind, out var last) && last.LastMob is { } lastMob && lastMob != uid)
            return null;

        return mind;
    }

    private void OnAttacked(EntityUid uid, MindContainerComponent component, AttackedEvent args)
    {
        if (!Tracking || !TryGetBody(uid, out var body))
            return;

        body.PendingMelee = (args.User, args.Used, _ticker.RoundDuration());
    }

    private void OnDamageChanged(EntityUid uid, MindContainerComponent component, ref DamageChangedEvent args)
    {
        if (!Tracking || args.DamageDelta is not { } delta || !TryGetBody(uid, out var body))
            return;

        var victimMind = OwnerOf(uid, body);
        var now = _ticker.RoundDuration();
        var harm = 0f;
        var healing = 0f;
        var mainType = string.Empty;
        var mainAmount = 0f;
        // Damage to a corpse is ignored, the blow that killed it this tick is not.
        var dead = TryComp<MobStateComponent>(uid, out var mobState)
                   && mobState.CurrentState == MobState.Dead
                   && body.DiedAt != now;

        foreach (var (type, value) in delta.DamageDict)
        {
            var amount = value.Float();
            if (amount < 0)
            {
                healing -= amount;
                continue;
            }

            if (amount == 0)
                continue;

            harm += amount;
            if (!dead)
                body.RecentDamage.Enqueue((now, type.ToString(), amount));

            if (amount > mainAmount)
            {
                mainAmount = amount;
                mainType = type.ToString();
            }
        }

        Prune(body, now);

        if (args.Origin is not { } origin)
            return;

        if (origin == uid)
        {
            if (harm >= 1 && !dead)
                body.LastSelfHarm = now;
            return;
        }

        // Only living beings get blamed or credited: the origin can also be a trap, a grenade and so on.
        if (!HasComp<MobStateComponent>(origin))
            return;

        EntityUid? attackerMind = _mind.TryGetMind(origin, out var originMind, out _) ? originMind : null;

        if (attackerMind != null && victimMind != null && attackerMind != victimMind)
        {
            if (!dead)
            {
                var stats = EnsureComp<RoundEndMindTrackerComponent>(attackerMind.Value);
                stats.DamageDealt += harm;
                stats.HealingDone += healing;
            }
        }

        if (dead || harm < 1)
            return;

        body.LastHit = new RoundEndHit(
            now,
            attackerMind,
            Name(origin),
            attackerMind != null && _jobs.MindTryGetJobName(attackerMind, out var job) ? job : null,
            GetWeapon(body, origin, now),
            mainType);
    }

    private string? GetWeapon(RoundEndBodyTrackerComponent body, EntityUid attacker, TimeSpan now)
    {
        if (body.PendingMelee is { } melee && melee.Attacker == attacker && melee.Time == now)
        {
            body.PendingMelee = null;
            // Unarmed attacks use the attacker as the weapon.
            return melee.Weapon == attacker || TerminatingOrDeleted(melee.Weapon) ? null : Name(melee.Weapon);
        }

        // Ranged damage does not carry the gun, so the item in the shooter's hand is the best evidence.
        return _hands.TryGetActiveItem(attacker, out var held) ? Name(held.Value) : null;
    }

    private static void Prune(RoundEndBodyTrackerComponent body, TimeSpan now)
    {
        while (body.RecentDamage.TryPeek(out var entry) && now - entry.Time > CauseWindow)
        {
            body.RecentDamage.Dequeue();
        }
    }

    private void OnMobStateChanged(EntityUid uid, MindContainerComponent component, MobStateChangedEvent args)
    {
        if (!Tracking || args.Target != uid || !TryGetBody(uid, out var body) || OwnerOf(uid, body) is not { } mind)
            return;

        var tracker = EnsureComp<RoundEndMindTrackerComponent>(mind);

        if (args.NewMobState == MobState.Dead && args.OldMobState != MobState.Dead)
            RecordDeath(uid, body, mind, tracker, false);
        else if (args.OldMobState == MobState.Dead && args.NewMobState != MobState.Dead)
            tracker.Revivals++;
    }

    private void OnGibbed(EntityUid uid, RoundEndBodyTrackerComponent body, ref BeingGibbedEvent args)
    {
        // Severed limbs raise this event too, but they are not mobs.
        if (!Tracking || !HasComp<MobStateComponent>(uid) || OwnerOf(uid, body) is not { } mind)
            return;

        var tracker = EnsureComp<RoundEndMindTrackerComponent>(mind);

        if (TryComp<MobStateComponent>(uid, out var state) && state.CurrentState == MobState.Dead && tracker.Death != null)
            tracker.Death.Gibbed = true;
        else
            RecordDeath(uid, body, mind, tracker, true);
    }

    private void RecordDeath(
        EntityUid uid,
        RoundEndBodyTrackerComponent body,
        EntityUid mind,
        RoundEndMindTrackerComponent tracker,
        bool gibbed)
    {
        var now = _ticker.RoundDuration();
        body.DiedAt = now;

        var death = new RoundEndDeath
        {
            Time = now,
            Gibbed = gibbed,
            Location = _navMap.GetNearestBeaconString(uid, true),
            OnFire = TryComp<FlammableComponent>(uid, out var flammable) && flammable.OnFire,
        };

        if (_atmos.GetContainingMixture(uid) is { } air)
        {
            death.Pressure = air.Pressure;
            death.Temperature = air.Temperature;
        }
        else
        {
            death.Pressure = 0f; // No atmosphere at all, i.e. open space.
        }

        if (TryComp<BloodstreamComponent>(uid, out var blood))
            death.BloodLevel = _bloodstream.GetBloodLevel((uid, blood));

        tracker.Death = death;
        tracker.Deaths++;
        // The environment is captured above, while the body still exists.
        _pending.Add(new PendingDeath(death, body, mind, Name(uid)));
    }

    private void ResolvePending()
    {
        foreach (var pending in _pending)
        {
            ResolveCause(pending);
        }

        _pending.Clear();
    }

    private void ResolveCause(PendingDeath pending)
    {
        var (death, body, mind, victim) = pending;
        var now = death.Time;
        Prune(body, now);

        death.ImmediateCause = body.RecentDamage
            .GroupBy(d => d.Type)
            .OrderByDescending(g => g.Sum(d => d.Amount))
            .Select(g => g.Key)
            .FirstOrDefault();

        if (body.LastHit is { } hit && now - hit.Time <= BlameWindow)
        {
            death.Killer = hit.Attacker;
            death.KillerJob = hit.AttackerJob;
            death.Weapon = hit.Weapon;
            if (hit.Type != death.ImmediateCause)
                death.UnderlyingCause = hit.Type;

            if (hit.AttackerMind is { } killer && killer != mind && !TerminatingOrDeleted(killer))
                EnsureComp<RoundEndMindTrackerComponent>(killer).Victims[mind] = victim;
        }
        else if (body.LastSelfHarm is { } self && now - self <= BlameWindow)
        {
            death.SelfInflicted = true;
        }
    }

    #endregion

    #region Report

    /// <summary>
    /// Builds the report for one mind. Never throws: a broken objective must not take down the round-end screen.
    /// </summary>
    public RoundEndPlayerReport? BuildReport(EntityUid mindId, MindComponent mind, EntityUid? lastMob, bool connected)
    {
        if (!_cfg.GetCVar(RoundEndReportCVars.Enabled))
            return null;

        try
        {
            ResolvePending();

            var report = new RoundEndPlayerReport { Disconnected = !connected };
            var showKillers = _cfg.GetCVar(RoundEndReportCVars.ShowKillers);

            if (TryComp<RoundEndMindTrackerComponent>(mindId, out var tracker))
            {
                report.Deaths = tracker.Deaths;
                report.Revivals = tracker.Revivals;
                report.DamageDealt = tracker.DamageDealt;
                report.HealingDone = tracker.HealingDone;
                report.Death = tracker.Death;

                if (showKillers)
                    report.Victims = tracker.Victims.Values.ToList();
                else if (report.Death is { } hidden)
                    hidden.Killer = hidden.KillerJob = hidden.Weapon = null;
            }

            FillState(report, lastMob);

            var roles = _roles.MindGetAllRoleInfo(mindId);
            report.Jobs = roles.Where(r => !r.Antagonist).Select(r => r.Prototype).ToList();
            report.AntagRoles = roles
                .Where(r => r.Antagonist)
                .Select(r => Loc.GetString(r.Name))
                .Distinct()
                .ToList();

            FillObjectives(report, mindId, mind);
            return report;
        }
        catch (Exception e)
        {
            Log.Error($"Failed to build round end report for {ToPrettyString(mindId)}: {e}");
            return null;
        }
    }

    private void FillState(RoundEndPlayerReport report, EntityUid? lastMob)
    {
        if (lastMob is not { } mob)
            return;

        if (TerminatingOrDeleted(mob))
        {
            // Deletion alone proves nothing (cryo cleanup, admin actions), so require a recorded death.
            if (report.Death != null)
                report.Condition = RoundEndCondition.Destroyed;
            return;
        }

        if (TryComp<MobStateComponent>(mob, out var state))
        {
            report.Condition = state.CurrentState switch
            {
                MobState.Alive => RoundEndCondition.Alive,
                MobState.Critical => RoundEndCondition.Critical,
                MobState.Dead => RoundEndCondition.Dead,
                _ => RoundEndCondition.Unknown,
            };
        }

        report.Detained = TryComp<CuffableComponent>(mob, out var cuffs) && cuffs.CuffedHandCount > 0;
        report.Disconnected |= TryComp<SSDIndicatorComponent>(mob, out var ssd) && ssd.IsSSD;

        var map = Transform(mob).MapUid;
        var onCentcomm = false;
        var query = EntityQueryEnumerator<StationCentcommComponent>();
        while (query.MoveNext(out var centcomm))
        {
            onCentcomm |= map != null && centcomm.MapEntity == map;
        }

        if (HasComp<CryostorageContainedComponent>(mob))
            report.Whereabouts = RoundEndWhereabouts.Cryosleep;
        else if (onCentcomm || _emergency.IsTargetEscaping(mob))
            report.Whereabouts = RoundEndWhereabouts.Evacuated;
        else if (_station.GetOwningStation(mob) != null)
            report.Whereabouts = RoundEndWhereabouts.Station;
        else
            report.Whereabouts = RoundEndWhereabouts.OffStation;
    }

    private void FillObjectives(RoundEndPlayerReport report, EntityUid mindId, MindComponent mind)
    {
        // Respects the same switch as the vanilla greentext.
        var showResult = _cfg.GetCVar(CCVars.GameShowGreentext);

        foreach (var objective in mind.Objectives)
        {
            try
            {
                if (_objectives.GetInfo(objective, mindId, mind) is not { } info)
                    continue;

                report.Objectives.Add(new RoundEndObjective
                {
                    Title = info.Title,
                    Description = info.Description,
                    Progress = showResult ? Math.Clamp(info.Progress, 0f, 1f) : null,
                });
            }
            catch (Exception e)
            {
                Log.Error($"Failed to read objective {ToPrettyString(objective)}: {e}");
            }
        }
    }

    #endregion
}
