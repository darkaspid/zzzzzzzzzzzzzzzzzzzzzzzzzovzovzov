#define OSOU_BLOODSTREAM
#define OSOU_PULLER
#define OSOU_HELD_SPEED
#define OSOU_CLOTHSPEED
#define OSOU_LISTEN
#define OSOU_RADIO_CHANNELS
#define OSOU_RADIO_RECEIVE
#define OSOU_RADIO_JAM
#define OSOU_PAPER_CONTENT
#define OSOU_SUITSENSOR
#define OSOU_CABLE
#define OSOU_FLASH
#define OSOU_FOOTSTEP_EVENT
#define OSOU_DOOR
#define OSOU_WELD
#define OSOU_SILENT_STEPS
#define OSOU_EXPLOSIVE
#define OSOU_KEYS
using System.Linq;
using System.Numerics;
using Robust.Server.GameObjects;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;
using Content.Shared._OSOU.Negotiator;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Body.Components;
using Content.Shared.Body.Systems;
using Content.Server.Body.Components;
using Content.Server.Body.Systems;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Inventory;
using Content.Shared.Inventory.Events;
using Content.Shared.Clothing;
using Content.Shared.Clothing.Components;
using Content.Shared.Clothing.EntitySystems;
using Content.Shared.Hands;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Server.Hands.Systems;
using Content.Shared.Popups;
using Content.Server.Popups;
using Content.Shared.Stealth;
using Content.Shared.Stealth.Components;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.Components.SolutionManager;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Verbs;
using Content.Shared.DoAfter;
using Content.Shared.Doors;
using Content.Shared.Doors.Components;
using Content.Shared.Doors.Systems;
using Content.Server.Doors.Systems;
using Content.Shared.Tools.Components;
using Content.Shared.Tools.Systems;
using Content.Server.Tools;
using Content.Shared.Movement.Systems;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Events;
using Content.Shared.Weapons.Ranged;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Electrocution;
using Content.Server.Electrocution;
using Content.Shared.Item;
using Content.Shared.Item.ItemToggle;
using Content.Shared.Item.ItemToggle.Components;
using Content.Shared.Tag;
using Content.Shared.Gravity;
using Content.Shared.Medical.SuitSensors;
using Content.Shared.Medical.SuitSensor;
using Content.Server.Medical.SuitSensors;
using Content.Shared.Radio;
using Content.Shared.Radio.Components;
using Content.Shared.Radio.EntitySystems;
using Content.Server.Radio;
using Content.Server.Radio.EntitySystems;
using Content.Shared.Speech;
using Content.Shared.Chat;
using Content.Server.Chat.Systems;
using Content.Server.Chat.Managers;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Throwing;
using Content.Shared.Stunnable;
using Content.Shared.Standing;
using Content.Shared.Examine;
using Content.Shared.Audio;
using Content.Shared.Paper;
using Content.Shared.Flash;
using Content.Shared.Flash.Components;
using Content.Shared.CombatMode;
using Content.Shared.Explosion.Components;
using Content.Shared.Power;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Shared.Wires;
using Content.Shared.Actions;
using Content.Shared.Administration;
using Content.Server.Administration;
using Content.Shared.Input;
using Content.Goobstation.Maths.FixedPoint;
using Content.Shared.Eye;

namespace Content.Server._OSOU.Negotiator;

public sealed partial class OsouSuitSystem : OsouSystemBase
{
    [Dependency] IGameTiming _timing = default!;
    [Dependency] IRobustRandom _random = default!;
    [Dependency] IPrototypeManager _proto = default!;
    [Dependency] MobStateSystem _mobState = default!;
    [Dependency] MobThresholdSystem _thresholds = default!;
    [Dependency] SharedStealthSystem _stealth = default!;
    [Dependency] SharedPopupSystem _popup = default!;
    [Dependency] SharedAudioSystem _audio = default!;
    [Dependency] SharedTransformSystem _xform = default!;
    [Dependency] SharedDoAfterSystem _doAfter = default!;
    [Dependency] MovementSpeedModifierSystem _speed = default!;
    [Dependency] SharedDoorSystem _door = default!;
    [Dependency] SharedMapSystem _map = default!;
    [Dependency] EntityLookupSystem _lookup = default!;
    [Dependency] SharedHandsSystem _hands = default!;
    [Dependency] SharedPointLightSystem _light = default!;
#if OSOU_BLOODSTREAM
    [Dependency] BloodstreamSystem _bloodstream = default!;
    [Dependency] SharedSolutionContainerSystem _solutionContainer = default!;
#endif
#if OSOU_WELD
    [Dependency] WeldableSystem _weld = default!;
#endif
#if OSOU_FLASH
    [Dependency] SharedFlashSystem _flash = default!;
#endif

