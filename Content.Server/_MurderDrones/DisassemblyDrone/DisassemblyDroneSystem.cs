// Сгенерировано Add-DisassemblyDrones.ps1
using Content.Shared._MurderDrones.DisassemblyDrone;
using Content.Shared.Actions;
using Content.Shared.DoAfter;
using Content.Shared.Examine;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Damage;
using Content.Goobstation.Maths.FixedPoint;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Ranged.Systems;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Projectiles;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Systems;
using Content.Shared.Popups;
using Content.Shared.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Shared.Temperature.Components;
using Content.Shared.Atmos.Components;
using Content.Server.Body.Systems;
using Content.Shared.Mind.Components;
using Content.Server.Emp;
using Content.Server.Explosion.EntitySystems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Events;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;
using System.Numerics;

namespace Content.Server._MurderDrones.DisassemblyDrone;

public sealed partial class DisassemblyDroneSystem : EntitySystem
{
    [Dependency] DamageableSystem _damageable = default!;
    [Dependency] MobStateSystem _mobState = default!;
    [Dependency] SharedPopupSystem _popup = default!;
    [Dependency] SharedActionsSystem _actions = default!;
    [Dependency] SharedDoAfterSystem _doAfter = default!;
    [Dependency] MovementSpeedModifierSystem _speed = default!;
    [Dependency] BatterySystem _battery = default!;
    [Dependency] BodySystem _body = default!;
    [Dependency] IGameTiming _timing = default!;
    [Dependency] IRobustRandom _random = default!;
    [Dependency] IPrototypeManager _proto = default!;
    [Dependency] SharedGunSystem _gun = default!;
    [Dependency] SharedTransformSystem _transform = default!;
    [Dependency] SharedPhysicsSystem _physics = default!;
    [Dependency] EntityLookupSystem _lookup = default!;
    [Dependency] EmpSystem _emp = default!;
    [Dependency] ExplosionSystem _explosion = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<DisassemblyDroneComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<DisassemblyDroneComponent, ExaminedEvent>(OnExamined);
        SubscribeLocalEvent<DisassemblyDroneComponent, MobStateChangedEvent>(OnMobStateChanged);
        SubscribeLocalEvent<DisassemblyDroneComponent, RefreshMovementSpeedModifiersEvent>(OnRefreshSpeed);
        SubscribeLocalEvent<DisassemblyDroneComponent, DisassemblyTailAcidEvent>(OnTailAcid);
        SubscribeLocalEvent<DisassemblyDroneComponent, DisassemblyArmSwapEvent>(OnArmSwap);
        SubscribeLocalEvent<DisassemblyDroneComponent, DisassemblySetArmModeEvent>(OnSetArmMode);
        SubscribeLocalEvent<DisassemblyDroneComponent, DisassemblyDashEvent>(OnDash);
        SubscribeLocalEvent<DisassemblyDroneComponent, DroneChargeDoAfterEvent>(OnChargeDoAfter);
        SubscribeLocalEvent<DisassemblyDroneComponent, DisassemblyChargeEvent>(OnChargeAction);

        // Снаряды ракетомёта и ЭМИ-установки
        SubscribeLocalEvent<DroneBlastProjectileComponent, StartCollideEvent>(OnBlastCollide);

        // Выстрелы из рук-оружия: штатный Gun стоит на самом доне, мы только берём цену и добавляем веер
        SubscribeLocalEvent<DroneArmWeaponComponent, AttemptShootEvent>(OnAttemptShoot);
        SubscribeLocalEvent<DroneArmWeaponComponent, GunShotEvent>(OnGunShot);

