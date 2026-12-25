// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using System.Numerics;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Radio;
using Content.Shared.Atmos.Components;
using Content.Server.Explosion.EntitySystems;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Server.Temperature.Systems;
using Content.Shared._Goobstation.StrategicLaunchers;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Destructible;
using Content.Shared.Emp;
using Content.Shared.Eye.Blinding.Components;
using Content.Shared.Eye.Blinding.Systems;
using Content.Shared.Examine;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Components;
using Content.Shared.Power.Components;
using Content.Shared.Power.EntitySystems;
using Content.Shared.Projectiles;
using Content.Shared.Radiation.Components;
using Content.Shared.Repairable;
using Content.Shared.StatusEffect;
using Content.Shared.StatusEffectNew;
using Content.Shared.Temperature.Components;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Spawners;
using Robust.Shared.Timing;

namespace Content.Server._Goobstation.StrategicLaunchers;

public sealed partial class StrategicInfrastructureSystem : EntitySystem
{
    [Dependency] IGameTiming _timing = default!;
    [Dependency] SharedTransformSystem _xform = default!;
    [Dependency] EntityLookupSystem _lookup = default!;
    [Dependency] PowerReceiverSystem _power = default!;
    [Dependency] SharedBatterySystem _battery = default!;
    [Dependency] ExplosionSystem _explosion = default!;
    [Dependency] SharedEmpSystem _emp = default!;
    [Dependency] ItemSlotsSystem _itemSlots = default!;
    [Dependency] SharedContainerSystem _container = default!;
    [Dependency] DamageableSystem _damageable = default!;
    [Dependency] Content.Shared.StatusEffectNew.StatusEffectsSystem _status = default!;
    [Dependency] Content.Shared.StatusEffect.StatusEffectsSystem _oldStatus = default!;
    [Dependency] TemperatureSystem _temperature = default!;
    [Dependency] FlammableSystem _flammable = default!;
    [Dependency] SharedPhysicsSystem _physics = default!;
    [Dependency] IPrototypeManager _proto = default!;
    [Dependency] IRobustRandom _random = default!;
    [Dependency] StrategicProjectileSystem _strategicProjectiles = default!;

