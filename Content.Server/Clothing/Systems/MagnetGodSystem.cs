// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Shared.Clothing;
using Content.Shared.Clothing.Components;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Item.ItemToggle;
using Content.Shared.Popups;
using Content.Shared.Stunnable;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Timing;

namespace Content.Server.Clothing.Systems;

/// <summary>
/// Server side of <see cref="MagnetGodComponent"/>. While the boots are toggled
/// on and worn (tracked by <see cref="SharedMagnetGodSystem"/> via
/// <see cref="MagnetGodWornComponent"/>), applies:
/// partial damage resistance with shock retaliation, a constant magnetic pull
/// field that also zaps what it drags in, and a shockwave nova on activation.
/// </summary>
public sealed partial class MagnetGodSystem : EntitySystem
{
    [Dependency] IGameTiming _timing = default!;
    [Dependency] DamageableSystem _damageable = default!;
    [Dependency] EntityLookupSystem _lookup = default!;
    [Dependency] ItemToggleSystem _toggle = default!;
    [Dependency] SharedContainerSystem _containers = default!;
    [Dependency] SharedPhysicsSystem _physics = default!;
    [Dependency] SharedPopupSystem _popup = default!;
    [Dependency] SharedStunSystem _stun = default!;
    [Dependency] SharedTransformSystem _transform = default!;

    private const LookupFlags EffectFlags = LookupFlags.Dynamic | LookupFlags.Sensors | LookupFlags.Sundries;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<MagnetGodWornComponent, MagnetGodActivatedEvent>(OnActivated);
        SubscribeLocalEvent<MagnetGodWornComponent, BeforeDamageChangedEvent>(OnBeforeDamage);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<MagnetGodWornComponent>();
        while (query.MoveNext(out var uid, out var worn))
        {
            if (!ValidateWearer(uid, worn))
            {
                RemCompDeferred<MagnetGodWornComponent>(uid);
                continue;
            }

            var god = Comp<MagnetGodComponent>(worn.Boots);

            if (now >= worn.NextPull)
            {
                worn.NextPull = now + TimeSpan.FromSeconds(god.PullInterval);
                PullPulse(uid, god);
            }

            if (god.HealFraction > 0f && now >= worn.NextHeal)
            {
                worn.NextHeal = now + TimeSpan.FromSeconds(god.HealInterval);
                HealPulse(uid, god);
            }
        }
    }

    private void OnActivated(Entity<MagnetGodWornComponent> ent, ref MagnetGodActivatedEvent args)
    {
        if (TryComp<MagnetGodComponent>(ent.Comp.Boots, out var god))
            Nova(ent.Owner, god);
    }

    private void OnBeforeDamage(Entity<MagnetGodWornComponent> ent, ref BeforeDamageChangedEvent args)
    {
        // Never interfere with healing.
        if (args.Damage.Empty || !args.Damage.AnyPositive())
            return;

        if (!TryComp<MagnetGodComponent>(ent.Comp.Boots, out var god))
            return;

        if (god.DamageMultiplier > 0f)
            args.Damage = args.Damage * god.DamageMultiplier;

        // Magnetic retaliation: shock whoever hurt us, unless they're a fellow god.
        if (god.ReflectDamage > 0f
            && args.Origin is { } origin
            && origin != ent.Owner
            && !HasComp<MagnetGodWornComponent>(origin)
            && TryComp<DamageableComponent>(origin, out _))
        {
            var spec = new DamageSpecifier();
            spec.DamageDict["Shock"] = god.ReflectDamage;
            _damageable.TryChangeDamage(origin, spec, origin: ent.Owner);
        }
    }

    /// <summary>
    /// Drags every loose dynamic entity in range toward the wearer and zaps
    /// anything damageable it touches.
    /// </summary>
    private void PullPulse(EntityUid wearer, MagnetGodComponent god)
    {
        var center = _transform.GetWorldPosition(wearer);

        foreach (var target in GetTargets(wearer, god.PullRadius))
        {
            var direction = center - _transform.GetWorldPosition(target);
            var distance = direction.Length();
            if (distance < 0.05f)
                continue;

            direction /= distance;
            var falloff = 1f - (distance / god.PullRadius);

            if (TryComp<PhysicsComponent>(target, out var physics))
                _physics.ApplyLinearImpulse(target, direction * (god.PullStrength * physics.Mass * falloff), body: physics);

            if (TryComp<DamageableComponent>(target, out _))
            {
                if (god.PullDamage > 0f)
                {
                    var spec = new DamageSpecifier();
                    spec.DamageDict["Shock"] = god.PullDamage * falloff;
                    _damageable.TryChangeDamage(target, spec, origin: wearer);
                }

                if (god.PullStun > 0f)
                    _stun.KnockdownOrStun(target, TimeSpan.FromSeconds(god.PullStun));
            }
        }
    }

    /// <summary>
    /// Shoves everything around the wearer away and zaps it with a shock nova.
    /// </summary>
    private void Nova(EntityUid wearer, MagnetGodComponent god)
    {
        var center = _transform.GetWorldPosition(wearer);

        foreach (var target in GetTargets(wearer, god.NovaRadius))
        {
            if (!TryComp<PhysicsComponent>(target, out var physics))
                continue;

            var direction = _transform.GetWorldPosition(target) - center;
            var distance = direction.Length();
            if (distance < 0.05f)
                continue;

            direction /= distance;
            var falloff = 1f - (distance / god.NovaRadius);
            _physics.ApplyLinearImpulse(target, direction * (god.NovaStrength * physics.Mass * falloff), body: physics);

            if (god.NovaDamage > 0f && falloff > 0.2f)
            {
                var spec = new DamageSpecifier();
                spec.DamageDict["Shock"] = god.NovaDamage * falloff;
                _damageable.TryChangeDamage(target, spec, origin: wearer);
            }
        }

        _popup.PopupEntity(Loc.GetString("magnet-god-nova-popup"), wearer, wearer);
    }

    /// <summary>
    /// Regenerates a fraction of the wearer's current damage pool.
    /// </summary>
    private void HealPulse(EntityUid wearer, MagnetGodComponent god)
    {
        if (god.HealFraction <= 0f)
            return;

        if (!TryComp<DamageableComponent>(wearer, out var damageable) || !damageable.Damage.AnyPositive())
            return;

        _damageable.TryChangeDamage(wearer, damageable.Damage * -god.HealFraction);
    }

    private bool ValidateWearer(EntityUid wearer, MagnetGodWornComponent worn)
    {
        return TryComp<MagnetGodComponent>(worn.Boots, out _)
               && _toggle.IsActivated(worn.Boots)
               && _containers.TryGetContainingContainer((worn.Boots, null, null), out var container)
               && container.Owner == wearer;
    }

    /// <summary>
    /// Returns all unanchored, non-contained dynamic entities in range, excluding grids.
    /// </summary>
    private HashSet<EntityUid> GetTargets(EntityUid wearer, float radius)
    {
        var targets = _lookup.GetEntitiesInRange(wearer, radius, EffectFlags);
        targets.Remove(wearer);

        foreach (var target in targets)
        {
            if (HasComp<MapGridComponent>(target) || Transform(target).Anchored)
                targets.Remove(target);
        }

        return targets;
    }
}
