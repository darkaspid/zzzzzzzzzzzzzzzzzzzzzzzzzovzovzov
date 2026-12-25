// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Goobstation.Shared.Vehicles;
using Content.Goobstation.Shared.Volkssturm;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Interaction;
using Content.Shared.Movement.Systems;
using Content.Shared.Popups;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;
using Robust.Shared.Timing;

namespace Content.Goobstation.Server.Volkssturm;

public sealed partial class VolkssturmSystem : EntitySystem
{
    [Dependency] private SharedVolkssturmSystem _volkssturm = default!;
    [Dependency] private SharedAppearanceSystem _appearance = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private DamageableSystem _damageable = default!;
    [Dependency] private SharedGunSystem _gun = default!;
    [Dependency] private ItemSlotsSystem _slots = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private MovementSpeedModifierSystem _speed = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private IGameTiming _timing = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<VolkssturmCarriageComponent, VolkssturmFaustActionEvent>(OnFaust);
        SubscribeLocalEvent<VolkssturmCarriageComponent, InteractUsingEvent>(OnRefuel);
        SubscribeLocalEvent<VolkssturmCarriageComponent, MapInitEvent>((u, c, _) => UpdateFaust((u, c)));
        SubscribeLocalEvent<VolkssturmCarriageComponent, EntInsertedIntoContainerMessage>((u, c, _) => UpdateFaust((u, c)));
        SubscribeLocalEvent<VolkssturmCarriageComponent, EntRemovedFromContainerMessage>((u, c, _) => UpdateFaust((u, c)));
    }

    private void UpdateFaust(Entity<VolkssturmCarriageComponent> ent)
    {
        _appearance.SetData(ent, VolkssturmVisuals.Faust, _slots.GetItemOrNull(ent, ent.Comp.FaustSlot) != null);
    }

    private void OnFaust(Entity<VolkssturmCarriageComponent> ent, ref VolkssturmFaustActionEvent args)
    {
        if (args.Handled
            || !TryComp<VehicleComponent>(ent, out var vehicle)
            || vehicle.IsBroken
            || vehicle.Driver != args.Performer)
            return;

        var user = args.Performer;
        if (_slots.GetItemOrNull(ent, ent.Comp.FaustSlot) is not { } tube)
        {
            _popup.PopupEntity(Loc.GetString("volkssturm-faust-empty"), ent, user);
            return;
        }

        var origin = _transform.GetMapCoordinates(ent);
        var target = _transform.ToMapCoordinates(args.Target);
        var direction = target.Position - origin.Position;

        if (target.MapId != origin.MapId
            || direction.LengthSquared() < 0.25f
            || _volkssturm.BearingTo(ent, target.Position) > ent.Comp.FaustHalfAngle)
        {
            _popup.PopupEntity(Loc.GetString("volkssturm-out-of-arc"), ent, user);
            return;
        }

        args.Handled = true;
        Del(tube);

        var rocket = Spawn(ent.Comp.FaustProjectile, origin);
        _gun.ShootProjectile(rocket, direction, default, ent, user, ent.Comp.FaustSpeed);
        _audio.PlayPvs(ent.Comp.FaustSound, ent);
        Spawn(ent.Comp.SpentTube, Transform(ent).Coordinates);
        Backblast(ent, user, -direction.Normalized());
    }

    private void Backblast(Entity<VolkssturmCarriageComponent> ent, EntityUid user, System.Numerics.Vector2 back)
    {
        var origin = _transform.GetMapCoordinates(ent);

        for (var i = 1; i <= 3; i++)
            Spawn(ent.Comp.BackblastEffect, origin.Offset(back * (i * 0.7f)));

        foreach (var victim in _lookup.GetEntitiesInRange<DamageableComponent>(origin, ent.Comp.BackblastRange))
        {
            if (victim.Owner == ent.Owner || victim.Owner == user)
                continue;

            var delta = _transform.GetWorldPosition(victim) - origin.Position;
            if (delta.LengthSquared() < 0.01f
                || Math.Abs(Angle.ShortestDistance(back.ToWorldAngle(), delta.ToWorldAngle()).Degrees) > ent.Comp.BackblastHalfAngle)
                continue;

            _damageable.TryChangeDamage(victim.Owner, ent.Comp.BackblastDamage, origin: user);
        }
    }

    private void OnRefuel(Entity<VolkssturmCarriageComponent> ent, ref InteractUsingEvent args)
    {
        if (args.Handled || !TryComp<VolkssturmFuelCanComponent>(args.Used, out var can))
            return;

        args.Handled = true;
        var amount = Math.Min(can.Fuel, ent.Comp.MaxFuel - ent.Comp.Fuel);
        if (amount <= 0f)
        {
            _popup.PopupEntity(Loc.GetString(can.Fuel <= 0f ? "volkssturm-can-empty" : "volkssturm-tank-full"), ent, args.User);
            return;
        }

        can.Fuel -= amount;
        ent.Comp.Fuel += amount;
        Dirty(ent);
        _speed.RefreshMovementSpeedModifiers(ent);
        _audio.PlayPvs(ent.Comp.RefuelSound, ent);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<VolkssturmCarriageComponent, VehicleComponent, PhysicsComponent>();
        while (query.MoveNext(out var uid, out var comp, out var vehicle, out var physics))
        {
            if (comp.Braced && _timing.CurTime >= comp.BracedUntil)
            {
                comp.Braced = false;
                Dirty(uid, comp);
                _speed.RefreshMovementSpeedModifiers(uid);
            }

            _appearance.SetData(uid, VolkssturmVisuals.Hot, _volkssturm.CurrentHeat(comp) > comp.MaxHeat * 0.6f);

            if (!vehicle.EngineRunning || comp.Fuel <= 0f)
                continue;

            var moving = vehicle.Driver != null && physics.LinearVelocity.LengthSquared() > 0.25f;
            var before = comp.Fuel;
            comp.Fuel = Math.Max(0f, comp.Fuel - frameTime * (moving ? 1f : comp.IdleBurn));

            // Network once per whole unit rather than every tick.
            if ((int) before != (int) comp.Fuel)
                Dirty(uid, comp);

            if (comp.Fuel > 0f)
                continue;

            _speed.RefreshMovementSpeedModifiers(uid);
            _popup.PopupEntity(Loc.GetString("volkssturm-out-of-fuel"), uid);
        }
    }
}
