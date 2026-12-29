// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Damage;
using Content.Shared.Emp;
using Content.Shared.Examine;
using Content.Shared.Popups;
using Content.Shared.PowerCell;
using Content.Shared.Projectiles;
using Content.Shared.Standing;
using Content.Shared.Verbs;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Network;

namespace Content.Shared._ArmoryV;

public sealed class ArmoryWeaponSystem : EntitySystem
{
    [Dependency] private readonly INetManager _net = default!;
    [Dependency] private readonly PowerCellSystem _cell = default!;
    [Dependency] private readonly SharedEmpSystem _emp = default!;
    [Dependency] private readonly SharedGunSystem _gun = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly StandingStateSystem _standing = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ArmoryBallisticsComponent, AmmoShotEvent>(OnBallisticsShot);
        SubscribeLocalEvent<ArmoryCapacitorComponent, AttemptShootEvent>(OnCapacitorAttempt);
        SubscribeLocalEvent<ArmoryCapacitorComponent, GunShotEvent>(OnCapacitorShot);
        SubscribeLocalEvent<ArmoryModesComponent, AmmoShotEvent>(OnModeShot);
        SubscribeLocalEvent<ArmoryModesComponent, GunRefreshModifiersEvent>(OnModeRefresh);
        SubscribeLocalEvent<ArmoryModesComponent, GetVerbsEvent<Verb>>(OnModeVerbs);
        SubscribeLocalEvent<ArmoryModesComponent, ExaminedEvent>(OnModeExamined);
        SubscribeLocalEvent<ArmoryBipodComponent, AttemptShootEvent>(OnBipodAttempt);
        SubscribeLocalEvent<ArmoryBipodComponent, GunRefreshModifiersEvent>(OnBipodRefresh);
        SubscribeLocalEvent<ArmoryEmpOnHitComponent, ProjectileHitEvent>(OnEmpHit);
    }

    private void Apply(List<EntityUid> projectiles, DamageSpecifier damage)
    {
        foreach (var uid in projectiles)
        {
            if (TryComp<ProjectileComponent>(uid, out var projectile))
                projectile.Damage = new DamageSpecifier(damage);
        }
    }

    private void OnBallisticsShot(EntityUid uid, ArmoryBallisticsComponent comp, AmmoShotEvent args)
    {
        Entity<ArmoryBallisticsComponent> ent = (uid, comp);
        Apply(args.FiredProjectiles, ent.Comp.Damage);
    }

    private void OnCapacitorAttempt(Entity<ArmoryCapacitorComponent> ent, ref AttemptShootEvent args)
    {
        if (!args.Cancelled && !_cell.HasCharge(ent.Owner, ent.Comp.Cost, args.User, predicted: true))
            args.Cancelled = true;
    }

    private void OnCapacitorShot(Entity<ArmoryCapacitorComponent> ent, ref GunShotEvent args)
    {
        _cell.TryUseCharge(ent.Owner, ent.Comp.Cost * args.Ammo.Count);
    }

    private void OnModeShot(EntityUid uid, ArmoryModesComponent comp, AmmoShotEvent args)
    {
        Entity<ArmoryModesComponent> ent = (uid, comp);
        Apply(args.FiredProjectiles, ent.Comp.Modes[ent.Comp.Current].Damage);
    }

    private void OnModeRefresh(Entity<ArmoryModesComponent> ent, ref GunRefreshModifiersEvent args)
    {
        var mode = ent.Comp.Modes[ent.Comp.Current];
        args.FireRate = mode.FireRate;
        if (mode.Sound != null)
            args.SoundGunshot = mode.Sound;
    }

    private void OnModeVerbs(EntityUid uid, ArmoryModesComponent comp, GetVerbsEvent<Verb> args)
    {
        Entity<ArmoryModesComponent> ent = (uid, comp);
        if (!args.CanAccess || !args.CanInteract || !args.CanComplexInteract)
            return;

        var user = args.User;
        for (var i = 0; i < ent.Comp.Modes.Count; i++)
        {
            var index = i;
            args.Verbs.Add(new Verb
            {
                Category = VerbCategory.SelectType,
                Text = Loc.GetString(ent.Comp.Modes[i].Name),
                Disabled = i == ent.Comp.Current,
                Act = () => SetMode(ent, index, user),
            });
        }
    }

    private void SetMode(Entity<ArmoryModesComponent> ent, int index, EntityUid user)
    {
        ent.Comp.Current = index;
        Dirty(ent);

        var mode = ent.Comp.Modes[index];
        if (TryComp<ArmoryCapacitorComponent>(ent, out var capacitor))
        {
            capacitor.Cost = mode.Cost;
            Dirty(ent, capacitor);
        }

        _gun.RefreshModifiers(ent.Owner);
        _popup.PopupClient(Loc.GetString("armory-mode-set", ("mode", Loc.GetString(mode.Name))), ent, user);
    }

    private void OnModeExamined(EntityUid uid, ArmoryModesComponent comp, ExaminedEvent args)
    {
        Entity<ArmoryModesComponent> ent = (uid, comp);
        args.PushMarkup(Loc.GetString("armory-mode-set", ("mode", Loc.GetString(ent.Comp.Modes[ent.Comp.Current].Name))));
    }

    private void OnBipodAttempt(Entity<ArmoryBipodComponent> ent, ref AttemptShootEvent args)
    {
        var down = _standing.IsDown(args.User);
        if (down == ent.Comp.Deployed)
            return;

        ent.Comp.Deployed = down;
        Dirty(ent);
        _gun.RefreshModifiers(ent.Owner);
    }

    private void OnBipodRefresh(Entity<ArmoryBipodComponent> ent, ref GunRefreshModifiersEvent args)
    {
        if (!ent.Comp.Deployed)
            return;

        args.MinAngle = new Angle(args.MinAngle.Theta * ent.Comp.SpreadMultiplier);
        args.MaxAngle = new Angle(args.MaxAngle.Theta * ent.Comp.SpreadMultiplier);
        args.AngleIncrease = new Angle(args.AngleIncrease.Theta * ent.Comp.SpreadMultiplier);
        args.CameraRecoilScalar *= ent.Comp.RecoilMultiplier;
    }

    private void OnEmpHit(Entity<ArmoryEmpOnHitComponent> ent, ref ProjectileHitEvent args)
    {
        if (_net.IsServer)
            _emp.EmpPulse(Transform(args.Target).Coordinates, ent.Comp.Range, ent.Comp.Energy, ent.Comp.Duration, args.Shooter);
    }
}
