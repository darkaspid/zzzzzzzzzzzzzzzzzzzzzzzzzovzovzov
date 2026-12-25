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
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Timing;
using Robust.Shared.Prototypes;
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
using Content.Goobstation.Common.Movement;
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
using Content.Shared.Physics;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;

namespace Content.Server._OSOU.Negotiator;

public sealed partial class OsouBootsSystem : OsouSystemBase
{
    [Dependency] IGameTiming _timing = default!;
    [Dependency] SharedGravitySystem _gravity = default!;
    [Dependency] ItemToggleSystem _toggle = default!;
    [Dependency] EntityLookupSystem _lookup = default!;
    [Dependency] SharedTransformSystem _xform = default!;
    [Dependency] SharedPopupSystem _popup = default!;
    [Dependency] MovementSpeedModifierSystem _speed = default!;
    [Dependency] DamageableSystem _damageable = default!;
    [Dependency] MobStateSystem _mobState = default!;
    [Dependency] TagSystem _tag = default!;
    [Dependency] OsouSuitSystem _suit = default!;
    [Dependency] SharedPhysicsSystem _physics = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<OsouBootsComponent, ClothingGotEquippedEvent>(OnEquipped);
        SubscribeLocalEvent<OsouBootsComponent, ClothingGotUnequippedEvent>(OnUnequipped);
        SubscribeLocalEvent<OsouBootsComponent, InventoryRelayedEvent<ElectrocutionAttemptEvent>>(OnElectrocute);
        SubscribeLocalEvent<OsouBootsComponent, OsouJetpackActionEvent>(OnJetpackAction);
        SubscribeLocalEvent<OsouBootsComponent, OsouWallGripActionEvent>(OnWallGripAction);
        SubscribeLocalEvent<OsouBootsComponent, OsouAutoMagnetActionEvent>(OnAutoMagnetAction);
        SubscribeLocalEvent<GunComponent, DroppedEvent>(OnGunDropped);
    }

    private void OnEquipped(EntityUid uid, OsouBootsComponent b, ref ClothingGotEquippedEvent args)
    {
        b.Wearer = args.Wearer;
        RefreshMember(args.Wearer);
        ForceNoSlow(uid);
        _speed.RefreshMovementSpeedModifiers(args.Wearer);
    }

    private void OnUnequipped(EntityUid uid, OsouBootsComponent b, ref ClothingGotUnequippedEvent args)
    {
        SetAir(b, args.Wearer, false);
        b.Wearer = null;
        RefreshMember(args.Wearer);
    }

    private void ForceNoSlow(EntityUid boots)
    {
#if OSOU_CLOTHSPEED
        EnsureComp<SpeedModifierImmunityComponent>(boots);
#endif
    }

    // ─────────────── заземление ───────────────
    private void OnElectrocute(EntityUid uid, OsouBootsComponent b, InventoryRelayedEvent<ElectrocutionAttemptEvent> args)
    {
        if (b.Wearer is not { } w) return;
        args.Args.SiemensCoefficient *= (1f - b.GroundedFraction);

        var now = _timing.CurTime;
        if (now < b.NextShock) return;
        b.NextShock = now + TimeSpan.FromSeconds(1);

        foreach (var ent in _lookup.GetEntitiesInRange<MobStateComponent>(Transform(w).Coordinates, b.GroundShockRange))
        {
            if (ent.Owner == w) continue;
            if (Inv.TryGetSlotEntity(ent.Owner, "shoes", out var shoes) && HasComp<OsouBootsComponent>(shoes)) continue;   // свои магнитки — иммунитет
            var spec = new DamageSpecifier();
            spec.DamageDict["Shock"] = FixedPoint2.New(b.GroundShockDamage);
            _damageable.TryChangeDamage(ent.Owner, spec, origin: w);
            _popup.PopupEntity("Разряд уходит в пол!", ent.Owner, ent.Owner);
        }
    }

    // ─────────────── притягивание оружия ───────────────
    private void OnGunDropped(EntityUid gun, GunComponent comp, DroppedEvent args)
    {
        var user = args.User;
        if (!Inv.TryGetSlotEntity(user, "shoes", out var shoes)
            || !TryComp<OsouBootsComponent>(shoes, out var boots)
            || boots.Wearer != user) return;
        var down = _mobState.IsIncapacitated(user) || HasByName(user, "KnockedDown") || HasByName(user, "Stunned");
        if (!down) return;
        _xform.SetCoordinates(gun, Transform(user).Coordinates);
        _popup.PopupEntity("Магнитное поле притянуло оружие к ногам.", user, user);
    }

    // ─────────────── цикл: магнит, джетпак, стены, кабели ───────────────
    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var now = _timing.CurTime;
        var q = EntityQueryEnumerator<OsouBootsComponent>();
        while (q.MoveNext(out var uid, out var b))
        {
            if (b.Wearer is not { } w) { b.AddedAir = false; continue; }

            // воздушное движение: джетпак или прилипание к стене
            if (b.Jetpack)
            {
                if (_suit.TrySpendFromWearer(w, b.JetpackDrainPerSecond * frameTime))
                {
                    SetAir(b, w, true);
                    ApplyFlight(w, frameTime, b.JetpackClimbSpeed, b.JetpackDescendSpeed, hover: b.JetpackHover);
                }
                else
                {
                    b.Jetpack = false;
                    _popup.PopupEntity("Джетпак: энергия кончилась.", w, w);
                    SetAir(b, w, false);
                }
            }
            else if (b.WallGrip)
            {
                var gripping = NearWall(w);
                SetAir(b, w, gripping);
                if (gripping)
                    ApplyFlight(w, frameTime, b.WallClimbSpeed, b.WallDescendSpeed, hover: false);
            }
            else
            {
                SetAir(b, w, false);
            }

            if (now < b.NextUpdate) continue;
            b.NextUpdate = now + TimeSpan.FromSeconds(0.5);
            ForceNoSlow(uid);

            var weightless = _gravity.IsWeightless(w);

            // умное притягивание
            if (b.AutoMagnet && !b.Jetpack && weightless && HasComp<ItemToggleComponent>(uid) && !_toggle.IsActivated(uid))
            { _toggle.TryActivate(uid, w); _popup.PopupEntity("Гравитация пропала — магнитки включены.", w, w); }

#if OSOU_CABLE
            if (!weightless) RechargeFromCable(w);
#endif
        }
    }

    // Тяга: вертикаль управляется клавишами W/S (через WishDir), без ввода — висим/медленно набираем высоту.
    private void ApplyFlight(EntityUid w, float frameTime, float climb, float descend, bool hover)
    {
        if (_mobState.IsIncapacitated(w)) return;
        if (!TryComp<PhysicsComponent>(w, out var phys)) return;

        var vel = phys.LinearVelocity;
        var wishY = 0f;
        if (TryComp<InputMoverComponent>(w, out var mover))
            wishY = mover.WishDir.Y;

        var targetY = wishY > 0.3f ? climb
                    : wishY < -0.3f ? -descend
                    : hover ? climb * 0.3f : 0f;

        var nv = new Vector2(vel.X * MathF.Max(0f, 1f - 4f * frameTime), targetY);
        if (nv != vel)
            _physics.SetLinearVelocity(w, nv, body: phys);
    }

    private void SetAir(OsouBootsComponent b, EntityUid w, bool on)
    {
        if (on == b.AddedAir) return;
        b.AddedAir = on;
        if (on) EnsureComp<CanMoveInAirComponent>(w); else RemComp<CanMoveInAirComponent>(w);
    }

    // Стена рядом по горизонтали/сверху и игрок не на земле → можно цепляться.
    private bool NearWall(EntityUid w)
    {
        if (!TryComp<PhysicsComponent>(w, out var phys) || phys.BodyStatus == BodyStatus.OnGround)
            return false;

        var mapPos = _xform.GetMapCoordinates(w);
        foreach (var dir in WallDirs)
        {
            var ray = new CollisionRay(mapPos.Position, dir, (int) CollisionGroup.WallLayer);
            foreach (var hit in _physics.IntersectRay(mapPos.MapId, ray, 0.75f, w, false))
            {
                if (hit.HitEntity == w || HasComp<MobStateComponent>(hit.HitEntity))
                    continue;
                return true;
            }
        }
        return false;
    }

