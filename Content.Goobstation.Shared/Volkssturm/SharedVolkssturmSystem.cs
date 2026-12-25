// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Goobstation.Shared.Vehicles;
using Content.Shared._Goobstation.Weapons;
using Content.Shared.Actions;
using Content.Shared.Buckle.Components;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Examine;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory.VirtualItem;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Maths;
using Robust.Shared.Network;
using Robust.Shared.Timing;

namespace Content.Goobstation.Shared.Volkssturm;

public sealed partial class SharedVolkssturmSystem : EntitySystem
{
    [Dependency] private SharedActionsSystem _actions = default!;
    [Dependency] private DamageableSystem _damageable = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private MovementSpeedModifierSystem _speed = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private INetManager _net = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<VolkssturmCarriageComponent, StrappedEvent>(OnStrapped);
        SubscribeLocalEvent<VolkssturmCarriageComponent, UnstrappedEvent>(OnUnstrapped);
        SubscribeLocalEvent<VolkssturmCarriageComponent, AttemptShootEvent>(OnAttemptShoot);
        SubscribeLocalEvent<VolkssturmCarriageComponent, GunShotEvent>(OnGunShot);
        SubscribeLocalEvent<VolkssturmCarriageComponent, DamageModifyEvent>(OnCarriageDamage);
        SubscribeLocalEvent<VolkssturmCarriageComponent, RefreshMovementSpeedModifiersEvent>(OnSpeed);
        SubscribeLocalEvent<VolkssturmCarriageComponent, ExaminedEvent>(OnExamine);
        SubscribeLocalEvent<VolkssturmGunnerComponent, GetMountedGunEvent>(OnGetGun);
        SubscribeLocalEvent<VolkssturmGunnerComponent, GetMeleeWeaponEvent>(OnGetMelee);
        SubscribeLocalEvent<VolkssturmGunnerComponent, DamageModifyEvent>(OnGunnerDamage);
    }

    private void OnStrapped(Entity<VolkssturmCarriageComponent> ent, ref StrappedEvent args)
    {
        var user = args.Buckle.Owner;
        if (!HasComp<MobMoverComponent>(user))
            return;

        var gunner = EnsureComp<VolkssturmGunnerComponent>(user);
        gunner.Carriage = ent;
        Dirty(user, gunner);
        _actions.AddAction(user, ref ent.Comp.FaustActionEntity, ent.Comp.FaustAction, ent);
    }

    private void OnUnstrapped(Entity<VolkssturmCarriageComponent> ent, ref UnstrappedEvent args)
    {
        var user = args.Buckle.Owner;
        RemComp<VolkssturmGunnerComponent>(user);
        _actions.RemoveAction(user, ent.Comp.FaustActionEntity);
    }

    /// <summary>True when the active hand holds nothing but the steering grip.</summary>
    private bool HandsOnGrips(Entity<VolkssturmGunnerComponent> ent)
    {
        return _hands.GetActiveItem(ent.Owner) is not { } held
            || TryComp<VirtualItemComponent>(held, out var item) && item.BlockingEntity == ent.Comp.Carriage;
    }

    private void OnGetGun(Entity<VolkssturmGunnerComponent> ent, ref GetMountedGunEvent args)
    {
        // A pistol in the free hand still works as a pistol.
        if (HandsOnGrips(ent) && TryComp<GunComponent>(ent.Comp.Carriage, out var gun))
            args.Gun = (ent.Comp.Carriage, gun);
    }

    private void OnGetMelee(Entity<VolkssturmGunnerComponent> ent, ref GetMeleeWeaponEvent args)
    {
        // Do not punch the air while pulling the trigger.
        if (HandsOnGrips(ent))
            args.Handled = true;
    }

    /// <summary>Angle in degrees between the carriage's nose and a point on the map.</summary>
    public float BearingTo(EntityUid carriage, Vector2 point)
    {
        var delta = point - _transform.GetWorldPosition(carriage);
        if (delta.LengthSquared() < 0.01f)
            return 0f;

        return (float) Math.Abs(Angle.ShortestDistance(_transform.GetWorldRotation(carriage), delta.ToWorldAngle()).Degrees);
    }

    public float CurrentHeat(VolkssturmCarriageComponent comp)
    {
        var elapsed = (float) (_timing.CurTime - comp.HeatUpdated).TotalSeconds;
        return Math.Max(0f, comp.Heat - elapsed * comp.CoolingRate);
    }

    private void OnAttemptShoot(Entity<VolkssturmCarriageComponent> ent, ref AttemptShootEvent args)
    {
        if (args.Cancelled)
            return;

        if (TryComp<VehicleComponent>(ent, out var vehicle) && vehicle.IsBroken)
        {
            args.Cancelled = true;
            args.Message = Loc.GetString("volkssturm-broken");
            return;
        }

        if (ent.Comp.Overheated)
        {
            if (CurrentHeat(ent.Comp) > ent.Comp.RecoverHeat)
            {
                args.Cancelled = true;
                args.Message = Loc.GetString("volkssturm-overheated");
                return;
            }

            ent.Comp.Overheated = false;
            Dirty(ent);
        }

        if (TryComp<GunComponent>(ent, out var gun)
            && gun.ShootCoordinates is { } target
            && BearingTo(ent, _transform.ToMapCoordinates(target).Position) > ent.Comp.CannonHalfAngle)
        {
            args.Cancelled = true;
            args.Message = Loc.GetString("volkssturm-out-of-arc");
        }
    }

    private void OnGunShot(Entity<VolkssturmCarriageComponent> ent, ref GunShotEvent args)
    {
        ent.Comp.Heat = CurrentHeat(ent.Comp) + ent.Comp.HeatPerShot;
        ent.Comp.HeatUpdated = _timing.CurTime;
        ent.Comp.Overheated = ent.Comp.Heat >= ent.Comp.MaxHeat;
        ent.Comp.BracedUntil = _timing.CurTime + ent.Comp.BraceTime;
        ent.Comp.Braced = true;
        Dirty(ent);
        _speed.RefreshMovementSpeedModifiers(ent);
    }

    private void OnSpeed(Entity<VolkssturmCarriageComponent> ent, ref RefreshMovementSpeedModifiersEvent args)
    {
        if (ent.Comp.Fuel <= 0f)
            args.ModifySpeed(ent.Comp.DrySpeed);
        if (ent.Comp.Braced)
            args.ModifySpeed(ent.Comp.BraceSpeed);
    }

    private float Armor(Entity<VolkssturmCarriageComponent> ent, EntityUid origin)
    {
        var bearing = BearingTo(ent, _transform.GetWorldPosition(origin));
        if (bearing <= ent.Comp.FrontHalfAngle)
            return ent.Comp.FrontArmor;

        return bearing >= 180f - ent.Comp.RearHalfAngle ? ent.Comp.RearArmor : ent.Comp.SideArmor;
    }

    private void OnCarriageDamage(Entity<VolkssturmCarriageComponent> ent, ref DamageModifyEvent args)
    {
        // Healing and damage without a source (fire, blasts) are left alone.
        if (args.Origin is not { } origin || !Exists(origin) || !args.Damage.AnyPositive())
            return;

        args.Damage *= Armor(ent, origin);
    }

    private void OnGunnerDamage(Entity<VolkssturmGunnerComponent> ent, ref DamageModifyEvent args)
    {
        if (args.Origin is not { } origin || origin == ent.Owner || !Exists(origin) || !args.Damage.AnyPositive()
            || !TryComp<VolkssturmCarriageComponent>(ent.Comp.Carriage, out var carriage)
            || BearingTo(ent.Comp.Carriage, _transform.GetWorldPosition(origin)) > carriage.FrontHalfAngle)
            return;

        var soaked = args.Damage * carriage.DriverCover;
        args.Damage *= 1f - carriage.DriverCover;

        if (_net.IsServer)
            _damageable.TryChangeDamage(ent.Comp.Carriage, soaked, origin: origin);
    }

    private void OnExamine(Entity<VolkssturmCarriageComponent> ent, ref ExaminedEvent args)
    {
        var fuel = (int) MathF.Ceiling(ent.Comp.Fuel / ent.Comp.MaxFuel * 100f);
        var heat = (int) (CurrentHeat(ent.Comp) / ent.Comp.MaxHeat * 100f);
        args.PushMarkup(Loc.GetString("volkssturm-examine", ("fuel", fuel), ("heat", heat)));
    }
}