    private float _updateAccumulator;
    private float _apbAccumulator;
    private const float UpdateInterval = 0.5f;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<KuvCoolingComponent, DamageChangedEvent>(OnCoolingDamaged);
        SubscribeLocalEvent<SmecVuComponent, DamageChangedEvent>(OnSmecDamaged);
        SubscribeLocalEvent<KuvRadarInfraComponent, ActivateInWorldEvent>(OnRadarActivate);
        SubscribeLocalEvent<KuvRadarInfraComponent, ExaminedEvent>(OnRadarExamined);
        SubscribeLocalEvent<MirageComponent, ExaminedEvent>(OnMirageExamined);
        SubscribeLocalEvent<StrategicDeployedEffectComponent, MapInitEvent>(OnDeployedMapInit);
        SubscribeLocalEvent<StrategicDeployedEffectComponent, DamageChangedEvent>(OnDeployedDamaged);
        SubscribeLocalEvent<StrategicDeployedEffectComponent, DestructionEventArgs>(OnDeployedDestroyed);
        SubscribeLocalEvent<StrategicAreaEffectComponent, MapInitEvent>(OnAreaMapInit);
        SubscribeLocalEvent<RepairBlockedComponent, BeforeDamageChangedEvent>(OnRepairBlockedDamage);
        SubscribeLocalEvent<RepairBlockedComponent, InteractUsingEvent>(OnRepairBlockedInteract);
        SubscribeLocalEvent<RadioSendAttemptEvent>(OnRadioSendAttempt);
    }

    private void OnRadioSendAttempt(ref RadioSendAttemptEvent args)
    {
        if (!Exists(args.RadioSource))
            return;

        var src = _xform.GetMapCoordinates(args.RadioSource);
        var query = EntityQueryEnumerator<StrategicDeployedEffectComponent>();
        while (query.MoveNext(out var uid, out var jam))
        {
            if (jam.JamRadius <= 0f || TerminatingOrDeleted(uid))
                continue;
            if (jam.Expires != TimeSpan.Zero && _timing.CurTime >= jam.Expires)
                continue;

            var jamCoords = _xform.GetMapCoordinates(uid);
            if (jamCoords.MapId == src.MapId &&
                Vector2.Distance(jamCoords.Position, src.Position) <= jam.JamRadius)
            {
                args.Cancelled = true;
                return;
            }
        }
    }

    private void OnRadarActivate(EntityUid uid, KuvRadarInfraComponent comp, ActivateInWorldEvent args)
    {
        if (!args.Complex)
            return;
        comp.Active = !comp.Active;
        args.Handled = true;
    }

    private void OnRadarExamined(EntityUid uid, KuvRadarInfraComponent comp, ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;
        args.PushMarkup(Loc.GetString(comp.Active ? "kuv-radar-active" : "kuv-radar-passive"));
    }

    private void OnMirageExamined(EntityUid uid, MirageComponent comp, ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;
        var ready = _timing.CurTime >= comp.NextUse;
        args.PushMarkup(Loc.GetString(ready ? "kuv-mirage-ready" : "kuv-mirage-cooldown"));
    }

    // ---------------------------------------------------------------------
    // Cooling damage / burst
    // ---------------------------------------------------------------------

    private void OnCoolingDamaged(EntityUid uid, KuvCoolingComponent comp, DamageChangedEvent args)
    {
        if (!args.DamageIncreased || comp.BurstFired)
            return;
        if (!TryComp<DamageableComponent>(uid, out var damageable))
            return;
        if (damageable.TotalDamage < 50)
            return;

        TriggerCoolingBurst(uid, comp);
    }

    public void TriggerCoolingBurst(EntityUid uid, KuvCoolingComponent comp)
    {
        if (comp.BurstFired)
            return;
        comp.BurstFired = true;

        var coords = _xform.GetMapCoordinates(uid);
        var radius = MathF.Max(1.5f, comp.BurstRadius);

        // Freeze surrounding entities (Иней/Крио/Каскад effects).
        foreach (var ent in _lookup.GetEntitiesInRange<TemperatureComponent>(coords, radius))
        {
            if (ent.Owner == uid)
                continue;
            _temperature.ForceChangeTemperature(ent.Owner, comp.BurstFreezeTemperature, ent.Comp);
        }

        if (!string.IsNullOrEmpty(comp.BurstDamageType) && comp.BurstDamage > 0f)
        {
            if (_proto.TryIndex<Content.Shared.Damage.Prototypes.DamageTypePrototype>(comp.BurstDamageType, out var dmgType))
            {
                var spec = new DamageSpecifier(dmgType, comp.BurstDamage);
                foreach (var ent in _lookup.GetEntitiesInRange(coords, radius))
                {
                    if (ent == uid || !TryComp<DamageableComponent>(ent, out var dmg))
                        continue;
                    _damageable.TryChangeDamage((ent, dmg), spec, true, origin: uid);
                }
            }
        }

        if (!string.IsNullOrEmpty(comp.BurstStatus))
        {
            foreach (var ent in _lookup.GetEntitiesInRange(coords, radius))
                _status.TryAddStatusEffectDuration(ent, comp.BurstStatus!, TimeSpan.FromSeconds(comp.BurstStatusDuration));
        }

        if (comp.BurstExplosionIntensity > 0f)
        {
            _explosion.QueueExplosion(coords, "Default", comp.BurstExplosionIntensity, 5f, 40f,
                uid, 1f, 80, true);
        }

        if (comp.BurstEmpEnergy > 0f)
            _emp.EmpPulse(coords, radius + 1f, comp.BurstEmpEnergy, TimeSpan.FromSeconds(5));

        // NaK fire.
        if (comp.BurstExplosionIntensity > 0f || comp.CoolingId == "cascade3t")
        {
            foreach (var ent in _lookup.GetEntitiesInRange<FlammableComponent>(coords, radius))
            {
                if (ent.Owner == uid)
                    continue;
                _flammable.SetFireStacks(ent.Owner, MathF.Max(3f, ent.Comp.FireStacks), ent.Comp, ignite: true);
            }
        }
    }

    // ---------------------------------------------------------------------
    // СМЕС ВУ-2
    // ---------------------------------------------------------------------

    private void OnSmecDamaged(EntityUid uid, SmecVuComponent comp, DamageChangedEvent args)
    {
        if (!args.DamageIncreased || comp.Detonated)
            return;
        if (!TryComp<BatteryComponent>(uid, out var battery))
            return;
        if (_battery.GetChargeLevel((uid, battery)) < comp.FullThreshold)
            return;

        comp.Detonated = true;
        var coords = _xform.GetMapCoordinates(uid);
        _explosion.QueueExplosion(coords, "Default", comp.ExplosionIntensity, 5f, 60f, uid, 1f, 200, true);
        _emp.EmpPulse(coords, comp.ExplosionRadius, comp.EmpEnergy, TimeSpan.FromSeconds(comp.EmpDuration));
        QueueDel(uid);
    }

    // ---------------------------------------------------------------------
    // Update loop
    // ---------------------------------------------------------------------

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        UpdateRepairBlocks();
        UpdateEmbrittled();
        UpdateDeployed(frameTime);
        UpdateAreaEffects(frameTime);
        UpdateMirage(frameTime);
        UpdateDomes();

        _updateAccumulator += frameTime;
        if (_updateAccumulator >= UpdateInterval)
        {
            _updateAccumulator = 0f;
            UpdateSmec(UpdateInterval);
            UpdateRadarBlind();
        }

        _apbAccumulator += frameTime;
        if (_apbAccumulator >= 0.25f)
        {
            UpdateApb(_apbAccumulator);
            _apbAccumulator = 0f;
        }
    }

    private void UpdateSmec(float dt)
    {
        var query = EntityQueryEnumerator<SmecVuComponent, BatteryComponent>();
        while (query.MoveNext(out var uid, out var comp, out var battery))
        {
            if (comp.Detonated)
                continue;

            var powered = !TryComp<ApcPowerReceiverComponent>(uid, out var receiver) || _power.IsPowered(uid, receiver);
            if (!powered)
                continue;

            var charge = _battery.GetCharge((uid, battery));
            if (charge >= battery.MaxCharge)
                continue;

            var next = MathF.Min(battery.MaxCharge, charge + comp.ChargeRate * dt);
            _battery.SetCharge((uid, battery), next);
        }
    }

    private void UpdateRadarBlind()
    {
        var query = EntityQueryEnumerator<KuvRadarInfraComponent>();
        while (query.MoveNext(out _, out var radar))
        {
            // BlindUntil is cleared by neighbours when it expires; nothing persistent required.
            if (radar.BlindUntil < _timing.CurTime)
                radar.BlindUntil = TimeSpan.Zero;
        }
    }

    private void UpdateApb(float dt)
    {
        var query = EntityQueryEnumerator<ApbLoaderComponent, TransformComponent>();
        while (query.MoveNext(out var apbUid, out var apb, out var apbXform))
        {
            if (_timing.CurTime < apb.NextTransfer)
                continue;

            if (apbXform.GridUid is not { } grid)
                continue;

            var launcherQuery = EntityQueryEnumerator<StrategicLauncherComponent, TransformComponent, ItemSlotsComponent>();
            while (launcherQuery.MoveNext(out var launcherUid, out var launcher, out var launcherXform, out var slots))
            {
                if (launcherXform.GridUid != grid)
                    continue;

                var dist = Vector2.Distance(_xform.GetWorldPosition(apbUid), _xform.GetWorldPosition(launcherUid));
                if (dist > apb.Radius)
                    continue;

                // Check for a free magazine slot.
                var free = false;
                for (var i = 1; i <= launcher.MagazineSlots; i++)
                {
                    if (_itemSlots.TryGetSlot(launcherUid, $"mag{i}", out var checkSlot) && !checkSlot.HasItem)
                    {
                        free = true;
                        break;
                    }
                }
                if (!free)
                    continue;

                var inserted = false;
                foreach (var itemEnt in _lookup.GetEntitiesInRange<StrategicAmmoComponent>(apbXform.Coordinates, apb.PickupRadius))
                {
                    var item = itemEnt.Owner;
                    if (TerminatingOrDeleted(item))
                        continue;
                    if (itemEnt.Comp.Caliber != launcher.Caliber)
                        continue;
                    if (_container.IsEntityInContainer(item))
                        continue;

                    if (!_itemSlots.TryGetAvailableSlot((launcherUid, slots), item, null, out var slot, emptyOnly: true))
                        break;

                    if (_itemSlots.TryInsert(launcherUid, slot, item, null))
                    {
                        inserted = true;
                        break;
                    }
                }

                if (inserted)
                {
                    apb.NextTransfer = _timing.CurTime + TimeSpan.FromSeconds(apb.SwitchDelay);
                    break;
                }
            }
        }
    }

    // ---------------------------------------------------------------------
    // Mirage
    // ---------------------------------------------------------------------

    private void UpdateMirage(float frameTime)
    {
        var query = EntityQueryEnumerator<MirageComponent, TransformComponent>();
        while (query.MoveNext(out var mirageUid, out var mirage, out var xform))
        {
            if (_timing.CurTime < mirage.NextUse)
                continue;

            var powered = !TryComp<ApcPowerReceiverComponent>(mirageUid, out var receiver) || _power.IsPowered(mirageUid, receiver);
            if (!powered)
                continue;

            var coords = _xform.GetMapCoordinates(mirageUid, xform);
            var ownGrid = xform.GridUid;

            var guidedQuery = EntityQueryEnumerator<StrategicGuidedComponent, TransformComponent>();
            while (guidedQuery.MoveNext(out var projUid, out var guided, out var projXform))
            {
                if (guided.GuidingConsole is { } consoleUid && TryComp<TransformComponent>(consoleUid, out var cXform) &&
                    cXform.GridUid == ownGrid)
                    continue;

                var projCoords = _xform.GetMapCoordinates(projUid, projXform);
                if (projCoords.MapId != coords.MapId)
                    continue;
                if (Vector2.Distance(projCoords.Position, coords.Position) > mirage.Radius)
                    continue;

                if (_random.NextFloat() > mirage.DecoyChance)
                    continue;

                // Decoy the incoming guided torpedo.
                guided.Waypoints.Clear();
                guided.Waypoints.Add(coords);
                guided.CursorTarget = null;
                guided.SeekTarget = null;
                guided.GuidingConsole = null;
                guided.AutoSeek = false;
                guided.ControlLost = true;

                mirage.ActiveUntil = _timing.CurTime + TimeSpan.FromSeconds(mirage.DecoyLifetime);
                mirage.NextUse = _timing.CurTime + TimeSpan.FromSeconds(mirage.Cooldown);

                foreach (var consoleEnt in _lookup.GetEntitiesInRange<KuvConsoleComponent>(coords, mirage.Radius))
                {
                    consoleEnt.Comp.RadarBlindUntil = _timing.CurTime + TimeSpan.FromSeconds(mirage.BlindDuration);
                }

                break;
            }
        }
    }

    // ---------------------------------------------------------------------
    // Deployed effects (jammers, decoys, foam etc.)
    // ---------------------------------------------------------------------

    private void OnDeployedMapInit(EntityUid uid, StrategicDeployedEffectComponent comp, MapInitEvent args)
    {
        if (!comp.Started)
        {
            comp.Started = true;
            comp.Expires = _timing.CurTime + TimeSpan.FromSeconds(comp.Lifetime);
            comp.NextPulse = _timing.CurTime;
        }
    }

    private void OnDeployedDamaged(EntityUid uid, StrategicDeployedEffectComponent comp, DamageChangedEvent args)
    {
        if (!args.DamageIncreased || !comp.Trap || comp.TrapTriggered)
            return;

        TriggerDeployedTrap(uid, comp);
    }

    private void OnDeployedDestroyed(EntityUid uid, StrategicDeployedEffectComponent comp, DestructionEventArgs args)
    {
        if (comp.Trap && !comp.TrapTriggered)
        {
            TriggerDeployedTrap(uid, comp);
            return;
        }

        QueueDel(uid);
    }

    private void TriggerDeployedTrap(EntityUid uid, StrategicDeployedEffectComponent comp)
    {
        if (comp.TrapTriggered)
            return;

        comp.TrapTriggered = true;
        var coords = _xform.GetMapCoordinates(uid);
        var coordsConverted = _xform.ToCoordinates(coords);
        var dir = _xform.GetWorldRotation(uid).ToWorldVec();
        var drop = new MapCoordinates(coords.Position + dir, coords.MapId);

        if (comp.TrapEmpRadius > 0f)
            _emp.EmpPulse(coords, comp.TrapEmpRadius, comp.TrapEmpEnergy, TimeSpan.FromSeconds(comp.TrapEmpDuration));

        if (comp.TrapRadiationIntensity > 0f)
        {
            var rad = Spawn("StrategicRadiationZone", coordsConverted);
            if (TryComp<RadiationSourceComponent>(rad, out var source))
                source.Intensity = comp.TrapRadiationIntensity;
            EnsureComp<TimedDespawnComponent>(rad).Lifetime = comp.TrapRadiationDuration;
        }

        if (comp.TrapJamRadius > 0f)
        {
            var jam = Spawn("StrategicJammerField", coordsConverted);
            if (TryComp<StrategicDeployedEffectComponent>(jam, out var jamComp))
            {
                var lifetime = comp.TrapJamDuration > 0f ? comp.TrapJamDuration : 45f;
                jamComp.Radius = comp.TrapJamRadius;
                jamComp.JamRadius = comp.TrapJamRadius;
                jamComp.Lifetime = lifetime;
                jamComp.IsDecoy = false;
                jamComp.Started = true;
                jamComp.Expires = _timing.CurTime + TimeSpan.FromSeconds(lifetime);
                jamComp.NextPulse = _timing.CurTime;
                EnsureComp<TimedDespawnComponent>(jam).Lifetime = lifetime;
            }
        }

        if (comp.TrapAreaEffectProto is { } areaProto)
        {
            var area = Spawn(areaProto, drop);
            if (TryComp<StrategicAreaEffectComponent>(area, out var areaComp))
            {
                if (comp.TrapAreaEffectRadius > 0f)
                    areaComp.Radius = comp.TrapAreaEffectRadius;
                if (comp.TrapAreaEffectDuration > 0f)
                    areaComp.Duration = comp.TrapAreaEffectDuration;
                areaComp.Started = false;
            }
        }

        QueueDel(uid);
    }

    private void UpdateDeployed(float frameTime)
    {
        var query = EntityQueryEnumerator<StrategicDeployedEffectComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var comp, out var xform))
        {
            if (!comp.Started)
            {
                comp.Started = true;
                comp.Expires = _timing.CurTime + TimeSpan.FromSeconds(comp.Lifetime);
                comp.NextPulse = _timing.CurTime;
            }

            if (_timing.CurTime >= comp.Expires)
            {
                QueueDel(uid);
                continue;
            }

            var coords = _xform.GetMapCoordinates(uid, xform);

            if (comp.IsDecoy)
            {
                var guidedQuery = EntityQueryEnumerator<StrategicGuidedComponent, TransformComponent>();
                while (guidedQuery.MoveNext(out var projUid, out var guided, out var projXform))
                {
                    if (guided.GuidingConsole is { } cUid && TryComp<TransformComponent>(cUid, out var cXform) &&
                        cXform.GridUid != null && cXform.GridUid == xform.GridUid)
                        continue;
                    var projCoords = _xform.GetMapCoordinates(projUid, projXform);
                    if (projCoords.MapId != coords.MapId)
                        continue;
                    if (Vector2.Distance(projCoords.Position, coords.Position) > comp.Radius)
                        continue;
                    if (_random.NextFloat() > comp.DecoyChance * 0.25f)
                        continue;

                    guided.Waypoints.Clear();
                    guided.Waypoints.Add(coords);
                    guided.CursorTarget = null;
                    guided.SeekTarget = null;
                    guided.GuidingConsole = null;
                    guided.AutoSeek = false;
                    guided.ControlLost = true;
                }

                // Decoys only lure guided torpedoes; they do not pulse EMP or status effects.
                continue;
            }

            var interval = MathF.Max(0.5f, comp.EmpInterval > 0f ? comp.EmpInterval : 1f);

            if (_timing.CurTime < comp.NextPulse)
                continue;

            comp.NextPulse = _timing.CurTime + TimeSpan.FromSeconds(interval);

            if (comp.EmpRange > 0f)
                _emp.EmpPulse(coords, comp.EmpRange, comp.EmpEnergy, TimeSpan.FromSeconds(comp.EmpDuration));

            if (comp.BlindRadius > 0f && comp.BlindDuration > 0f)
            {
                foreach (var consoleEnt in _lookup.GetEntitiesInRange<KuvConsoleComponent>(coords, comp.BlindRadius))
                {
                    consoleEnt.Comp.RadarBlindUntil = _timing.CurTime + TimeSpan.FromSeconds(comp.BlindDuration);
                }
            }

            if (!string.IsNullOrEmpty(comp.StatusEffect) && comp.StatusDuration > 0f)
            {
                foreach (var ent in _lookup.GetEntitiesInRange(coords, comp.Radius))
                    _status.TryAddStatusEffectDuration(ent, comp.StatusEffect!, TimeSpan.FromSeconds(comp.StatusDuration));
            }
        }
    }

    // ---------------------------------------------------------------------
    // Area effects (microhole, winter, acid, etc.)
    // ---------------------------------------------------------------------

    private void OnAreaMapInit(EntityUid uid, StrategicAreaEffectComponent comp, MapInitEvent args)
    {
        if (!comp.Started)
        {
            comp.Started = true;
            comp.StartedAt = _timing.CurTime;
            comp.NextTick = _timing.CurTime;
            comp.NextFreezePulse = _timing.CurTime;
            comp.Expires = _timing.CurTime + TimeSpan.FromSeconds(comp.Duration);
        }
    }

    private float StructMul(EntityUid target) =>
        TryComp<StrategicEmbrittledComponent>(target, out var e) && _timing.CurTime < e.Until
            ? 1f + e.Bonus
            : 1f;

    private static void AddDmg(DamageSpecifier spec, string type, float amount)
    {
        if (spec.DamageDict.TryGetValue(type, out var cur))
            spec.DamageDict[type] = cur + amount;
        else
            spec.DamageDict[type] = amount;
    }

    private void UpdateAreaEffects(float frameTime)
    {
        var query = EntityQueryEnumerator<StrategicAreaEffectComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var comp, out var xform))
        {
            if (!comp.Started)
            {
                comp.Started = true;
                comp.StartedAt = _timing.CurTime;
                comp.NextTick = _timing.CurTime;
                comp.NextFreezePulse = _timing.CurTime;
                comp.Expires = _timing.CurTime + TimeSpan.FromSeconds(comp.Duration);
            }

            if (_timing.CurTime >= comp.Expires)
            {
                QueueDel(uid);
                continue;
            }

            var coords = _xform.GetMapCoordinates(uid, xform);
            comp.Accumulator += frameTime;
            comp.EmpAccumulator += frameTime;

            // Literal document hazard tick: once per second, with ramping structural damage,
            // mob-only damage, cryo embrittlement and freeze pulses.
            if (_timing.CurTime >= comp.NextTick)
            {
                comp.NextTick = _timing.CurTime + TimeSpan.FromSeconds(1);
                var elapsed = (float)(_timing.CurTime - comp.StartedAt).TotalSeconds;
                var mul = 1f + comp.Ramp * elapsed;

                if (comp.Freeze)
                    _emp.EmpPulse(coords, comp.Radius, 100000f, TimeSpan.FromSeconds(3));

                foreach (var t in _lookup.GetEntitiesInRange<DamageableComponent>(coords, comp.Radius))
                {
                    if (t.Owner == uid)
                        continue;

                    var mob = HasComp<MobStateComponent>(t.Owner);
                    var spec = new DamageSpecifier();
                    foreach (var (type, value) in comp.Damage)
                        AddDmg(spec, type, value);
                    if (mob)
                    {
                        foreach (var (type, value) in comp.MobDamage)
                            AddDmg(spec, type, value);
                    }
                    else
                    {
                        var m = mul * StructMul(t.Owner);
                        foreach (var (type, value) in comp.StructDamage)
                            AddDmg(spec, type, value * m);
                        if (comp.Embrittle > 0f)
                        {
                            var embrittled = EnsureComp<StrategicEmbrittledComponent>(t.Owner);
                            embrittled.Bonus = MathF.Max(embrittled.Bonus, comp.Embrittle);
                            embrittled.Until = _timing.CurTime + TimeSpan.FromSeconds(20);
                        }
                    }

                    if (spec.DamageDict.Count > 0)
                        _damageable.TryChangeDamage((t.Owner, t.Comp), spec, comp.IgnoreShields, origin: uid);
                }

                // Legacy/simple area fields.
                if (comp.DamagePerSecond > 0f)
                {
                    if (_proto.TryIndex<Content.Shared.Damage.Prototypes.DamageTypePrototype>(comp.DamageType, out var dmgType))
                    {
                        var spec = new DamageSpecifier(dmgType, comp.DamagePerSecond);
                        foreach (var ent in _lookup.GetEntitiesInRange(coords, comp.Radius))
                        {
                            if (ent == uid || !TryComp<DamageableComponent>(ent, out var dmg))
                                continue;
                            _damageable.TryChangeDamage((ent, dmg), spec, comp.IgnoreShields, origin: uid);
                        }
                    }
                }

                if (comp.Freezes)
                {
                    foreach (var ent in _lookup.GetEntitiesInRange<TemperatureComponent>(coords, comp.Radius))
                    {
                        if (ent.Owner == uid)
                            continue;
                        _temperature.ForceChangeTemperature(ent.Owner, comp.FreezeTemperature, ent.Comp);
                    }
                }

                if (comp.WaterVaporRadius > 0f)
                {
                    foreach (var ent in _lookup.GetEntitiesInRange<FlammableComponent>(coords, comp.WaterVaporRadius))
                    {
                        if (ent.Comp.FireStacks > 0f)
                            _flammable.Extinguish(ent.Owner, ent.Comp);
                    }
                }

                if (!string.IsNullOrEmpty(comp.StatusEffect) && comp.StatusDuration > 0f)
                {
                    foreach (var ent in _lookup.GetEntitiesInRange(coords, comp.Radius))
                        _status.TryAddStatusEffectDuration(ent, comp.StatusEffect!, TimeSpan.FromSeconds(comp.StatusDuration));
                }

                if (comp.RepairBlockRadius > 0f)
                {
                    foreach (var ent in _lookup.GetEntitiesInRange(coords, comp.RepairBlockRadius))
                    {
                        if (!HasComp<RepairableComponent>(ent))
                            continue;
                        var blocked = EnsureComp<RepairBlockedComponent>(ent);
                        var until = _timing.CurTime + TimeSpan.FromSeconds(1f);
                        if (blocked.Expires < until)
                            blocked.Expires = until;
                    }
                }
            }

            if (comp.EmpEnergy > 0f && comp.EmpAccumulator >= MathF.Max(0.5f, comp.EmpInterval))
            {
                comp.EmpAccumulator = 0f;
                _emp.EmpPulse(coords, comp.Radius, comp.EmpEnergy, TimeSpan.FromSeconds(1f));
            }

            // Pull objects toward the centre of the anomaly.
            if (comp.PullStrength > 0f)
            {
                foreach (var ent in _lookup.GetEntitiesInRange<PhysicsComponent>(coords, comp.Radius))
                {
                    if (ent.Owner == uid || ent.Comp.BodyType == BodyType.Static)
                        continue;
                    var entPos = _xform.GetWorldPosition(ent.Owner);
                    var dir = coords.Position - entPos;
                    if (dir.LengthSquared() < 0.01f)
                        continue;
                    dir = dir.Normalized();
                    var vel = ent.Comp.LinearVelocity;
                    _physics.SetLinearVelocity(ent.Owner, vel + dir * comp.PullStrength * frameTime, body: ent.Comp);
                }
            }
        }
    }

    private void UpdateEmbrittled()
    {
        var query = EntityQueryEnumerator<StrategicEmbrittledComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (_timing.CurTime >= comp.Until)
                RemCompDeferred<StrategicEmbrittledComponent>(uid);
        }
    }

    // ---------------------------------------------------------------------
    // Deployed force-field domes
    // ---------------------------------------------------------------------

    private void UpdateDomes()
    {
        var domes = EntityQueryEnumerator<StrategicDomeComponent, TransformComponent>();
        while (domes.MoveNext(out var uid, out var dome, out var domeXform))
        {
            var center = _xform.GetMapCoordinates(uid, domeXform);
            var domeGrid = domeXform.GridUid;

            // Delete projectiles that crossed the outer shell (except projectiles fired by the dome's own grid).
            // Hostile strategic warheads entering from outside detonate instead of merely vanishing.
            foreach (var p in _lookup.GetEntitiesInRange<ProjectileComponent>(center, dome.Radius))
            {
                if (TerminatingOrDeleted(p.Owner))
                    continue;
                if (p.Comp.Shooter is { } shooter && domeGrid != null &&
                    TryComp<TransformComponent>(shooter, out var shooterXform) && shooterXform.GridUid == domeGrid)
                    continue;
                if (Vector2.Distance(_xform.GetWorldPosition(p.Owner), center.Position) <= dome.Radius - 1.5f)
                    continue;

                if (TryComp<StrategicProjectileComponent>(p.Owner, out var strategic) &&
                    !strategic.Played && !strategic.Phase &&
                    strategic.LaunchOrigin is { } start && start.MapId == center.MapId &&
                    Vector2.Distance(start.Position, center.Position) > dome.Radius)
                {
                    _strategicProjectiles.ForceDetonate(p.Owner);
                }
                else
                {
                    QueueDel(p.Owner);
                }
            }
        }
    }

    // ---------------------------------------------------------------------
    // Repair blocking
    // ---------------------------------------------------------------------

    private void OnRepairBlockedDamage(EntityUid uid, RepairBlockedComponent comp, ref BeforeDamageChangedEvent args)
    {
        if (_timing.CurTime > comp.Expires)
            return;
        if (args.Damage.GetTotal() < 0)
        {
            args.CanBeCancelled = true;
            args.Cancelled = true;
        }
    }

    private void OnRepairBlockedInteract(EntityUid uid, RepairBlockedComponent comp, InteractUsingEvent args)
    {
        if (_timing.CurTime > comp.Expires)
            return;
        if (HasComp<RepairableComponent>(uid))
            args.Handled = true;
    }

    private void UpdateRepairBlocks()
    {
        var query = EntityQueryEnumerator<RepairBlockedComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (_timing.CurTime > comp.Expires)
                RemCompDeferred<RepairBlockedComponent>(uid);
        }
    }
}