    private static readonly string[] Types = { "Blunt", "Slash", "Piercing", "Heat", "Cold", "Shock", "Caustic" };
    private static readonly string[] CombatCocktail = { "Omnizine", "Desoxyephedrine", "TranexamicAcid", "Oxycodone" };
    private static readonly string[] ReviveCocktail = { "Saline", "Diphenhydramine", "DexalinPlus", "Pyrazine", "Insulin", "Epinephrine", "Puncturase" };

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<OsouSuitComponent, ClothingGotEquippedEvent>(OnEquipped);
        SubscribeLocalEvent<OsouSuitComponent, ClothingGotUnequippedEvent>(OnUnequipped);
        SubscribeLocalEvent<OsouSuitComponent, InventoryRelayedEvent<DamageModifyEvent>>(OnDamageModify);
        SubscribeLocalEvent<OsouSuitComponent, OsouCloakActionEvent>(OnCloakAction);
        SubscribeLocalEvent<OsouSuitComponent, OsouTeleportShuttleActionEvent>(OnTeleportShuttleAction);
        SubscribeLocalEvent<OsouSuitComponent, OsouTeleportFarActionEvent>(OnTeleportFarAction);
        SubscribeLocalEvent<OsouSuitComponent, OsouFlashlightActionEvent>(OnFlashlightAction);
        SubscribeLocalEvent<OsouSuitComponent, OsouFlashActionEvent>(OnFlashAction);
        SubscribeLocalEvent<OsouSuitComponent, OsouSuitStatusActionEvent>(OnSuitStatusAction);
        SubscribeLocalEvent<OsouSuitComponent, OsouTeleportDoAfterEvent>(OnTeleportDone);
        SubscribeLocalEvent<OsouCloakedComponent, DamageChangedEvent>(OnCloakDamaged);
        SubscribeLocalEvent<ActivateInWorldEvent>(OnDoorActivate);
        SubscribeLocalEvent<OsouMemberComponent, RefreshMovementSpeedModifiersEvent>(OnRefreshSpeed,
            after: new[] { typeof(SharedHandsSystem), typeof(InventorySystem) });
    }

    // ─────────────── привязка к носителю ───────────────
    private void OnEquipped(EntityUid uid, OsouSuitComponent s, ref ClothingGotEquippedEvent args)
    {
        s.Wearer = args.Wearer;
        if (s.Coefs.Count == 0) foreach (var t in Types) s.Coefs[t] = s.BaseCoef;
        s.LastMobState = -1; s.Tourniquet = false; s.DeadSince = null; s.ReviveTried = false;
        RefreshMember(args.Wearer);
        _speed.RefreshMovementSpeedModifiers(args.Wearer);
        Say(uid, s, "КС-6П «Бастион-П»: системы активны.");
    }

    private void OnUnequipped(EntityUid uid, OsouSuitComponent s, ref ClothingGotUnequippedEvent args)
    {
        SetCloak(uid, s, false);
        SetFlashlight(s, false);
        s.Wearer = null;
        RefreshMember(args.Wearer);
        _speed.RefreshMovementSpeedModifiers(args.Wearer);
    }

    private void Say(EntityUid suit, OsouSuitComponent s, string msg, bool force = false)
    {
        if (s.Wearer is not { } w) return;
        if (!force && _timing.CurTime < s.NextMessage) return;
        s.NextMessage = _timing.CurTime + TimeSpan.FromSeconds(1.5);
        _popup.PopupEntity(msg, w, w);
    }

    private bool Spend(EntityUid suit, OsouSuitComponent s, float amount, string what)
    {
        if (s.Charge < amount) { Say(suit, s, $"Недостаточно заряда: {what}.", true); return false; }
        s.Charge -= amount;
        return true;
    }

    // ─────────────── динамическая защита + щит ───────────────
    private void OnDamageModify(EntityUid uid, OsouSuitComponent s, InventoryRelayedEvent<DamageModifyEvent> args)
    {
        var original = args.Args.Damage;
        if (!original.AnyPositive()) return;

        var now = _timing.CurTime;
        var mod = new DamageSpecifier(original);

        // 1) динамические коэффициенты по накопленному профилю
        foreach (var key in mod.DamageDict.Keys.ToArray())
            if (s.Coefs.TryGetValue(key, out var c))
                mod.DamageDict[key] = mod.DamageDict[key] * c;

        // 2) тип последнего удара определяет дальнейшую адаптацию
        var dominant = original.DamageDict.Where(p => p.Value > 0).OrderByDescending(p => p.Value.Float()).Select(p => p.Key).FirstOrDefault();
        if (dominant != null && s.Coefs.ContainsKey(dominant)) Adapt(s, dominant);

        // 3) энергощит поглощает до брони
        var total = mod.GetTotal().Float();
        if (s.Shield > 0f && total > 0f && s.Charge > 0f)
        {
            var absorbed = MathF.Min(s.Shield, total);
            s.Shield -= absorbed;
            if (s.Wearer is { } fxW)
            {
                if (s.Shield <= 0.01f) { Fx("OsouFxShieldBreak", fxW); Snd(OsouConfig.SndShieldBreak, fxW); }
                else if (now >= s.NextFx)
                {
                    s.NextFx = now + TimeSpan.FromSeconds(0.22);
                    Fx("OsouFxShieldHit", fxW); Snd(OsouConfig.SndShieldHit, fxW);
                }
            }
            s.Charge = MathF.Max(0f, s.Charge - absorbed * s.ShieldAbsorbCost);
            mod = mod * ((total - absorbed) / total);
            if (s.Shield <= 0.01f) Say(uid, s, "Энергощит пробит!");
        }
        s.LastHit = now;
        args.Args.Damage = mod;
    }

    private static void Adapt(OsouSuitComponent s, string dominant)
    {
        s.LastDamageType = dominant;
        foreach (var t in Types)
        {
            var c = s.Coefs[t];
            c = t == dominant ? MathF.Max(s.MinCoef, c - s.AdaptStep) : MathF.Min(s.MaxCoef, c + s.AdaptStep * 0.35f);
            s.Coefs[t] = c;
        }
    }

    // ─────────────── главный цикл ───────────────
    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var now = _timing.CurTime;
        var q = EntityQueryEnumerator<OsouSuitComponent>();
        while (q.MoveNext(out var uid, out var s))
        {
            if (s.Wearer is not { } w || Deleted(w)) continue;

            // мегареактор: фоновая регенерация
            if (s.Charge < s.MaxCharge)
                s.Charge = MathF.Min(s.MaxCharge, s.Charge + s.ChargeRegenPerSecond * frameTime);

            // щит
            if (now - s.LastHit > s.ShieldDelay && s.Shield < s.MaxShield && s.Charge > 0f)
            {
                var add = MathF.Min(s.ShieldRegenPerSecond * frameTime, s.MaxShield - s.Shield);
                s.Shield += add;
                s.Charge = MathF.Max(0f, s.Charge - add * s.ShieldChargeCost);
            }

            // невидимость
            if (s.Cloaked)
            {
                s.Charge -= s.CloakDrainPerSecond * frameTime;
                if (s.Charge <= 0f) { s.Charge = 0f; SetCloak(uid, s, false); Say(uid, s, "Маскировка отключена: батарея разряжена.", true); }
            }

            if (now < s.NextUpdate) continue;
            s.NextUpdate = now + TimeSpan.FromSeconds(0.5);
            s.Charge = Math.Clamp(s.Charge, 0f, s.MaxCharge);

            // затухание адаптации
            if (now > s.NextDecay)
            {
                s.NextDecay = now + TimeSpan.FromSeconds(5);
                foreach (var t in Types)
                {
                    var c = s.Coefs[t];
                    s.Coefs[t] = c > s.BaseCoef ? MathF.Max(s.BaseCoef, c - 0.02f) : MathF.Min(s.BaseCoef, c + 0.02f);
                }
            }
            UpdateMedical(uid, s, w, now);
        }
    }

    // ─────────────── медицина ───────────────
    private void UpdateMedical(EntityUid uid, OsouSuitComponent s, EntityUid w, TimeSpan now)
    {
        if (!TryComp<MobStateComponent>(w, out var mob)) return;
        var state = mob.CurrentState;

#if OSOU_BLOODSTREAM
        if (TryComp<BloodstreamComponent>(w, out var blood))
        {
            if (!s.Tourniquet && blood.BleedAmount >= s.TourniquetThreshold && state != MobState.Dead && s.Charge >= s.TourniquetCost)
            {
                s.Charge -= s.TourniquetCost; s.Tourniquet = true;
                Say(uid, s, "Критическое кровотечение: наложен внутренний жгут.", true);
            }
            if (s.Tourniquet)
            {
                if (blood.BleedAmount > s.TourniquetCap) blood.BleedAmount = s.TourniquetCap;
                if (blood.BleedAmount <= 0.05f) s.Tourniquet = false;
            }
        }
#endif

        // всплеск урона
        var total = TryComp<DamageableComponent>(w, out var dmg) ? dmg.TotalDamage.Float() : 0f;
        if (now - s.DamageWindowStart > TimeSpan.FromSeconds(3) || total < s.DamageWindowBase)
        { s.DamageWindowStart = now; s.DamageWindowBase = total; }
        var burst = total - s.DamageWindowBase >= s.DamageBurstThreshold;
        var enteredCrit = state == MobState.Critical && s.LastMobState != (int) MobState.Critical;
        s.LastMobState = (int) state;

        if ((burst || enteredCrit) && state != MobState.Dead && now >= s.NextInject && s.Injectors > 0)
        {
            if (Inject(w, CombatCocktail, s.InjectorUnits))
            {
                s.Injectors--; s.NextInject = now + s.InjectorCooldown; s.DamageWindowBase = total; s.DamageWindowStart = now;
                Say(uid, s, $"Автоинъектор сработал. Осталось: {s.Injectors}.", true);
            }
        }

        // остановка сердца → разряд через 5 секунд
        if (state == MobState.Dead)
        {
            s.DeadSince ??= now;
            if (!s.ReviveTried && now - s.DeadSince >= s.ReviveDelay) { s.ReviveTried = true; TryRevive(uid, s, w); }
        }
        else { s.DeadSince = null; s.ReviveTried = false; }
    }

    private bool Inject(EntityUid target, string[] reagents, float units)
    {
#if OSOU_BLOODSTREAM
        var sol = new Solution();
        foreach (var r in reagents)
        {
            if (_proto.HasIndex<ReagentPrototype>(r)) sol.AddReagent(r, FixedPoint2.New(units));
            else Log.Warning($"[OSOU] реагент {r} отсутствует в репозитории, пропущен");
        }
        if (sol.Volume.Float() <= 0f) return false;
        var okInj = false;
        if (TryComp<SolutionContainerManagerComponent>(target, out var manager)
            && _solutionContainer.TryGetSolution((target, manager), BloodstreamComponent.DefaultBloodSolutionName, out var bloodSol, out _)
            && _solutionContainer.TryAddSolution(bloodSol.Value, sol))
        {
            okInj = true;
            Fx("OsouFxHeal", target); Snd(OsouConfig.SndHeal, target);
        }
        return okInj;
#else
        return false;
#endif
    }

    private void TryRevive(EntityUid uid, OsouSuitComponent s, EntityUid w)
    {
        if (s.Injectors <= 0 || s.Charge < s.ReviveCost) { Say(uid, s, "Реанимация невозможна: нет автоинъектора или заряда.", true); return; }
        if (!_thresholds.TryGetThresholdForState(w, MobState.Dead, out var dead) || !TryComp<DamageableComponent>(w, out var dmg)
            || dmg.TotalDamage >= dead!.Value)
        { Say(uid, s, "Повреждения несовместимы с реанимацией.", true); return; }

        s.Charge -= s.ReviveCost; s.Injectors--;
        _audio.PlayPvs(new SoundPathSpecifier("/Audio/Items/Defib/defib_zap.ogg"), w);
        _mobState.ChangeMobState(w, MobState.Critical);
        Fx("OsouFxZap", w); Fx("OsouFxHeal", w);
        Inject(w, ReviveCocktail, s.InjectorUnits * 0.6f);
        Say(uid, s, "Разряд! Сердечный ритм восстановлен, введён реанимационный коктейль.", true);
    }

    // ─────────────── невидимость ───────────────
    private void SetCloak(EntityUid uid, OsouSuitComponent s, bool on)
    {
        if (s.Wearer is not { } w || on == s.Cloaked) return;
        if (on && !Spend(uid, s, s.CloakMinCharge, "маскировка")) return;
        s.Cloaked = on;
        Fx(on ? "OsouFxCloakOn" : "OsouFxCloakOff", w); Snd(OsouConfig.SndCloak, w);
        if (on)
        {
            var cloak = EnsureComp<OsouCloakedComponent>(w);
            cloak.AddedStealth = !HasComp<StealthComponent>(w);
            EnsureComp<StealthComponent>(w);
            _stealth.SetVisibility(w, -1f);
        }
        else
        {
            var addedStealth = TryComp<OsouCloakedComponent>(w, out var cloak) && cloak.AddedStealth;
            RemComp<OsouCloakedComponent>(w);
            if (addedStealth) RemComp<StealthComponent>(w);
            _stealth.SetVisibility(w, 1f);
        }
#if OSOU_SUITSENSOR
        if (Inv.TryGetSlotEntity(w, "jumpsuit", out var j) && TryComp<SuitSensorComponent>(j, out var sens))
        {
            if (on) { s.PrevSensorMode = (int) sens.Mode; sens.Mode = SuitSensorMode.SensorOff; }
            else sens.Mode = (SuitSensorMode) s.PrevSensorMode;
            Dirty(j.Value, sens);
        }
#endif
        Say(uid, s, on ? "Маскировка включена." : "Маскировка отключена.", true);
    }

    private void OnCloakDamaged(EntityUid uid, OsouCloakedComponent c, DamageChangedEvent args)
    {
        if (!args.DamageIncreased) return;
        if (Inv.TryGetSlotEntity(uid, "outerClothing", out var suit) && TryComp<OsouSuitComponent>(suit, out var s))
            SetCloak(suit.Value, s, false);
    }

    // ─────────────── экзоскелет ───────────────
    private void OnDoorActivate(ActivateInWorldEvent args)
    {
        var uid = args.Target;
        if (args.Handled || !TryComp<DoorComponent>(uid, out var door) || door.State != DoorState.Closed) return;
        if (!Inv.TryGetSlotEntity(args.User, "outerClothing", out var suitUid) || !TryComp<OsouSuitComponent>(suitUid, out var s)) return;
        if (!TryComp<CombatModeComponent>(args.User, out var cm) || !cm.IsInCombatMode) return;   // выламываем только в боевом режиме
        var now = _timing.CurTime;
        if (now < s.NextDoor) return;

        var welded = false;
#if OSOU_WELD
        welded = TryComp<WeldableComponent>(uid, out var weld) && weld.IsWelded;
#endif
        // обычные открытые двери не трогаем — только заваренные/заблокированные
        if (!welded && _door.CanOpen(uid, door)) return;
        if (!Spend(suitUid.Value, s, s.DoorBreakCost, "экзоскелет")) return;

        s.NextDoor = now + TimeSpan.FromSeconds(2);
#if OSOU_WELD
        if (welded) _weld.SetWeldedState(uid, false);
#endif
        _door.StartOpening(uid, door, args.User);
        _audio.PlayPvs(new SoundPathSpecifier("/Audio/Effects/metal_slam5.ogg"), uid);
        _popup.PopupEntity("Экзоскелет вырывает шлюз!", args.User, args.User);
        args.Handled = true;
    }

    private void OnRefreshSpeed(EntityUid uid, OsouMemberComponent c, RefreshMovementSpeedModifiersEvent args)
    {
        if (!Inv.TryGetSlotEntity(uid, "outerClothing", out var suitUid) || !TryComp<OsouSuitComponent>(suitUid, out var s) || s.Charge <= 0f) return;
        float walk = 1f, sprint = 1f;
#if OSOU_HELD_SPEED
        foreach (var item in _hands.EnumerateHeld(uid))
            if (TryComp<HeldSpeedModifierComponent>(item, out var h)) { walk *= h.WalkModifier; sprint *= h.SprintModifier; }
#endif
#if OSOU_PULLER
        if (TryComp<PullerComponent>(uid, out var puller) && puller.Pulling != null)
        { walk *= puller.WalkSpeedModifier; sprint *= puller.SprintSpeedModifier; }
#endif
        if ((walk < 1f || sprint < 1f) && walk > 0f && sprint > 0f)
            args.ModifySpeed(1f / walk, 1f / sprint);
    }

    // ─────────────── телепорт ───────────────
    private void StartTeleport(EntityUid uid, OsouSuitComponent s, bool toShuttle)
    {
        if (s.Wearer is not { } w) return;
        var now = _timing.CurTime;
        if (now < s.NextTeleport) { Say(uid, s, "Телепорт перезаряжается.", true); return; }
        if (s.Charge < s.TeleportCost) { Say(uid, s, "Недостаточно заряда для телепорта.", true); return; }
        var args = new DoAfterArgs(EntityManager, w, s.TeleportDelay, new OsouTeleportDoAfterEvent { ToShuttle = toShuttle }, uid)
        { BreakOnDamage = true, BreakOnMove = false, NeedHand = false };
        if (_doAfter.TryStartDoAfter(args)) Say(uid, s, "Телепортация: удерживайте позицию...", true);
    }

    private void OnTeleportDone(EntityUid uid, OsouSuitComponent s, OsouTeleportDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled || s.Wearer is not { } w) return;
        args.Handled = true;
        if (!Spend(uid, s, s.TeleportCost, "телепорт")) return;

        EntityCoordinates? dest = args.ToShuttle ? FindShuttle(w) : null;
        if (args.ToShuttle && dest == null) { Say(uid, s, "Шаттл ОСОУ не обнаружен — прыгаю в случайную точку.", true); }
        dest ??= RandomFarPoint(w, s.TeleportMinDistance);
        if (dest == null) { s.Charge += s.TeleportCost; Say(uid, s, "Нет безопасной точки для телепорта.", true); return; }

        _audio.PlayPvs(new SoundPathSpecifier("/Audio/Effects/teleport_departure.ogg"), w);
        FxWorld("OsouFxTeleport", w);
        _xform.SetCoordinates(w, dest.Value);
        _xform.AttachToGridOrMap(w);
        FxWorld("OsouFxTeleport", w);
        _audio.PlayPvs(new SoundPathSpecifier("/Audio/Effects/teleport_arrival.ogg"), w);
        s.NextTeleport = _timing.CurTime + s.TeleportCooldown;
    }

    private EntityCoordinates? FindShuttle(EntityUid w)
    {
        var here = Transform(w).GridUid;
        var q = EntityQueryEnumerator<MapGridComponent, MetaDataComponent>();
        while (q.MoveNext(out var gridUid, out var grid, out var meta))
        {
            if (gridUid == here) continue;
            if (!OsouConfig.ShuttleNameHints.Any(h => meta.EntityName.Contains(h, StringComparison.OrdinalIgnoreCase))) continue;
            var p = PickSafeTile(gridUid, grid, null, 0f);
            if (p != null) return p;
        }
        return null;
    }

    private EntityCoordinates? RandomFarPoint(EntityUid w, float minDist)
    {
        var xf = Transform(w);
        if (xf.GridUid is not { } gridUid || !TryComp<MapGridComponent>(gridUid, out var grid)) return null;
        return PickSafeTile(gridUid, grid, _xform.GetWorldPosition(xf), minDist);
    }

    private EntityCoordinates? PickSafeTile(EntityUid gridUid, MapGridComponent grid, Vector2? from, float minDist)
    {
        var tiles = _map.GetAllTiles(gridUid, grid).Where(t => !t.Tile.IsEmpty).ToList();
        _random.Shuffle(tiles);
        foreach (var t in tiles.Take(400))
        {
            var coords = _map.GridTileToLocal(gridUid, grid, t.GridIndices);
            if (from != null && Vector2.Distance(_xform.ToMapCoordinates(coords).Position, from.Value) < minDist) continue;
            var blocked = false;
            foreach (var e in _map.GetAnchoredEntities(gridUid, grid, t.GridIndices))
                if (TryComp<PhysicsComponent>(e, out var p) && p.Hard && p.CanCollide) { blocked = true; break; }
            if (!blocked) return coords;
        }
        return null;
    }

    // ─────────────── фонарь ───────────────
    private void SetFlashlight(OsouSuitComponent s, bool on)
    {
        s.Flashlight = on;
        if (s.Wearer is not { } w || Deleted(w)) return;
        if (on)
        {
            if (HasComp<PointLightComponent>(w)) return;   // чужой фонарь не трогаем
            s.AddedLight = true;
            EnsureComp<PointLightComponent>(w);
            _light.SetRadius(w, 7f); _light.SetEnergy(w, 2.2f); _light.SetColor(w, Color.FromHex("#f5f8ff")); _light.SetEnabled(w, true);
        }
        else if (s.AddedLight)
        {
            s.AddedLight = false;
            RemComp<PointLightComponent>(w);
        }
    }

    // ─────────────── вербы ───────────────
    private void OnCloakAction(EntityUid uid, OsouSuitComponent s, OsouCloakActionEvent args)
    {
        if (s.Wearer == null) return;
        SetCloak(uid, s, !s.Cloaked);
    }

    private void OnTeleportShuttleAction(EntityUid uid, OsouSuitComponent s, OsouTeleportShuttleActionEvent args)
        => StartTeleport(uid, s, true);

    private void OnTeleportFarAction(EntityUid uid, OsouSuitComponent s, OsouTeleportFarActionEvent args)
        => StartTeleport(uid, s, false);

    private void OnFlashlightAction(EntityUid uid, OsouSuitComponent s, OsouFlashlightActionEvent args)
        => SetFlashlight(s, !s.Flashlight);

    private void OnFlashAction(EntityUid uid, OsouSuitComponent s, OsouFlashActionEvent args)
    {
        if (s.Wearer is not { } w) return;
        if (_timing.CurTime < s.NextFlash || s.Charge < 60f) return;
        s.NextFlash = _timing.CurTime + TimeSpan.FromSeconds(20);
        s.Charge -= 60f;
#if OSOU_FLASH_TIMESPAN
        _flash.FlashArea(w, w, 6f, TimeSpan.FromSeconds(4), 0.7f);
#else
        _flash.FlashArea(w, w, 6f, TimeSpan.FromSeconds(4f), 0.7f);
#endif
    }

    private void OnSuitStatusAction(EntityUid uid, OsouSuitComponent s, OsouSuitStatusActionEvent args)
    {
        if (s.Wearer is not { } w) return;
        _popup.PopupEntity($"Заряд {s.Charge:F0}/{s.MaxCharge:F0} · Щит {s.Shield:F0}/{s.MaxShield:F0} · Инъекторов {s.Injectors} · Жгут {(s.Tourniquet ? "наложен" : "нет")} · Адаптация: {(string.IsNullOrEmpty(s.LastDamageType) ? "—" : s.LastDamageType)}", w, w);
    }

    /// <summary>Подзарядка от кабелей (вызывается ботинками).</summary>
    public void AddCharge(EntityUid wearer, float amount)
    {
        if (Inv.TryGetSlotEntity(wearer, "outerClothing", out var suit) && TryComp<OsouSuitComponent>(suit, out var s))
            s.Charge = MathF.Min(s.MaxCharge, s.Charge + amount);
    }

    public bool TrySpendFromWearer(EntityUid wearer, float amount)
    {
        if (!Inv.TryGetSlotEntity(wearer, "outerClothing", out var suit) || !TryComp<OsouSuitComponent>(suit, out var s) || s.Charge < amount) return false;
        s.Charge -= amount; return true;
    }
}