#if OSOU_CABLE
    private void RechargeFromCable(EntityUid w)
    {
        foreach (var cable in _lookup.GetEntitiesInRange<CableComponent>(Transform(w).Coordinates, 0.45f))
        {
            var rate = cable.Comp.CableType switch
            {
                CableType.HighVoltage => 70f,
                CableType.MediumVoltage => 35f,
                _ => 12f,
            };
            _suit.AddCharge(w, rate * 0.5f);
            return;
        }
    }
#endif

    private static readonly Vector2[] WallDirs = { Vector2.UnitX, -Vector2.UnitX, Vector2.UnitY };

    private void OnJetpackAction(EntityUid uid, OsouBootsComponent b, OsouJetpackActionEvent args)
    {
        b.Jetpack = !b.Jetpack;
        if (b.Wearer is { } w) _popup.PopupEntity(b.Jetpack ? "Джетпак включён." : "Джетпак выключен.", w, w);
    }

    private void OnWallGripAction(EntityUid uid, OsouBootsComponent b, OsouWallGripActionEvent args)
    {
        b.WallGrip = !b.WallGrip;
        if (b.Wearer is { } w) _popup.PopupEntity(b.WallGrip ? "Прилипание к стенам включено." : "Прилипание к стенам выключено.", w, w);
    }

    private void OnAutoMagnetAction(EntityUid uid, OsouBootsComponent b, OsouAutoMagnetActionEvent args)
    {
        b.AutoMagnet = !b.AutoMagnet;
        if (b.Wearer is { } w) _popup.PopupEntity(b.AutoMagnet ? "Авто-магнит включён." : "Авто-магнит выключен.", w, w);
    }
}
