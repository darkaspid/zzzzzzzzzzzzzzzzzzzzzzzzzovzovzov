// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using System.Numerics;
using Content.Server.Popups;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Server.Shuttles.Systems;
using Content.Shared._Goobstation.StrategicLaunchers;
using Content.Shared._Mono.ShipGuns;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Damage.Components;
using Content.Shared.Projectiles;
using Content.Shared.Emag.Systems;
using Content.Shared.Emp;
using Content.Shared.Eye.Blinding.Systems;
using Content.Shared.Interaction;
using Content.Shared.Power;
using Content.Shared.Shuttles.BUIStates;
using Content.Shared.Shuttles.Components;
using Content.Shared.StatusEffect;
using Content.Shared.UserInterface;
using Robust.Server.GameObjects;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Goobstation.StrategicLaunchers;

public sealed partial class KuvSystem : EntitySystem
{
    [Dependency] UserInterfaceSystem _ui = default!;
    [Dependency] SharedTransformSystem _xform = default!;
    [Dependency] PowerReceiverSystem _power = default!;
    [Dependency] StrategicLauncherSystem _launcher = default!;
    [Dependency] ShuttleConsoleSystem _shuttle = default!;
    [Dependency] PopupSystem _popup = default!;
    [Dependency] IGameTiming _timing = default!;
    [Dependency] ItemSlotsSystem _itemSlots = default!;
    [Dependency] SharedContainerSystem _container = default!;
    [Dependency] DamageableSystem _damageable = default!;
    [Dependency] StatusEffectsSystem _oldStatus = default!;
    [Dependency] IRobustRandom _random = default!;
    [Dependency] EntityLookupSystem _lookup = default!;
    [Dependency] IPrototypeManager _proto = default!;
    [Dependency] Content.Server.Temperature.Systems.TemperatureSystem _temperature = default!;
    [Dependency] Content.Server.Atmos.EntitySystems.FlammableSystem _flammable = default!;
    [Dependency] Content.Server.Explosion.EntitySystems.ExplosionSystem _explosion = default!;
    [Dependency] Content.Shared.Emp.SharedEmpSystem _emp = default!;

    private float _updateAccumulator;
    private float _autoPvoAccumulator;
    private const float UpdateInterval = 0.5f;

    /// <summary>
    /// Per-grid cooling snapshot used by servers and consoles.
    /// </summary>
    private readonly Dictionary<EntityUid, GridCooling> _gridCooling = new();

    private sealed partial class GridCooling
    {
        public bool HasCooling;
        public float CapacityMultiplier = 1f;
        public float CooldownReduction;
        public float HeatDissipation = 4f;
        public bool ConsumesCoolant;
        public bool RevealsWithSteam;
        public string Status = "kuv-cooling-none";
    }

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<KuvServerComponent, MapInitEvent>(OnServerMapInit);
        SubscribeLocalEvent<KuvConsoleComponent, MapInitEvent>(OnConsoleMapInit);
        SubscribeLocalEvent<ManualGunnerPostComponent, MapInitEvent>(OnManualPostMapInit);
        SubscribeLocalEvent<KuvServerComponent, EmpPulseEvent>(OnServerEmp);
        SubscribeLocalEvent<KuvConsoleComponent, EmpPulseEvent>(OnConsoleEmp);
        SubscribeLocalEvent<KuvServerComponent, GotEmaggedEvent>(OnServerEmag);
        SubscribeLocalEvent<KuvConsoleComponent, GotEmaggedEvent>(OnConsoleEmag);
        SubscribeLocalEvent<KuvServerComponent, ComponentShutdown>(OnServerShutdown);
        SubscribeLocalEvent<KuvConsoleComponent, ComponentShutdown>(OnConsoleShutdown);

