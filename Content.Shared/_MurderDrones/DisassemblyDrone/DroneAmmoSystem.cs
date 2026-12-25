// Сгенерировано Add-DisassemblyDrones.ps1
using Content.Shared._MurderDrones.DisassemblyDrone;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Robust.Shared.GameObjects;

namespace Content.Shared._MurderDrones.DisassemblyDrone;

/// <summary>
/// Выдача снарядов для рук-оружия. Система общая (Shared), поэтому её видит и клиент: предсказание
/// выстрела работает так же, как на сервере, и звук/анимация выстрела играют у стрелка.
/// </summary>
public sealed class DroneAmmoSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<DroneAmmoProviderComponent, TakeAmmoEvent>(OnTakeAmmo);
    }

    private void OnTakeAmmo(EntityUid uid, DroneAmmoProviderComponent comp, TakeAmmoEvent args)
    {
        if (comp.Proto == null)
            return;

        for (var i = 0; i < args.Shots; i++)
        {
            var ent = Spawn(comp.Proto, args.Coordinates);
            args.Ammo.Add((ent, EnsureComp<AmmoComponent>(ent)));
        }
    }
}