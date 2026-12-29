// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Goobstation.Maths.FixedPoint;
using Content.Shared._Rim.Medical;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Destructible;
using Content.Shared.Destructible.Thresholds.Triggers;
using Robust.Shared.Prototypes;

namespace Content.Server.Destructible.Thresholds.Triggers;

[DataDefinition]
public sealed partial class RimGibTrigger : IThresholdTrigger
{
    [DataField(required: true)]
    public ProtoId<DamageTypePrototype> DamageType = default!;

    [DataField(required: true)]
    public FixedPoint2 Damage = default!;

    public bool Reached(Entity<DamageableComponent> damageable, SharedDestructibleSystem system)
    {
        if (!damageable.Comp.Damage.DamageDict.TryGetValue(DamageType, out var amount) || amount < Damage)
            return false;

        // Тела без Rim-анатомии продолжают использовать штатный порог гиба.
        if (system is not DestructibleSystem destructible)
            return false;

        if (!destructible.EntityManager.TryGetComponent(damageable.Owner, out RimBodyComponent? rimBody))
            return true;

        if (rimBody.State is not { } state)
            return false;

        var hasChest = false;
        var hasGroin = false;

        for (var i = 0; i < state.Parts.Length; i++)
        {
            var part = state.Parts[i];
            var isCore = part.Region is "Chest" or "Groin";
            hasChest |= part.Region == "Chest";
            hasGroin |= part.Region == "Groin";

            // Для гиба каждая неосновная часть должна быть утрачена или полностью разрушена.
            // Все структуры груди и паха также должны быть разрушены до нулевого здоровья.
            if (!state.IsMissing(i) && state.Damage(i) < state.MaxHp(i))
                return false;

            if (isCore && state.Damage(i) < state.MaxHp(i))
                return false;
        }

        return hasChest && hasGroin;
    }
}