        SubscribeLocalEvent<KuvConsoleComponent, KuvSelectLauncherMessage>(OnSelectLauncher);
        SubscribeLocalEvent<KuvConsoleComponent, KuvSelectAllMessage>(OnSelectAll);
        SubscribeLocalEvent<KuvConsoleComponent, KuvSetModeMessage>(OnSetMode);
        SubscribeLocalEvent<KuvConsoleComponent, KuvFireMessage>(OnFireMessage);
        SubscribeLocalEvent<KuvConsoleComponent, KuvCursorMessage>(OnCursorMessage);
        SubscribeLocalEvent<KuvConsoleComponent, KuvWaypointMessage>(OnWaypointMessage);
        SubscribeLocalEvent<KuvConsoleComponent, KuvAuthMessage>(OnAuthMessage);
        SubscribeLocalEvent<KuvConsoleComponent, KuvRefreshMessage>(OnRefreshMessage);
        SubscribeLocalEvent<KuvConsoleComponent, KuvMirageMessage>(OnMirageMessage);
    }

    private void OnServerMapInit(EntityUid uid, KuvServerComponent comp, MapInitEvent args)
    {
        EnsureComp<ItemSlotsComponent>(uid);
        for (var i = 1; i <= comp.UpgradeSlots; i++)
        {
            var id = $"board{i}";
            if (_itemSlots.TryGetSlot(uid, id, out _))
                continue;

            _itemSlots.AddItemSlot(uid, id, new ItemSlot
            {
                Name = "kuv-server-board-slot",
                Swap = false,
                Whitelist = new Content.Shared.Whitelist.EntityWhitelist
                {
                    Components = new[] { "KuvUpgradeBoard" },
                },
            });
        }

        comp.ConnectedGrid = Transform(uid).GridUid;
    }

    private void OnManualPostMapInit(EntityUid uid, ManualGunnerPostComponent comp, MapInitEvent args)
    {
        if (!TryComp<KuvConsoleComponent>(uid, out var console))
            return;

        console.PowerIndependent = true;
        console.EmpImmune = true;
    }

    private void OnConsoleMapInit(EntityUid uid, KuvConsoleComponent comp, MapInitEvent args)
    {
        if (comp.Kind == KuvConsoleKind.ManualPost)
        {
            comp.PowerIndependent = true;
            comp.EmpImmune = true;
            comp.Mode = KuvFireMode.Manual;
        }
        else if (comp.Kind == KuvConsoleKind.ArsenalVrreb)
        {
            comp.Mode = KuvFireMode.AutoPvo;
        }
        else if (comp.Kind == KuvConsoleKind.BastionStandard || comp.Kind == KuvConsoleKind.BastionPro)
        {
            comp.Mode = KuvFireMode.Indirect;
        }
    }

    private void OnServerShutdown(EntityUid uid, KuvServerComponent comp, ComponentShutdown args)
    {
        foreach (var console in comp.Consoles)
        {
            if (TryComp<KuvConsoleComponent>(console, out var consoleComp) && consoleComp.ConnectedServer == uid)
                consoleComp.ConnectedServer = null;
        }
        comp.Consoles.Clear();
        comp.Launchers.Clear();
    }

    private void OnConsoleShutdown(EntityUid uid, KuvConsoleComponent comp, ComponentShutdown args)
    {
        if (comp.ConnectedServer is { } server && TryComp<KuvServerComponent>(server, out var serverComp))
            serverComp.Consoles.Remove(uid);
    }

    private void OnServerEmp(EntityUid uid, KuvServerComponent comp, ref EmpPulseEvent args)
    {
        if (comp.ImmuneToEmp || comp.Kind == KuvServerKind.OmegaAi)
            return;

        var duration = comp.Kind switch
        {
            KuvServerKind.Aegis => TimeSpan.FromSeconds(8),
            KuvServerKind.VectorP => TimeSpan.FromSeconds(4),
            KuvServerKind.BastionM4 => TimeSpan.FromSeconds(5),
            _ => args.Duration,
        };

        var until = _timing.CurTime + duration;
        if (until > comp.EmpDisabledUntil)
            comp.EmpDisabledUntil = until;

        args.Affected = true;
        args.Disabled = true;
        UpdateAllConsolesForServer(uid);
    }

    private void OnConsoleEmp(EntityUid uid, KuvConsoleComponent comp, ref EmpPulseEvent args)
    {
        if (comp.EmpImmune || comp.Kind == KuvConsoleKind.ManualPost)
            return;

        var duration = args.Duration;
        if (comp.Kind == KuvConsoleKind.Rubilnik)
            duration *= 0.1;

        var until = _timing.CurTime + duration;
        if (until > comp.EmpDisabledUntil)
            comp.EmpDisabledUntil = until;

        args.Affected = true;
        args.Disabled = true;
        UpdateUiState(uid, comp);
    }

    private void OnServerEmag(EntityUid uid, KuvServerComponent comp, ref GotEmaggedEvent args)
    {
        if (args.Handled)
            return;

        switch (comp.Kind)
        {
            case KuvServerKind.OmegaAi:
                return;
            case KuvServerKind.Aegis:
                comp.Emagged = true;
                comp.IffInverted = true;
                break;
            case KuvServerKind.VectorP:
                comp.Emagged = true;
                break;
            case KuvServerKind.SpektrS:
                comp.Emagged = true;
                comp.BurnedOut = true;
                comp.EmpDisabledUntil = _timing.CurTime + TimeSpan.FromMinutes(5);
                break;
            case KuvServerKind.BastionM4:
                comp.DualCoreIsolated = true;
                comp.Emagged = true;
                break;
            default:
                comp.Emagged = true;
                break;
        }

        args.Handled = true;
    }

    private void OnConsoleEmag(EntityUid uid, KuvConsoleComponent comp, ref GotEmaggedEvent args)
    {
        if (args.Handled)
            return;

        if (comp.Kind == KuvConsoleKind.Rubilnik || comp.Kind == KuvConsoleKind.ManualPost)
            return;

        if (comp.Kind == KuvConsoleKind.ArsenalStealth)
        {
            // Operator receives a protective shock: 35 burn + 15 s blindness.
            var burn = new DamageSpecifier();
            if (_proto.TryIndex<Content.Shared.Damage.Prototypes.DamageTypePrototype>("Heat", out var burnType))
                burn = new DamageSpecifier(burnType, 35f);
            if (burn.GetTotal() > 0f)
                _damageable.TryChangeDamage(args.UserUid, burn, true);

            if (HasComp<StatusEffectsComponent>(args.UserUid))
            {
                _oldStatus.TryAddStatusEffect<Content.Shared.Eye.Blinding.Components.TemporaryBlindnessComponent>(
                    args.UserUid,
                    TemporaryBlindnessSystem.BlindingStatusEffect,
                    TimeSpan.FromSeconds(15),
                    true);
            }
        }

        comp.Emagged = true;
        args.Handled = true;
    }

    // ---------------------------------------------------------------------
    // Message handlers
    // ---------------------------------------------------------------------

    private void OnSelectLauncher(EntityUid uid, KuvConsoleComponent comp, KuvSelectLauncherMessage args)
    {
        var launcherUid = GetEntity(args.Launcher);
        if (!Exists(launcherUid) || !TryComp<StrategicLauncherComponent>(launcherUid, out var launcher))
        {
            UpdateUiState(uid, comp);
            return;
        }

        if (!ConsoleAllowsCaliber(comp.Kind, launcher.Caliber) || !CanControlLauncher(uid, comp, launcherUid))
        {
            UpdateUiState(uid, comp);
            return;
        }

        if (args.Selected)
        {
            if (comp.SelectedLaunchers.Count >= StrategicConsoleInfo.MaxGroups(comp.Kind))
            {
                _popup.PopupEntity(Loc.GetString("kuv-popup-group-limit",
                    ("limit", StrategicConsoleInfo.MaxGroups(comp.Kind))), uid, args.Actor);
                UpdateUiState(uid, comp);
                return;
            }
            comp.SelectedLaunchers.Add(launcherUid);
        }
        else
        {
            comp.SelectedLaunchers.Remove(launcherUid);
        }

        UpdateUiState(uid, comp);
    }

    private void OnSelectAll(EntityUid uid, KuvConsoleComponent comp, KuvSelectAllMessage args)
    {
        if (args.Selected)
        {
            var limit = StrategicConsoleInfo.MaxGroups(comp.Kind);
            foreach (var launcherUid in GetControllableLaunchers(uid, comp))
            {
                if (comp.SelectedLaunchers.Count >= limit)
                    break;
                comp.SelectedLaunchers.Add(launcherUid);
            }
        }
        else
        {
            comp.SelectedLaunchers.Clear();
        }

        UpdateUiState(uid, comp);
    }

    private void OnSetMode(EntityUid uid, KuvConsoleComponent comp, KuvSetModeMessage args)
    {
        if (!ModeAllowed(comp.Kind, args.Mode))
        {
            UpdateUiState(uid, comp);
            return;
        }

        if (args.Mode != KuvFireMode.Manual && IsDegraded(comp) && comp.Kind != KuvConsoleKind.ManualPost)
        {
            _popup.PopupEntity(Loc.GetString("kuv-popup-degraded-manual-only"), uid, args.Actor);
            UpdateUiState(uid, comp);
            return;
        }

        comp.Mode = args.Mode;
        UpdateUiState(uid, comp);
    }

    private void OnCursorMessage(EntityUid uid, KuvConsoleComponent comp, KuvCursorMessage args)
    {
        var mapCoords = _xform.ToMapCoordinates(GetCoordinates(args.Coordinates));
        comp.CursorTarget = mapCoords;
        comp.LastCursorTime = _timing.CurTime;
    }

    private void OnWaypointMessage(EntityUid uid, KuvConsoleComponent comp, KuvWaypointMessage args)
    {
        if (!SupportsWaypoints(comp.Kind))
        {
            UpdateUiState(uid, comp);
            return;
        }

        if (args.Action == KuvWaypointAction.Clear)
        {
            comp.Waypoints.Clear();
        }
        else if (args.Coordinates is { } netCoords)
        {
            if (comp.Waypoints.Count >= 8)
                comp.Waypoints.RemoveAt(0);
            comp.Waypoints.Add(_xform.ToMapCoordinates(GetCoordinates(netCoords)));
        }

        UpdateUiState(uid, comp);
    }

    private void OnAuthMessage(EntityUid uid, KuvConsoleComponent comp, KuvAuthMessage args)
    {
        if (!SupportsTwoKey(comp.Kind))
            return;

        if (comp.AuthUsers.Contains(args.Actor))
            comp.AuthUsers.Remove(args.Actor);
        else
            comp.AuthUsers.Add(args.Actor);

        comp.AuthExpiry = _timing.CurTime + TimeSpan.FromSeconds(90);
        UpdateUiState(uid, comp);
    }

    private void OnRefreshMessage(EntityUid uid, KuvConsoleComponent comp, KuvRefreshMessage args)
    {
        RefreshConnections();
        UpdateUiState(uid, comp);
    }

    private void OnMirageMessage(EntityUid uid, KuvConsoleComponent comp, KuvMirageMessage args)
    {
        if (!StrategicConsoleInfo.SupportsMirage(comp.Kind))
            return;

        if (!TryTriggerNearbyMirage(uid, comp))
        {
            _popup.PopupEntity(Loc.GetString("kuv-popup-no-mirage"), uid, args.Actor);
        }

        UpdateUiState(uid, comp);
    }

    private void OnFireMessage(EntityUid uid, KuvConsoleComponent comp, KuvFireMessage args)
    {
        var target = _xform.ToMapCoordinates(GetCoordinates(args.Coordinates));
        comp.CursorTarget = target;
        comp.LastCursorTime = _timing.CurTime;

        if (args.CursorOnly)
            return;

        if (!IsConsolePowered(uid, comp))
        {
            _popup.PopupEntity(Loc.GetString("kuv-popup-no-power"), uid, args.Actor);
            UpdateUiState(uid, comp);
            return;
        }

        if (_timing.CurTime < comp.EmpDisabledUntil || HasComp<EmpDisabledComponent>(uid) && comp.EmpDisabledUntil > _timing.CurTime)
        {
            _popup.PopupEntity(Loc.GetString("kuv-popup-console-emp"), uid, args.Actor);
            UpdateUiState(uid, comp);
            return;
        }

        KuvServerComponent? server = null;
        EntityUid? serverUid = null;
        if (comp.ConnectedServer is { } serverEntity && TryComp<KuvServerComponent>(serverEntity, out server))
        {
            serverUid = serverEntity;
            var error = ServerBlockReason(serverEntity, server);
            if (error != null)
            {
                _popup.PopupEntity(Loc.GetString(error), uid, args.Actor);
                UpdateUiState(uid, comp);
                return;
            }
        }
        else if (comp.Kind == KuvConsoleKind.ManualPost)
        {
            server = null;
        }
        else if (IsDegraded(comp) && comp.Mode != KuvFireMode.Manual)
        {
            _popup.PopupEntity(Loc.GetString("kuv-popup-degraded-manual-only"), uid, args.Actor);
            UpdateUiState(uid, comp);
            return;
        }

        if (!ModeAllowed(comp.Kind, comp.Mode))
        {
            _popup.PopupEntity(Loc.GetString("kuv-popup-mode-not-allowed"), uid, args.Actor);
            UpdateUiState(uid, comp);
            return;
        }

        var targets = comp.SelectedLaunchers
            .Where(l => Exists(l) && TryComp<StrategicLauncherComponent>(l, out _) && CanControlLauncher(uid, comp, l))
            .ToList();

        if (targets.Count == 0)
        {
            _popup.PopupEntity(Loc.GetString("kuv-popup-no-launchers"), uid, args.Actor);
            UpdateUiState(uid, comp);
            return;
        }

        // Two-key authorization uses distinct authenticated operators.
        var authReady = TwoKeyReady(uid, comp);
        var firedAny = false;
        var focus = comp.Mode == KuvFireMode.FocusSalvo;

        foreach (var launcherUid in targets)
        {
            if (!TryComp<StrategicLauncherComponent>(launcherUid, out var launcherComp))
                continue;

            if (!ConsoleAllowsCaliber(comp.Kind, launcherComp.Caliber))
                continue;

            var (cooldownMult, spreadMult) = GetFireMultipliers(uid, comp, server, launcherUid, target);

            if (!_launcher.TryFire(launcherUid, target, out var reason, uid, comp,
                    cooldownMult, spreadMult, authReady))
            {
                if (!firedAny)
                    _popup.PopupEntity(Loc.GetString(reason ?? "kuv-popup-fire-failed"), uid, args.Actor);
                if (!focus)
                    break;
                continue;
            }

            firedAny = true;

            if (server != null && serverUid != null)
            {
                server.Heat += 18f * MathF.Max(0.5f, server.BaseHeatGeneration / 0.25f);
                if (comp.Kind == KuvConsoleKind.BastionStandard && authReady)
                {
                    // Two-operator bonus.
                    launcherComp.NextFire -= TimeSpan.FromSeconds(1.5);
                }
            }

            if (!focus)
                break;
        }

        if (firedAny)
        {
            // Consume two-key authorisation after a nuclear launch.
            comp.AuthUsers.Clear();
        }

        UpdateUiState(uid, comp);
    }

    // ---------------------------------------------------------------------
    // Connection / registration
    // ---------------------------------------------------------------------

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        _updateAccumulator += frameTime;
        _autoPvoAccumulator += frameTime;

        if (_updateAccumulator >= UpdateInterval)
        {
            _updateAccumulator = 0f;
            RefreshConnections();
            UpdateCoolingCache();
            UpdateServers(frameTime: 0.5f);
            UpdateConsoles();
        }

        if (_autoPvoAccumulator >= 2f)
        {
            _autoPvoAccumulator = 0f;
            RunAutoPvo();
        }
    }

    private void RefreshConnections()
    {
        // Reset registries.
        var serverQuery = EntityQueryEnumerator<KuvServerComponent, TransformComponent>();
        while (serverQuery.MoveNext(out var serverUid, out var server, out var serverXform))
        {
            server.ConnectedGrid = serverXform.GridUid;
            server.Launchers.Clear();
            server.Consoles.Clear();
        }

        var consoleQuery = EntityQueryEnumerator<KuvConsoleComponent, TransformComponent>();
        while (consoleQuery.MoveNext(out var consoleUid, out var console, out var consoleXform))
        {
            console.ConnectedServer = null;

            if (console.Kind == KuvConsoleKind.ManualPost)
                continue;

            EntityUid? best = null;
            var bestDist = float.MaxValue;
            var scan = EntityQueryEnumerator<KuvServerComponent, TransformComponent>();
            while (scan.MoveNext(out var serverUid, out var server, out var serverXform))
            {
                if (serverXform.GridUid == null || serverXform.GridUid != consoleXform.GridUid)
                    continue;

                if (server.Consoles.Count >= EffectiveMaxConsoles(serverUid, server))
                    continue;

                var dist = Vector2.Distance(_xform.GetWorldPosition(consoleUid), _xform.GetWorldPosition(serverUid));
                if (dist >= bestDist)
                    continue;

                bestDist = dist;
                best = serverUid;
            }

            if (best is { } chosen && TryComp<KuvServerComponent>(chosen, out var chosenComp))
            {
                console.ConnectedServer = chosen;
                chosenComp.Consoles.Add(consoleUid);
            }
        }

        var launcherQuery = EntityQueryEnumerator<StrategicLauncherComponent, TransformComponent>();
        var launchers = new List<(EntityUid Uid, TransformComponent Xform)>();
        while (launcherQuery.MoveNext(out var launcherUid, out _, out var launcherXform))
            launchers.Add((launcherUid, launcherXform));

        var serverScan = EntityQueryEnumerator<KuvServerComponent, TransformComponent>();
        while (serverScan.MoveNext(out var serverUid, out var server, out var serverXform))
        {
            if (serverXform.GridUid == null)
                continue;

            var max = EffectiveMaxLaunchers(serverUid, server);
            var candidates = launchers
                .Where(l => l.Xform.GridUid == serverXform.GridUid)
                .OrderBy(l => Vector2.Distance(_xform.GetWorldPosition(serverUid), _xform.GetWorldPosition(l.Uid)))
                .Take(max);

            foreach (var (launcherUid, _) in candidates)
                server.Launchers.Add(launcherUid);
        }
    }

    private void UpdateServers(float frameTime)
    {
        var serverQuery = EntityQueryEnumerator<KuvServerComponent, TransformComponent>();
        while (serverQuery.MoveNext(out var serverUid, out var server, out var serverXform))
        {
            var gridUid = serverXform.GridUid;
            GridCooling cooling;
            if (gridUid is { } grid && _gridCooling.TryGetValue(grid, out var cached))
                cooling = cached;
            else
                cooling = new GridCooling();

            // Upgrade boards.
            var boardSpread = 0f;
            var boardTraverse = 0f;
            var boardCooldown = 0f;
            var boardHeat = 0f;
            for (var i = 1; i <= server.UpgradeSlots; i++)
            {
                if (!_itemSlots.TryGetSlot(serverUid, $"board{i}", out var slot) || slot.Item is not { } boardItem)
                    continue;
                if (!TryComp<KuvUpgradeBoardComponent>(boardItem, out var board))
                    continue;
                boardSpread += board.SpreadReduction;
                boardTraverse += board.TraverseBonus;
                boardCooldown += board.CooldownReduction;
                boardHeat += board.HeatReduction;
            }

            server.EffectiveSpreadMultiplier = server.SpreadMultiplier * (1f - Math.Clamp(boardSpread, 0f, 0.8f));
            if (server.DualCoreIsolated)
                server.EffectiveSpreadMultiplier *= 1.25f;
            if (server.Kind == KuvServerKind.Aegis && server.Emagged)
                server.EffectiveSpreadMultiplier *= 1.3f;

            server.EffectiveTraverseMultiplier = server.TraverseMultiplier * (1f + boardTraverse);
            server.CoolingCapacityMultiplier = cooling.HasCooling ? cooling.CapacityMultiplier : 0f;
            server.CoolingStatus = cooling.Status;

            var cooldownMult = server.CooldownMultiplier * (1f - Math.Clamp(boardCooldown, 0f, 0.6f));
            if (cooling.HasCooling)
                cooldownMult *= MathF.Max(0.5f, 1f - cooling.CooldownReduction);
            if (server.DualCoreIsolated)
                cooldownMult *= 1.2f;
            server.EffectiveCooldownMultiplier = cooldownMult;

            // Cooling / heat tracking.
            if (server.RequiresCooling && !cooling.HasCooling)
                server.Overheated = true;

            var maxHeat = server.MaxHeat * (cooling.HasCooling ? MathF.Max(1f, cooling.CapacityMultiplier) : 1f);
            if (cooling.HasCooling)
            {
                var dissipation = cooling.HeatDissipation * cooling.CapacityMultiplier * (1f + boardHeat);
                if (cooling.ConsumesCoolant)
                    dissipation *= 0.8f;
                server.Heat = MathF.Max(0f, server.Heat - dissipation * frameTime);
            }
            else
            {
                server.Heat = MathF.Max(0f, server.Heat - 1.5f * frameTime);
            }

            if (server.Heat >= maxHeat)
                server.Overheated = true;
            else if (server.Overheated && server.Heat <= maxHeat * 0.65f && (!server.RequiresCooling || cooling.HasCooling))
                server.Overheated = false;

            // Омега-ИИ выгорает после 25 s без хладагента.
            if (server.Kind == KuvServerKind.OmegaAi)
            {
                if (cooling.HasCooling)
                {
                    server.NoCoolantTime = 0f;
                }
                else
                {
                    server.NoCoolantTime += frameTime;
                    if (server.NoCoolantTime >= 25f)
                        server.BurnedOut = true;
                }
            }

            // Регенерация после EMP.
            if (server.BurnedOut && server.EmpDisabledUntil > TimeSpan.Zero && _timing.CurTime > server.EmpDisabledUntil)
                server.BurnedOut = false;
        }
    }

    private void UpdateConsoles()
    {
        var query = EntityQueryEnumerator<KuvConsoleComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            var key = KeyFor(comp.Kind);

            // Prune invalid / incompatible selections.
            if (comp.SelectedLaunchers.Count > 0)
            {
                comp.SelectedLaunchers.RemoveWhere(l => !Exists(l) ||
                    !TryComp<StrategicLauncherComponent>(l, out var lc) ||
                    !ConsoleAllowsCaliber(comp.Kind, lc.Caliber) ||
                    !CanControlLauncher(uid, comp, l));

                if (comp.SelectedLaunchers.Count > StrategicConsoleInfo.MaxGroups(comp.Kind))
                {
                    var keep = comp.SelectedLaunchers.Take(StrategicConsoleInfo.MaxGroups(comp.Kind)).ToHashSet();
                    comp.SelectedLaunchers = keep;
                }
            }

            if (_timing.CurTime > comp.AuthExpiry)
                comp.AuthUsers.Clear();

            if (_ui.IsUiOpen(uid, key))
                UpdateUiState(uid, comp);
        }
    }

    private void UpdateCoolingCache()
    {
        _gridCooling.Clear();

        var query = EntityQueryEnumerator<KuvCoolingComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var cooling, out var xform))
        {
            if (xform.GridUid is not { } grid)
                continue;

            var powered = !TryComp<ApcPowerReceiverComponent>(uid, out var receiver) || _power.IsPowered(uid, receiver);
            var capacity = cooling.CapacityMultiplier;
            var reduction = cooling.CooldownReduction;

            if (!powered && cooling.FreezesWhenUnpowered)
            {
                ApplyCoolingBurst(uid, cooling, freezeOnly: true);
                capacity = 0f;
            }

            if (cooling.VulnerableRadiator && TryComp<DamageableComponent>(uid, out var dmg) && dmg.TotalDamage > 80)
                capacity *= 0.5f;

            if (capacity <= 0f)
                continue;

            if (!_gridCooling.TryGetValue(grid, out var info))
            {
                info = new GridCooling
                {
                    HasCooling = true,
                    CapacityMultiplier = capacity,
                    CooldownReduction = reduction,
                    HeatDissipation = 4f,
                    ConsumesCoolant = cooling.ConsumesCoolant,
                    Status = Loc.GetString("kuv-cooling-ok"),
                };
                _gridCooling[grid] = info;
            }
            else
            {
                info.CapacityMultiplier = MathF.Max(info.CapacityMultiplier, capacity);
                info.CooldownReduction = MathF.Max(info.CooldownReduction, reduction);
                info.ConsumesCoolant |= cooling.ConsumesCoolant;
            }
        }
    }

    private void RunAutoPvo()
    {
        var consoleQuery = EntityQueryEnumerator<KuvConsoleComponent, TransformComponent>();
        while (consoleQuery.MoveNext(out var consoleUid, out var console, out var consoleXform))
        {
            if (console.Mode != KuvFireMode.AutoPvo || !ModeAllowed(console.Kind, KuvFireMode.AutoPvo))
                continue;

            if (!IsConsolePowered(consoleUid, console))
                continue;

            if (_timing.CurTime < console.EmpDisabledUntil ||
                HasComp<EmpDisabledComponent>(consoleUid) && console.EmpDisabledUntil > _timing.CurTime)
                continue;

            if (console.ConnectedServer is { } serverUid && TryComp<KuvServerComponent>(serverUid, out var server))
            {
                if (ServerBlockReason(serverUid, server) != null)
                    continue;
            }
            else
            {
                continue;
            }

            var range = GetRadarRange(consoleUid, console);
            var ownGrid = consoleXform.GridUid;

            EntityUid? targetProjectile = null;
            var bestDist = range;
            var projQuery = EntityQueryEnumerator<ProjectileComponent, TransformComponent>();
            while (projQuery.MoveNext(out var projUid, out var proj, out var projXform))
            {
                if (proj.Shooter is { } shooter && TryComp<TransformComponent>(shooter, out var shooterXform) &&
                    shooterXform.GridUid == ownGrid)
                    continue;

                if (projXform.GridUid == ownGrid)
                    continue;

                var projMap = _xform.GetMapCoordinates(projUid, projXform);
                var consoleMap = _xform.GetMapCoordinates(consoleUid, consoleXform);
                if (projMap.MapId != consoleMap.MapId)
                    continue;

                var dist = Vector2.Distance(projMap.Position, consoleMap.Position);
                if (dist <= bestDist)
                {
                    bestDist = dist;
                    targetProjectile = projUid;
                }
            }

            if (targetProjectile is not { } target)
                continue;

            var targetCoords = _xform.GetMapCoordinates(target);
            var launchers = console.SelectedLaunchers
                .Where(l => Exists(l) && TryComp<StrategicLauncherComponent>(l, out var lc) &&
                            ConsoleAllowsCaliber(console.Kind, lc.Caliber) && CanControlLauncher(consoleUid, console, l))
                .ToList();

            if (launchers.Count == 0)
                continue;

            var authReady = TwoKeyReady(consoleUid, console);
            foreach (var launcherUid in launchers)
            {
                var (cooldownMult, spreadMult) = GetFireMultipliers(consoleUid, console, server, launcherUid, targetCoords);
                spreadMult *= 0.8f; // Radar-assisted intercept.
                if (_launcher.TryFire(launcherUid, targetCoords, out _, consoleUid, console, cooldownMult, spreadMult, authReady))
                {
                    if (server != null)
                        server.Heat += 15f * MathF.Max(0.5f, server.BaseHeatGeneration / 0.25f);
                    break;
                }
            }
        }
    }

    // ---------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------

    private void ApplyCoolingBurst(EntityUid uid, KuvCoolingComponent cooling, bool freezeOnly)
    {
        if (cooling.BurstFired && !freezeOnly)
            return;

        var coords = _xform.GetMapCoordinates(uid);
        var radius = MathF.Max(1.5f, cooling.BurstRadius);

        foreach (var (ent, temp) in _lookup.GetEntitiesInRange<Content.Shared.Temperature.Components.TemperatureComponent>(coords, radius))
        {
            if (ent == uid)
                continue;
            _temperature.ForceChangeTemperature(ent, cooling.BurstFreezeTemperature, temp);
        }

        if (!freezeOnly)
        {
            cooling.BurstFired = true;
            if (cooling.BurstExplosionIntensity > 0f)
            {
                _explosion.QueueExplosion(coords, "Default", cooling.BurstExplosionIntensity, 5f, 30f,
                    uid, 1f, 60, true);
            }

            if (cooling.BurstEmpEnergy > 0f)
                _emp.EmpPulse(coords, radius + 2f, cooling.BurstEmpEnergy, TimeSpan.FromSeconds(5));

            foreach (var (ent, flammable) in _lookup.GetEntitiesInRange<Content.Shared.Atmos.Components.FlammableComponent>(coords, radius))
            {
                if (ent == uid)
                    continue;
                _flammable.SetFireStacks(ent, MathF.Max(3f, flammable.FireStacks), flammable, ignite: true);
            }
        }
    }

    private void UpdateAllConsolesForServer(EntityUid serverUid)
    {
        if (!TryComp<KuvServerComponent>(serverUid, out var server))
            return;
        foreach (var console in server.Consoles)
        {
            if (Exists(console) && TryComp<KuvConsoleComponent>(console, out var comp))
                UpdateUiState(console, comp);
        }
    }

    public KuvUiKey KeyFor(KuvConsoleKind kind) => (KuvUiKey) kind;

    private List<EntityUid> GetControllableLaunchers(EntityUid consoleUid, KuvConsoleComponent comp)
    {
        var xform = Transform(consoleUid);
        var result = new List<EntityUid>();

        if (comp.ConnectedServer is { } serverUid && TryComp<KuvServerComponent>(serverUid, out var server))
        {
            foreach (var launcher in server.Launchers)
            {
                if (!Exists(launcher) || !TryComp<StrategicLauncherComponent>(launcher, out var lc))
                    continue;
                if (!ConsoleAllowsCaliber(comp.Kind, lc.Caliber))
                    continue;
                result.Add(launcher);
            }
            return result;
        }

        if (xform.GridUid is not { } grid)
            return result;

        var query = EntityQueryEnumerator<StrategicLauncherComponent, TransformComponent>();
        while (query.MoveNext(out var launcherUid, out var launcher, out var launcherXform))
        {
            if (launcherXform.GridUid != grid)
                continue;
            if (!ConsoleAllowsCaliber(comp.Kind, launcher.Caliber))
                continue;
            result.Add(launcherUid);
        }

        return result;
    }

    private bool CanControlLauncher(EntityUid consoleUid, KuvConsoleComponent comp, EntityUid launcherUid)
    {
        if (!TryComp<StrategicLauncherComponent>(launcherUid, out var launcher))
            return false;

        if (!ConsoleAllowsCaliber(comp.Kind, launcher.Caliber))
            return false;

        if (comp.ConnectedServer is { } serverUid && TryComp<KuvServerComponent>(serverUid, out var server))
            return server.Launchers.Contains(launcherUid);

        var consoleGrid = Transform(consoleUid).GridUid;
        var launcherGrid = Transform(launcherUid).GridUid;
        return consoleGrid != null && consoleGrid == launcherGrid;
    }

    private bool IsDegraded(KuvConsoleComponent comp)
    {
        if (comp.Kind == KuvConsoleKind.ManualPost || comp.Kind == KuvConsoleKind.Rubilnik || comp.Kind == KuvConsoleKind.Shakhtar)
            return false;
        return comp.ConnectedServer is not { } serverUid || !Exists(serverUid) || !TryComp<KuvServerComponent>(serverUid, out _);
    }

    private bool IsConsolePowered(EntityUid uid, KuvConsoleComponent comp)
    {
        if (comp.PowerIndependent)
            return true;
        if (!TryComp<ApcPowerReceiverComponent>(uid, out var receiver))
            return true;
        return _power.IsPowered(uid, receiver);
    }

    public string? ServerBlockReason(EntityUid serverUid, KuvServerComponent server)
    {
        if (server.BurnedOut)
            return "kuv-popup-server-burned-out";
        if (_timing.CurTime < server.BootUntil)
            return "kuv-popup-server-boot";
        if (_timing.CurTime < server.EmpDisabledUntil || HasComp<EmpDisabledComponent>(serverUid) &&
            TryComp<EmpDisabledComponent>(serverUid, out var emp) && emp.DisabledUntil > _timing.CurTime)
            return "kuv-popup-server-emp";
        if (TryComp<ApcPowerReceiverComponent>(serverUid, out var receiver) && !_power.IsPowered(serverUid, receiver))
            return "kuv-popup-server-no-power";
        if (server.RequiresCooling && server.CoolingCapacityMultiplier <= 0f)
            return "kuv-popup-server-no-cooling";
        if (server.Overheated)
            return "kuv-popup-server-overheated";
        return null;
    }

    private bool TwoKeyReady(EntityUid uid, KuvConsoleComponent comp)
    {
        if (!SupportsTwoKey(comp.Kind))
            return false;
        if (_timing.CurTime > comp.AuthExpiry)
        {
            comp.AuthUsers.Clear();
            return false;
        }
        return comp.AuthUsers.Count >= 2;
    }

    private (float Cooldown, float Spread) GetFireMultipliers(EntityUid consoleUid, KuvConsoleComponent comp,
        KuvServerComponent? server, EntityUid launcherUid, MapCoordinates target)
    {
        var cooldown = 1f;
        var spread = 1f;

        if (server != null)
        {
            cooldown *= server.EffectiveCooldownMultiplier;
            spread *= server.EffectiveSpreadMultiplier;
        }
        else if (IsDegraded(comp))
        {
            // Сервер уничтожен: +30% разброс и только ручной режим.
            spread *= 1.3f;
        }

        if (comp.Kind == KuvConsoleKind.ArsenalPro)
        {
            var hasAegis = comp.ConnectedServer is { } s && TryComp<KuvServerComponent>(s, out var sc) &&
                           sc.Kind == KuvServerKind.Aegis;
            if (!hasAegis)
            {
                spread *= 1.15f;
                cooldown *= 1.15f;
            }
        }

        if (comp.Kind == KuvConsoleKind.BastionStandard && server != null && server.Kind == KuvServerKind.BastionM4 &&
            server.DualCoreIsolated)
            spread *= 1.2f;

        if (comp.Kind == KuvConsoleKind.ArsenalStealth && comp.Mode == KuvFireMode.Beacon)
            spread *= 0.85f;

        if (comp.Kind == KuvConsoleKind.Rubilnik)
        {
            var consolePos = _xform.GetWorldPosition(consoleUid);
            var dist = Vector2.Distance(consolePos, target.Position);
            if (target.MapId == Transform(consoleUid).MapID && dist > 25f)
                spread *= 1f + (dist - 25f) / 25f * 1.5f;
        }

        if (server != null)
            spread /= MathF.Max(0.8f, server.EffectiveTraverseMultiplier);

        return (MathF.Max(0.25f, cooldown), MathF.Max(0.25f, spread));
    }

    private float GetRadarRange(EntityUid consoleUid, KuvConsoleComponent comp)
    {
        var xform = Transform(consoleUid);
        if (xform.GridUid is { } grid)
        {
            var query = EntityQueryEnumerator<KuvRadarInfraComponent, TransformComponent>();
            while (query.MoveNext(out var radarUid, out var radar, out var radarXform))
            {
                if (radarXform.GridUid != grid)
                    continue;
                if (_timing.CurTime < radar.BlindUntil)
                    return radar.PassiveRange * 0.5f;
                if (radar.Active)
                    return radar.ActiveRange;
                return radar.PassiveRange;
            }
        }
        return comp.RadarRange;
    }

    private bool TryTriggerNearbyMirage(EntityUid consoleUid, KuvConsoleComponent comp)
    {
        var xform = Transform(consoleUid);
        if (xform.GridUid is not { } grid)
            return false;

        var query = EntityQueryEnumerator<MirageComponent, TransformComponent>();
        while (query.MoveNext(out var mirageUid, out var mirage, out var mirageXform))
        {
            if (mirageXform.GridUid != grid)
                continue;
            if (_timing.CurTime < mirage.NextUse)
                return false;

            mirage.NextUse = _timing.CurTime + TimeSpan.FromSeconds(mirage.Cooldown);
            mirage.ActiveUntil = _timing.CurTime + TimeSpan.FromSeconds(mirage.DecoyLifetime);

            var pos = _xform.GetMapCoordinates(mirageUid, mirageXform);
            var decoy = Spawn("StrategicMirageDecoy", _xform.ToCoordinates(pos));
            if (TryComp<StrategicDeployedEffectComponent>(decoy, out var deployed))
            {
                deployed.Lifetime = mirage.DecoyLifetime;
                deployed.IsDecoy = true;
                deployed.DecoyChance = mirage.DecoyChance;
                deployed.Radius = mirage.Radius;
            }

            // Blind hostile radar consoles within radius.
            foreach (var other in _lookup.GetEntitiesInRange<KuvConsoleComponent>(pos, mirage.Radius))
            {
                if (other.Owner == consoleUid)
                    continue;
                other.Comp.RadarBlindUntil = _timing.CurTime + TimeSpan.FromSeconds(mirage.BlindDuration);
            }

            return true;
        }

        return false;
    }

    private int EffectiveMaxLaunchers(EntityUid uid, KuvServerComponent server)
    {
        var max = server.MaxLaunchers;
        if (server.Kind == KuvServerKind.BastionM4 && server.DualCoreIsolated)
            max /= 2;
        if (server.Kind == KuvServerKind.BastionM4)
            max = Math.Max(max, 40);
        if (server.Kind == KuvServerKind.OmegaAi)
            max = Math.Max(max, 64);
        // Boards can expand capacity.
        for (var i = 1; i <= server.UpgradeSlots; i++)
        {
            if (_itemSlots.TryGetSlot(uid, $"board{i}", out var slot) && slot.Item is { } boardItem &&
                TryComp<KuvUpgradeBoardComponent>(boardItem, out var board))
                max += board.LauncherCapacityBonus;
        }
        return Math.Max(1, max);
    }

    private int EffectiveMaxConsoles(EntityUid uid, KuvServerComponent server)
    {
        var max = server.MaxConsoles;
        if (server.Kind == KuvServerKind.BastionM4)
            max = Math.Max(max, 6);
        for (var i = 1; i <= server.UpgradeSlots; i++)
        {
            if (_itemSlots.TryGetSlot(uid, $"board{i}", out var slot) && slot.Item is { } boardItem &&
                TryComp<KuvUpgradeBoardComponent>(boardItem, out var board))
                max += board.ConsoleCapacityBonus;
        }
        return Math.Max(1, max);
    }

    // ---------------------------------------------------------------------
    // Kind rules
    // ---------------------------------------------------------------------

    public static bool ConsoleAllowsCaliber(KuvConsoleKind kind, StrategicCaliber caliber) => kind switch
    {
        KuvConsoleKind.Rubilnik => caliber == StrategicCaliber.Mm200,
        KuvConsoleKind.Shakhtar => caliber == StrategicCaliber.Mm200,
        KuvConsoleKind.Arsenal1 => caliber is StrategicCaliber.Mm200 or StrategicCaliber.Mm500,
        KuvConsoleKind.ArsenalVrreb => caliber == StrategicCaliber.Mm200,
        KuvConsoleKind.ArsenalStealth => caliber is StrategicCaliber.Mm200 or StrategicCaliber.Mm500,
        KuvConsoleKind.ArsenalPro => caliber is StrategicCaliber.Mm200 or StrategicCaliber.Mm500,
        KuvConsoleKind.BastionStandard => caliber is StrategicCaliber.Mm500 or StrategicCaliber.Mm2000,
        KuvConsoleKind.BastionPro => true,
        KuvConsoleKind.ManualPost => true,
        _ => false,
    };

    public static bool ModeAllowed(KuvConsoleKind kind, KuvFireMode mode)
    {
        if (mode == KuvFireMode.Manual)
            return true;

        return kind switch
        {
            KuvConsoleKind.Rubilnik => false,
            KuvConsoleKind.Shakhtar => false,
            KuvConsoleKind.Arsenal1 => mode is KuvFireMode.AutoPvo or KuvFireMode.Beacon,
            KuvConsoleKind.ArsenalVrreb => mode == KuvFireMode.AutoPvo,
            KuvConsoleKind.ArsenalStealth => mode == KuvFireMode.Beacon,
            KuvConsoleKind.ArsenalPro => mode is KuvFireMode.AutoPvo or KuvFireMode.Beacon or KuvFireMode.FocusSalvo,
            KuvConsoleKind.BastionStandard => mode is KuvFireMode.AutoPvo or KuvFireMode.Beacon or KuvFireMode.Indirect or KuvFireMode.FocusSalvo,
            KuvConsoleKind.BastionPro => true,
            KuvConsoleKind.ManualPost => false,
            _ => false,
        };
    }

    public static bool SupportsWaypoints(KuvConsoleKind kind) =>
        kind is KuvConsoleKind.ArsenalPro or KuvConsoleKind.BastionStandard or KuvConsoleKind.BastionPro;

    public static bool SupportsTwoKey(KuvConsoleKind kind) =>
        kind is KuvConsoleKind.BastionStandard or KuvConsoleKind.BastionPro;

    public static bool SupportsPvo(KuvConsoleKind kind) => ModeAllowed(kind, KuvFireMode.AutoPvo);
    public static bool SupportsBeacon(KuvConsoleKind kind) => ModeAllowed(kind, KuvFireMode.Beacon);
    public static bool SupportsFocus(KuvConsoleKind kind) => ModeAllowed(kind, KuvFireMode.FocusSalvo);
    public static bool SupportsIndirect(KuvConsoleKind kind) => ModeAllowed(kind, KuvFireMode.Indirect);

    // ---------------------------------------------------------------------
    // UI state
    // ---------------------------------------------------------------------

    public void UpdateUiState(EntityUid uid, KuvConsoleComponent? comp = null)
    {
        if (!Resolve(uid, ref comp))
            return;

        var key = KeyFor(comp.Kind);
        var xform = Transform(uid);
        var powered = IsConsolePowered(uid, comp);
        var empDisabled = _timing.CurTime < comp.EmpDisabledUntil;
        var blinded = _timing.CurTime < comp.RadarBlindUntil;

        KuvServerComponent? server = null;
        EntityUid? serverUid = null;
        if (comp.ConnectedServer is { } sUid && Exists(sUid) && TryComp<KuvServerComponent>(sUid, out var sComp))
        {
            server = sComp;
            serverUid = sUid;
        }

        var status = "";
        if (!powered)
            status = Loc.GetString("kuv-status-unpowered");
        else if (empDisabled)
            status = Loc.GetString("kuv-status-console-emp");
        else if (serverUid != null && server != null)
        {
            var block = ServerBlockReason(serverUid.Value, server);
            if (block != null)
            {
                status = block switch
                {
                    "kuv-popup-server-burned-out" => Loc.GetString("kuv-status-burned-out"),
                    "kuv-popup-server-boot" => Loc.GetString("kuv-status-boot"),
                    "kuv-popup-server-emp" => Loc.GetString("kuv-status-server-emp"),
                    "kuv-popup-server-no-power" => Loc.GetString("kuv-status-server-unpowered"),
                    "kuv-popup-server-no-cooling" => Loc.GetString("kuv-status-no-cooling"),
                    "kuv-popup-server-overheated" => Loc.GetString("kuv-status-overheated"),
                    _ => Loc.GetString("kuv-status-error"),
                };
            }
            else
            {
                status = Loc.GetString("kuv-status-ok", ("server", MetaData(serverUid.Value).EntityName));
            }
        }
        else if (comp.Kind == KuvConsoleKind.ManualPost)
        {
            status = Loc.GetString("kuv-status-manual");
        }
        else if (IsDegraded(comp))
        {
            status = Loc.GetString("kuv-status-degraded");
        }

        if (blinded)
            status += " | " + Loc.GetString("kuv-status-blinded");

        var radarRange = GetRadarRange(uid, comp);
        NavInterfaceState? nav = null;
        if (!blinded)
        {
            var gridUid = xform.GridUid ?? uid;
            if (TryComp<TransformComponent>(gridUid, out var gridXform))
            {
                var docks = _shuttle.GetAllDocks();
                nav = _shuttle.GetNavState(
                    new Entity<RadarConsoleComponent?, TransformComponent?>(gridUid, null, gridXform),
                    docks,
                    gridXform.Coordinates,
                    gridXform.LocalRotation);
                nav.MaxRange = radarRange;
            }
        }

        var launchers = new List<KuvLauncherEntry>();
        foreach (var launcherUid in GetControllableLaunchers(uid, comp))
        {
            if (!TryComp<StrategicLauncherComponent>(launcherUid, out var launcher))
                continue;

            _launcher.HasLoadedAmmo(launcherUid, out var ammoName, out var count);
            var remaining = MathF.Max(0f, (float)(launcher.NextFire - _timing.CurTime).TotalSeconds);
            var className = launcher.Caliber switch
            {
                StrategicCaliber.Mm200 => Loc.GetString("ship-gun-class-medium"),
                StrategicCaliber.Mm500 => Loc.GetString("ship-gun-class-heavy"),
                StrategicCaliber.Mm2000 => Loc.GetString("ship-gun-class-superheavy"),
                _ => launcher.Caliber.ToString(),
            };

            var meta = MetaData(launcherUid);
            var name = meta.EntityName;
            launchers.Add(new KuvLauncherEntry(
                GetNetEntity(launcherUid),
                name,
                ammoName,
                count,
                launcher.MagazineSlots,
                remaining,
                comp.SelectedLaunchers.Contains(launcherUid),
                _launcher.IsPowered(launcherUid),
                className,
                _launcher.HasWaypointAmmo(launcherUid, launcher)));
        }

        var waypointText = comp.Waypoints.Count == 0
            ? Loc.GetString("kuv-waypoints-none")
            : string.Join(" → ", comp.Waypoints.Select((_, i) => (i + 1).ToString()));

        var features = GetFeatureText(comp);

        var state = new KuvConsoleState
        {
            Title = Loc.GetString(StrategicConsoleInfo.TitleLoc(comp.Kind)),
            ServerName = serverUid != null ? MetaData(serverUid.Value).EntityName : Loc.GetString("kuv-no-server"),
            StatusText = status,
            Connected = serverUid != null,
            Powered = powered,
            Overheated = server?.Overheated ?? false,
            Blinded = blinded,
            EmpDisabled = empDisabled,
            RequiresCooling = server?.RequiresCooling ?? false,
            CoolingOk = server == null || !server.RequiresCooling || server.CoolingCapacityMultiplier > 0f,
            Heat = server?.Heat ?? 0f,
            MaxHeat = server?.MaxHeat ?? 120f,
            SpreadMultiplier = server?.EffectiveSpreadMultiplier ?? 1f,
            TraverseMultiplier = server?.EffectiveTraverseMultiplier ?? 1f,
            CooldownMultiplier = server?.EffectiveCooldownMultiplier ?? 1f,
            Mode = comp.Mode,
            MaxGroups = StrategicConsoleInfo.MaxGroups(comp.Kind),
            MaxTargets = comp.Kind == KuvConsoleKind.BastionPro ? 16 : 3,
            SupportsWaypoints = SupportsWaypoints(comp.Kind),
            SupportsTwoKey = SupportsTwoKey(comp.Kind),
            AuthReady = TwoKeyReady(uid, comp),
            SupportsFocus = SupportsFocus(comp.Kind),
            SupportsBeacon = SupportsBeacon(comp.Kind),
            SupportsPvo = SupportsPvo(comp.Kind),
            SupportsIndirect = SupportsIndirect(comp.Kind),
            CanControlStrategic = true,
            SupportsMirage = StrategicConsoleInfo.SupportsMirage(comp.Kind),
            MirageReady = StrategicConsoleInfo.SupportsMirage(comp.Kind) && HasReadyMirage(uid),
            WaypointsText = waypointText,
            FeatureText = features,
            RadarRange = radarRange,
            NavState = nav,
            Launchers = launchers.ToArray(),
        };

        _ui.SetUiState(uid, key, state);
    }

    private bool HasReadyMirage(EntityUid consoleUid)
    {
        var grid = Transform(consoleUid).GridUid;
        if (grid == null)
            return false;
        var query = EntityQueryEnumerator<MirageComponent, TransformComponent>();
        while (query.MoveNext(out _, out var mirage, out var xform))
        {
            if (xform.GridUid == grid && _timing.CurTime >= mirage.NextUse)
                return true;
        }
        return false;
    }

    private string GetFeatureText(KuvConsoleComponent comp) => comp.Kind switch
    {
        KuvConsoleKind.Rubilnik => Loc.GetString("kuv-feature-rubilnik"),
        KuvConsoleKind.Shakhtar => Loc.GetString("kuv-feature-shakhtar"),
        KuvConsoleKind.Arsenal1 => Loc.GetString("kuv-feature-arsenal1"),
        KuvConsoleKind.ArsenalVrreb => Loc.GetString("kuv-feature-vrreb"),
        KuvConsoleKind.ArsenalStealth => Loc.GetString("kuv-feature-stealth"),
        KuvConsoleKind.ArsenalPro => Loc.GetString("kuv-feature-pro"),
        KuvConsoleKind.BastionStandard => Loc.GetString("kuv-feature-bastion-standard"),
        KuvConsoleKind.BastionPro => Loc.GetString("kuv-feature-bastion-pro"),
        KuvConsoleKind.ManualPost => Loc.GetString("kuv-feature-manual"),
        _ => "",
    };
}