        // Зарядка - отдельное действие дрона. Подписки на BatteryComponent + GetVerbsEvent здесь
        // быть не должно: в форках её уже занимает другая система (BatteryDrinkerSystem), и сервер падает.
    }

    private void OnMapInit(EntityUid uid, DisassemblyDroneComponent comp, MapInitEvent args)
    {
        _actions.AddAction(uid, ref comp.AcidActionEntity, comp.AcidAction);
        _actions.AddAction(uid, ref comp.ChargeActionEntity, comp.ChargeAction);
        // Удалено ActionDisassemblyArmSwap, так как теперь используются отдельные кнопки для каждой руки
        _actions.AddAction(uid, ref comp.DashActionEntity, comp.DashAction);

        // Добавляем действия для смены рук
        _actions.AddAction(uid, ref comp.ArmClawsActionEntity, "ActionDisassemblyArmClaws");
        _actions.AddAction(uid, ref comp.ArmBladeActionEntity, "ActionDisassemblyArmBlade");
        _actions.AddAction(uid, ref comp.ArmMaulActionEntity, "ActionDisassemblyArmMaul");
        _actions.AddAction(uid, ref comp.ArmRocketActionEntity, "ActionDisassemblyArmRocket");
        _actions.AddAction(uid, ref comp.ArmSmgActionEntity, "ActionDisassemblyArmSmg");
        _actions.AddAction(uid, ref comp.ArmEmpActionEntity, "ActionDisassemblyArmEmp");
        _actions.AddAction(uid, ref comp.ArmShurikenActionEntity, "ActionDisassemblyArmShuriken");

        ApplyArmMode(uid, comp);

        if (comp.ChargeActionEntity == null || comp.AcidActionEntity == null
            || comp.DashActionEntity == null)
            Log.Warning($"[Drone] {ToPrettyString(uid)}: some actions were NOT created - check [ERRO] proto lines about ActionDisassembly*");
    }

    // ------------------------------------------------------------------ сменные руки

    private void OnArmSwap(EntityUid uid, DisassemblyDroneComponent comp, DisassemblyArmSwapEvent args)
    {
        if (args.Handled || comp.PermaDead)
            return;

        var count = Enum.GetValues<DisassemblyArmMode>().Length;
        comp.ArmMode = (DisassemblyArmMode) (((int) comp.ArmMode + 1) % count);
        ApplyArmMode(uid, comp);
        args.Handled = true;

        _popup.PopupEntity(Loc.GetString($"disassembly-drone-arm-{comp.ArmMode.ToString().ToLowerInvariant()}"),
            uid, uid);
    }

    private void OnSetArmMode(EntityUid uid, DisassemblyDroneComponent comp, DisassemblySetArmModeEvent args)
    {
        Log.Info($"[Drone Server] OnSetArmMode called: Mode='{args.Mode}', Performer={ToPrettyString(args.Performer)}, Action={ToPrettyString(args.Action)}");

        if (args.Handled || comp.PermaDead)
            return;

        if (!Enum.TryParse<DisassemblyArmMode>(args.Mode, true, out var mode))
        {
            Log.Error($"[Drone] invalid arm mode '{args.Mode}'");
            return;
        }

        comp.ArmMode = mode;
        ApplyArmMode(uid, comp);
        args.Handled = true;

        _popup.PopupEntity(Loc.GetString($"disassembly-drone-arm-{comp.ArmMode.ToString().ToLowerInvariant()}"),
            uid, uid);
    }

    private void ApplyArmMode(EntityUid uid, DisassemblyDroneComponent comp)
    {
        ApplyArmWeapon(uid, comp);
        ApplyArmMelee(uid, comp);
    }

    private static string? WeaponPrototype(DisassemblyArmMode mode)
    {
        return mode switch
        {
            DisassemblyArmMode.Rocket => "DisassemblyArmRocket",
            DisassemblyArmMode.Smg => "DisassemblyArmSmg",
            DisassemblyArmMode.Emp => "DisassemblyArmEmp",
            DisassemblyArmMode.Shuriken => "DisassemblyArmShuriken",
            _ => null,
        };
    }

    /// <summary>
    /// Оружейная форма = настоящее оружие на самом доне: Gun + BasicEntityAmmoProvider из прототипа DisassemblyArm*.
    /// В ближних формах этих компонентов нет, и ЛКМ работает как обычный удар.
    /// </summary>
    private void ApplyArmWeapon(EntityUid uid, DisassemblyDroneComponent comp)
    {
        RemComp<GunComponent>(uid);
        RemComp<DroneAmmoProviderComponent>(uid);
        RemComp<BasicEntityAmmoProviderComponent>(uid);
        RemComp<DroneArmWeaponComponent>(uid);

        var protoId = WeaponPrototype(comp.ArmMode);
        if (protoId == null)
            return;

        if (!_proto.HasIndex<EntityPrototype>(protoId))
        {
            Log.Error($"[Drone] prototype '{protoId}' not found - check Resources/Prototypes/_MurderDrones/disassembly_drone_arms.yml and prototype loading errors");
            return;
        }

        var registry = _proto.Index<EntityPrototype>(protoId).Components;
        EntityManager.AddComponents(uid, registry, false);

        if (TryComp<GunComponent>(uid, out var gunComp))
        {
            gunComp.SoundGunshotModified = gunComp.SoundGunshot;
            gunComp.CameraRecoilScalarModified = gunComp.CameraRecoilScalar;
            gunComp.AngleIncreaseModified = gunComp.AngleIncrease;
            gunComp.AngleDecayModified = gunComp.AngleDecay;
            gunComp.MaxAngleModified = gunComp.MaxAngle;
            gunComp.MinAngleModified = gunComp.MinAngle;
            gunComp.ShotsPerBurstModified = gunComp.ShotsPerBurst;
            gunComp.FireRateModified = gunComp.FireRate;
            gunComp.ProjectileSpeedModified = gunComp.ProjectileSpeed;
            gunComp.BurstFireRateModified = gunComp.BurstFireRate;
            gunComp.BurstCooldownModified = gunComp.BurstCooldown;
            _gun.RefreshModifiers((uid, gunComp));
            Dirty(uid, gunComp);
        }
    }

    private void ApplyArmMelee(EntityUid uid, DisassemblyDroneComponent comp)
    {
        if (!TryComp<MeleeWeaponComponent>(uid, out var melee))
            return;

        var dmg = new DamageSpecifier();
        float rate;

        switch (comp.ArmMode)
        {
            case DisassemblyArmMode.Blade:
                dmg.DamageDict["Slash"] = FixedPoint2.New(26);
                dmg.DamageDict["Piercing"] = FixedPoint2.New(4);
                rate = 1.1f;
                break;
            case DisassemblyArmMode.Maul:
                dmg.DamageDict["Blunt"] = FixedPoint2.New(38);
                rate = 0.7f;
                break;
            case DisassemblyArmMode.Rocket:
            case DisassemblyArmMode.Smg:
            case DisassemblyArmMode.Emp:
            case DisassemblyArmMode.Shuriken:
                // Руки заняты оружием: ближний бой слабый
                dmg.DamageDict["Blunt"] = FixedPoint2.New(5);
                rate = 1f;
                break;
            default: // Claws
                dmg.DamageDict["Slash"] = FixedPoint2.New(14);
                dmg.DamageDict["Piercing"] = FixedPoint2.New(6);
                rate = 1.8f;
                break;
        }

        melee.Damage = dmg;
        melee.AttackRate = rate;
        Dirty(uid, melee);
    }

    // ------------------------------------------------------------------ стрельба из рук

    // Не хватает заряда - выстрел отменяется (иначе дрон мог бы застрелиться насмерть)
    private void OnAttemptShoot(EntityUid uid, DroneArmWeaponComponent weapon, ref AttemptShootEvent args)
    {
        if (!TryComp<DisassemblyDroneComponent>(uid, out var drone))
            return;

        if (!drone.PermaDead && drone.Charge > weapon.ChargeCost + 1f)
            return;

        args.Cancelled = true;

        var now = _timing.CurTime;
        if (now < weapon.NextWarning)
            return;

        weapon.NextWarning = now + TimeSpan.FromSeconds(2);
        _popup.PopupEntity(Loc.GetString("disassembly-drone-popup-no-charge"), uid, uid, PopupType.SmallCaution);
    }

    // Выстрел состоялся: списываем заряд и добавляем боковые снаряды (веер сюрикенов)
    private void OnGunShot(EntityUid uid, DroneArmWeaponComponent weapon, ref GunShotEvent args)
    {
        if (!TryComp<DisassemblyDroneComponent>(uid, out var drone))
            return;

        if (weapon.ExtraProjectile is { } extra && weapon.ExtraAngles.Count > 0)
        {
            foreach (var (shotUid, _) in args.Ammo)
            {
                if (shotUid is not { } first || TerminatingOrDeleted(first))
                    continue;

                // Направление веера берём по реальному полёту основного снаряда
                var velocity = _physics.GetMapLinearVelocity(first);
                if (velocity.LengthSquared() < 0.01f)
                    continue;

                var dir = Vector2.Normalize(velocity);
                var origin = _transform.GetMapCoordinates(uid);
                var gunVelocity = _physics.GetMapLinearVelocity(uid);

                foreach (var degrees in weapon.ExtraAngles)
                {
                    var proj = Spawn(extra, origin);
                    _gun.ShootProjectile(proj, Rotate(dir, degrees), gunVelocity, uid, uid, weapon.ExtraSpeed);
                }

                break;
            }
        }

        AddCharge(uid, drone, -weapon.ChargeCost);
    }

    private static Vector2 Rotate(Vector2 v, float degrees)
    {
        var angle = degrees * MathF.PI / 180f;
        return new Vector2(
            v.X * MathF.Cos(angle) - v.Y * MathF.Sin(angle),
            v.X * MathF.Sin(angle) + v.Y * MathF.Cos(angle));
    }

    // Взрыв ракеты / ЭМИ-импульс в месте попадания.
    // Условия те же, что у штатной ProjectileSystem: считается только фикстура снаряда и только "жёсткая"
    // цель. Раньше взрыв срабатывал от любого касания (в том числе нежёстких фикстур рядом с дроном),
    // поэтому ракета рвалась прямо на стрелке.
    private void OnBlastCollide(EntityUid uid, DroneBlastProjectileComponent comp, ref StartCollideEvent args)
    {
        if (comp.Detonated || TerminatingOrDeleted(uid))
            return;

        if (args.OurFixtureId != "projectile" || !args.OtherFixture.Hard)
            return;

        TryComp<ProjectileComponent>(uid, out var projectile);
        var shooter = projectile?.Shooter;
        if (args.OtherEntity == shooter)
            return;

        comp.Detonated = true;
        var coords = _transform.GetMapCoordinates(uid);

        switch (comp.Kind)
        {
            case DroneBlastKind.Rocket:
                _explosion.QueueExplosion(coords, "Default", comp.RocketIntensity, comp.RocketSlope,
                    comp.RocketMaxTileIntensity, shooter);
                break;
            case DroneBlastKind.Emp:
                _emp.EmpPulse(coords, comp.EmpRange, comp.EmpEnergyConsumption, TimeSpan.FromSeconds(comp.EmpDuration));
                break;
        }

        QueueDel(uid);
    }

    // ------------------------------------------------------------------ рывок-телепорт

    private void OnDash(EntityUid uid, DisassemblyDroneComponent comp, DisassemblyDashEvent args)
    {
        Log.Info($"[Drone] dash requested by {ToPrettyString(uid)} handled={args.Handled} permaDead={comp.PermaDead}");

        if (args.Handled || comp.PermaDead)
            return;

        // Рывок - мгновенное действие: направление берём из того, куда смотрит дрон
        // (в боевом режиме персонаж поворачивается к курсору).
        var facing = _transform.GetWorldRotation(uid).GetDir().ToVec();
        if (facing.LengthSquared() < 0.01f)
            return;

        var from = _transform.GetMapCoordinates(uid);
        var norm = Vector2.Normalize(facing);
        var length = comp.DashMaxDistance;
        var destination = new MapCoordinates(from.Position + norm * length, from.MapId);

        // 1. Собираем всё, что лежит вдоль линии рывка (шаг 0.5 тайла)
        var victims = new HashSet<EntityUid>();
        for (var d = 0.5f; d <= length + 0.5f; d += 0.5f)
        {
            var point = new MapCoordinates(from.Position + norm * d, from.MapId);
            foreach (var found in _lookup.GetEntitiesInRange(point, comp.DashHalfWidth))
                victims.Add(found);
        }

        victims.Remove(uid);

        // 2. Сначала отмечаем рывок выполненным, затем телепорт - до разрушений
        args.Handled = true;

        try
        {
            _transform.SetMapCoordinates(uid, destination);
            _transform.AttachToGridOrMap(uid);
            Log.Info($"[Drone] dash: teleported {ToPrettyString(uid)} {from.Position} -> {destination.Position} ({length:F1} tiles), {victims.Count} entities on path");
        }
        catch (Exception e)
        {
            Log.Error($"[Drone] dash: teleport failed: {e}");
            return;
        }

        // 3. Сносим всё на пути. Сбой на одной цели не должен ломать остальные.
        foreach (var victim in victims)
        {
            // Свои вещи (одежду, предметы в руках) рывок не ломает
            if (TerminatingOrDeleted(victim) || Transform(victim).ParentUid == uid)
                continue;

            try
            {
                SmashDashVictim(victim, comp);
            }
            catch (Exception e)
            {
                Log.Error($"[Drone] dash: failed to smash {victim}: {e}");
            }
        }

        AddCharge(uid, comp, -comp.DashChargeCost);
    }

    private void SmashDashVictim(EntityUid victim, DisassemblyDroneComponent comp)
    {
        if (TerminatingOrDeleted(victim) || HasComp<MapComponent>(victim) || HasComp<MapGridComponent>(victim)
            || HasComp<DisassemblyDroneComponent>(victim))
            return;

        // Живые: тяжёлый урон
        if (HasComp<MobStateComponent>(victim))
        {
            var crush = new DamageSpecifier();
            crush.DamageDict["Slash"] = FixedPoint2.New(120);
            crush.DamageDict["Blunt"] = FixedPoint2.New(80);
            _damageable.TryChangeDamage(victim, crush, true, false);
            return;
        }

        // Призраки и прочие "души" не трогаем
        if (HasComp<MindContainerComponent>(victim))
            return;

        // Конструкции и предметы с здоровьем: урон, заведомо превышающий пороги разрушения
        if (HasComp<DamageableComponent>(victim))
        {
            var smash = new DamageSpecifier();
            smash.DamageDict["Structural"] = FixedPoint2.New(comp.DashStructureDamage);
            smash.DamageDict["Blunt"] = FixedPoint2.New(comp.DashStructureDamage);
            _damageable.TryChangeDamage(victim, smash, true, false);
        }
    }

    private void OnExamined(EntityUid uid, DisassemblyDroneComponent comp, ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;

        args.PushMarkup(Loc.GetString("disassembly-drone-examine-charge", ("charge", (int) comp.Charge)));
    }

    private void OnRefreshSpeed(EntityUid uid, DisassemblyDroneComponent comp, RefreshMovementSpeedModifiersEvent args)
    {
        if (comp.Slowed)
            args.ModifySpeed(0.6f, 0.6f);
    }

    // Мёртвый навсегда остаётся мёртвым: дефибриллятор, лечение и т.п. не помогут.
    private void OnMobStateChanged(EntityUid uid, DisassemblyDroneComponent comp, MobStateChangedEvent args)
    {
        if (comp.PermaDead && args.NewMobState != MobState.Dead)
            _mobState.ChangeMobState(uid, MobState.Dead);
    }

    // ------------------------------------------------------------------ зарядка

    // Действие "Подзарядиться": выбрать любой объект с батареей (СМЭС, подстанция, АПЦ, ячейка...)
    private void OnChargeAction(EntityUid uid, DisassemblyDroneComponent comp, DisassemblyChargeEvent args)
    {
        if (args.Handled || comp.PermaDead)
            return;

        var target = args.Target;

        if (!HasComp<BatteryComponent>(target))
        {
            _popup.PopupEntity(Loc.GetString("disassembly-drone-popup-not-source"), uid, uid);
            return;
        }

        args.Handled = true;

        _doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, uid, TimeSpan.FromSeconds(0.5),
            new DroneChargeDoAfterEvent(), uid, target: target, used: target)
        {
            BreakOnMove = true,
            NeedHand = false,
        });
    }

    private void OnChargeDoAfter(EntityUid uid, DisassemblyDroneComponent comp, DroneChargeDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled || comp.PermaDead || args.Target is not { } source)
            return;

        var available = _battery.GetCharge(source);
        var take = MathF.Min(available, comp.DrawPerPulse);

        if (take <= 0.01f)
        {
            _popup.PopupEntity(Loc.GetString("disassembly-drone-popup-source-empty"), uid, uid);
            args.Handled = true;
            return;
        }

        _battery.UseCharge(source, take);
        args.Handled = true;
        args.Repeat = true; // качает энергию, пока дрон не отойдёт или источник не опустеет

        var gained = take / comp.JoulesPerPercent;
        AddCharge(uid, comp, gained);

        if (!comp.PermaDead)
            _popup.PopupEntity($"+{gained:F1}% ({comp.Charge:F0}%)", uid, uid);
    }

    /// <summary>Добавить (или отнять, если отрицательное) заряд в %. Возвращает false, если дрон погиб.</summary>
    private bool AddCharge(EntityUid uid, DisassemblyDroneComponent comp, float percent)
    {
        comp.Charge += percent;

        if (comp.Charge <= 0f)
        {
            comp.Charge = 0f;
            _popup.PopupEntity(Loc.GetString("disassembly-drone-popup-dead-empty"), uid, uid, PopupType.LargeCaution);
            comp.PermaDead = true;
            _mobState.ChangeMobState(uid, MobState.Dead);
            return false;
        }

        if (comp.Charge >= comp.MaxCharge)
        {
            comp.Charge = comp.MaxCharge;
            comp.PermaDead = true;
            _popup.PopupCoordinates(Loc.GetString("disassembly-drone-popup-dead-overload"),
                Transform(uid).Coordinates, PopupType.LargeCaution);
            _body.GibBody(uid, true);
            return false;
        }

        if (comp.Charge >= comp.MaxCharge * 0.85f && percent > 0f)
            _popup.PopupEntity(Loc.GetString("disassembly-drone-popup-high"), uid, uid, PopupType.MediumCaution);

        return true;
    }

    // ------------------------------------------------------------------ хвост с наноацидом

    private void OnTailAcid(EntityUid uid, DisassemblyDroneComponent comp, DisassemblyTailAcidEvent args)
    {
        if (args.Handled || comp.PermaDead)
            return;

        var target = args.Target;
        if (target == uid || !HasComp<DamageableComponent>(target))
            return;

        var acid = new DamageSpecifier();
        acid.DamageDict["Caustic"] = FixedPoint2.New(comp.AcidDamage);
        _damageable.TryChangeDamage(target, acid, true);

        args.Handled = true;
        AddCharge(uid, comp, -comp.AcidChargeCost);
    }

    // ------------------------------------------------------------------ тик: перегрев, регенерация, расход

    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<DisassemblyDroneComponent, DamageableComponent, MobStateComponent>();

        while (query.MoveNext(out var uid, out var drone, out var damageable, out _))
        {
            if (drone.PermaDead || now < drone.NextUpdate)
                continue;

            drone.NextUpdate = now + TimeSpan.FromSeconds(1);
            Tick(uid, drone, damageable);
        }
    }

    private void Tick(EntityUid uid, DisassemblyDroneComponent drone, DamageableComponent damageable)
    {
        // 1. Регенерация (до перегрева, чтобы жар мог её "перебить")
        var healed = FixedPoint2.Zero;
        var remaining = FixedPoint2.New(drone.RegenPerSecond);
        var heal = new DamageSpecifier();

        foreach (var (type, amount) in damageable.Damage.DamageDict)
        {
            if (amount <= FixedPoint2.Zero || remaining <= FixedPoint2.Zero)
                continue;

            var part = FixedPoint2.Min(amount, remaining);
            heal.DamageDict[type] = -part;
            remaining -= part;
            healed += part;
        }

        if (healed > FixedPoint2.Zero)
            _damageable.TryChangeDamage(uid, heal, true, false);

        // 2. Перегрев: горит или тело нагрето выше порога
        var heat = 0f;

        if (TryComp<TemperatureComponent>(uid, out var temp) && temp.CurrentTemperature > drone.OverheatTemperature)
        {
            var excess = temp.CurrentTemperature - drone.OverheatTemperature;
            heat = drone.OverheatDamagePerSecond * Math.Clamp(1f + excess / 100f, 1f, 4f);
        }

        if (TryComp<FlammableComponent>(uid, out var flammable) && flammable.OnFire)
            heat = MathF.Max(heat, drone.OverheatDamagePerSecond * 1.5f);

        if (heat > 0f)
        {
            var burn = new DamageSpecifier();
            burn.DamageDict["Heat"] = FixedPoint2.New(heat);
            _damageable.TryChangeDamage(uid, burn, true, false);

            if (_random.Prob(0.3f))
                _popup.PopupEntity(Loc.GetString("disassembly-drone-popup-overheat"), uid, uid, PopupType.SmallCaution);
        }

        // 3. Расход заряда: фоновый + цена регенерации
        if (!AddCharge(uid, drone, -(drone.IdleDrainPerSecond + healed.Float() * drone.RegenChargeCost)))
            return;

        // 4. Замедление при низком заряде
        var slow = drone.Charge < drone.LowChargeThreshold;
        if (slow != drone.Slowed)
        {
            drone.Slowed = slow;
            _speed.RefreshMovementSpeedModifiers(uid);

            if (slow)
                _popup.PopupEntity(Loc.GetString("disassembly-drone-popup-low"), uid, uid, PopupType.MediumCaution);
        }
    }
}
