// Перехват урона для тел с RimBody. Вызывается из ChangeDamage (вставляет install.py).
using System.Diagnostics.CodeAnalysis;
using Content.Shared._Rim.Medical;
using Content.Shared._Shitmed.Targeting;
using Content.Shared.Damage.Components;

namespace Content.Shared.Damage.Systems;

/// <summary>Урон после брони и сопротивлений, который надо превратить в ранения.</summary>
[ByRefEvent]
public record struct RimDamageEvent(DamageSpecifier Damage, EntityUid? Origin, TargetBodyPart? Target, bool Interrupts);

public sealed partial class DamageableSystem
{
    private bool TryRimDamage(
        EntityUid uid,
        DamageSpecifier damage,
        bool ignoreResistances,
        bool ignoreGlobalModifiers,
        bool interrupts,
        EntityUid? origin,
        float partMultiplier,
        TargetBodyPart? targetPart,
        [NotNullWhen(true)] out DamageSpecifier? done)
    {
        done = null;

        // урон по самой конечности переадресуется телу
        if (_bodyPartQuery.TryComp(uid, out var part) && part.Body is { } body)
        {
            targetPart ??= _body.GetTargetBodyPart(part);
            uid = body;
        }

        if (!HasComp<RimBodyComponent>(uid) || !_damageableQuery.TryComp(uid, out var damageable))
            return false;

        if (targetPart == null && origin is { } attacker && attacker != uid
            && TryComp<TargetingComponent>(attacker, out var targeting))
            targetPart = targeting.Target;

        damage = new DamageSpecifier(damage);

        if (!ignoreResistances)
        {
            if (damageable.DamageModifierSetId != null
                && _prototypeManager.Resolve(damageable.DamageModifierSetId, out var set))
                damage = DamageSpecifier.ApplyModifierSet(damage,
                    DamageSpecifier.PenetrateArmor(set, damage.ArmorPenetration));

            var modify = new DamageModifyEvent(uid, damage, origin, targetPart); // броня
            RaiseLocalEvent(uid, modify);
            damage = modify.Damage;
        }

        if (!ignoreGlobalModifiers)
            damage = ApplyUniversalAllModifiers(damage);

        if (partMultiplier != 1f)
            damage *= partMultiplier;

        done = damage;

        // клиент только предсказывает вспышку удара, ранения создаёт сервер
        if (_netMan.IsServer && !damage.Empty)
        {
            var ev = new RimDamageEvent(damage, origin, targetPart, interrupts);
            RaiseLocalEvent(uid, ref ev);
        }

        return true;
    }

    /// <summary>
    /// Зеркалит сумму ранений в DamageableComponent: на этом держатся спрайты, цели и крио.
    /// Дельта пустая - чтобы кровоток не начислил кровотечение второй раз.
    /// </summary>
    public void RimMirror(Entity<DamageableComponent> ent, Dictionary<string, float> totals, EntityUid? origin, bool interrupts)
    {
        var changed = false;
        foreach (var type in new List<string>(ent.Comp.Damage.DamageDict.Keys))
        {
            totals.TryGetValue(type, out var value);
            var rounded = Content.Goobstation.Maths.FixedPoint.FixedPoint2.New(value);
            if (ent.Comp.Damage.DamageDict[type] == rounded)
                continue;
            ent.Comp.Damage.DamageDict[type] = rounded;
            changed = true;
        }

        if (changed)
            OnEntityDamageChanged(ent, new DamageSpecifier(), interrupts, origin);
    }
}
