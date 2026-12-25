// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Goobstation.Common.SpaceZone;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Damage.Components;
using Content.Shared.Doors;
using Content.Shared.Doors.Components;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Popups;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Random;

namespace Content.Goobstation.Server.SpaceZone;

/// <summary>
/// Холодная сварка вакуума: затвор без смазки приваривается к ствольной коробке,
/// повреждённый шлюз с содранным покрытием приваривается створками навечно.
/// </summary>
public sealed partial class ColdWeldSystem : EntitySystem
{
    [Dependency] private SpaceZoneSystem _zone = default!;
    [Dependency] private PressureDoorSystem _pressureDoor = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private IRobustRandom _random = default!;

    public const float GunWeldChance = 0.7f;
    public const float DoorDamageThreshold = 15f;

    public override void Initialize()
    {
        // оружие: передёргивание затвора / досыл патрона / смена магазина
        SubscribeLocalEvent<GunComponent, UseInHandEvent>(OnUseInHand);
        SubscribeLocalEvent<GunComponent, InteractUsingEvent>(OnInteractUsing);
        SubscribeLocalEvent<GunComponent, EntInsertedIntoContainerMessage>(OnInserted);
        SubscribeLocalEvent<GunColdWeldedComponent, AttemptShootEvent>(OnAttemptShoot);
        SubscribeLocalEvent<VacuumLubricantComponent, AfterInteractEvent>(OnLube);

        // шлюзы
        SubscribeLocalEvent<DoorComponent, DoorStateChangedEvent>(OnDoorState);
    }

    private void OnUseInHand(Entity<GunComponent> ent, ref UseInHandEvent args) => TryWeldGun(ent, args.User);
    private void OnInteractUsing(Entity<GunComponent> ent, ref InteractUsingEvent args) => TryWeldGun(ent, args.User);

    private void OnInserted(Entity<GunComponent> ent, ref EntInsertedIntoContainerMessage args)
    {
        if (args.Container.ID != "gun_magazine" && args.Container.ID != "gun_chamber")
            return;
        TryWeldGun(ent, Transform(ent).ParentUid);
    }

    private void TryWeldGun(EntityUid gun, EntityUid user)
    {
        if (HasComp<GunColdWeldedComponent>(gun) || HasComp<VacuumLubricatedComponent>(gun))
            return;
        if (!_zone.IsInVacuum(gun) || !_random.Prob(GunWeldChance))
            return;

        EnsureComp<GunColdWeldedComponent>(gun);
        _popup.PopupEntity("Без вакуумной смазки затвор схватился на молекулярном уровне — он приварился к ствольной коробке!", gun, user, PopupType.LargeCaution);
    }

    private void OnAttemptShoot(Entity<GunColdWeldedComponent> ent, ref AttemptShootEvent args)
    {
        args.Cancelled = true;
        args.Message = "Затвор приварен к ствольной коробке. Остаётся только бить прикладом.";
    }

    private void OnLube(Entity<VacuumLubricantComponent> ent, ref AfterInteractEvent args)
    {
        if (args.Handled || !args.CanReach || args.Target is not { } target || !HasComp<GunComponent>(target))
            return;
        args.Handled = true;

        if (HasComp<GunColdWeldedComponent>(target))
        {
            if (_zone.IsInVacuum(target))
            {
                _popup.PopupEntity("В вакууме металл уже схватился. Смазка не поможет — нужна атмосфера.", target, args.User);
                return;
            }
            RemComp<GunColdWeldedComponent>(target);
            _popup.PopupEntity("Вы с трудом отдираете затвор и смазываете механизм.", target, args.User);
        }
        else
        {
            _popup.PopupEntity("Вы наносите вакуумную смазку на механизм.", target, args.User);
        }

        EnsureComp<VacuumLubricatedComponent>(target);
        if (--ent.Comp.Uses <= 0)
            QueueDel(ent);
    }

    private void OnDoorState(Entity<DoorComponent> ent, ref DoorStateChangedEvent args)
    {
        if (args.State != DoorState.Closed || HasComp<ColdWeldedDoorComponent>(ent))
            return;
        if (!TryComp<DamageableComponent>(ent, out var dmg) || dmg.TotalDamage < DoorDamageThreshold)
            return;
        if (!_pressureDoor.IsVacuumNearby(ent))
            return;

        EnsureComp<ColdWeldedDoorComponent>(ent);
        _popup.PopupEntity("Створки со сорванным покрытием схватились в вакууме — шлюз сварился намертво!", ent, PopupType.LargeCaution);
    }
}
