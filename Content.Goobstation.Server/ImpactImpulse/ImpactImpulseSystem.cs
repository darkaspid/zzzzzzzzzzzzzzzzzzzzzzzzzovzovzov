// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Melee.Events;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;

namespace Content.Goobstation.Server.ImpactImpulse;

/// <summary>
/// Gives a small physical impulse to any unanchored dynamic entity hit by a projectile or melee attack.
/// </summary>
public sealed partial class ImpactImpulseSystem : EntitySystem
{
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private SharedTransformSystem _xform = default!;

    private const float ProjectileImpulse = 6.5f;
    private const float MeleeImpulse = 8.0f;
    private const float MinMass = 0.5f;
    private const float MaxAddedSpeed = 3.0f;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ProjectileComponent, ProjectileHitEvent>(OnProjectileHit);
        SubscribeLocalEvent<PhysicsComponent, AttackedEvent>(OnAttacked);
    }

    private void OnProjectileHit(Entity<ProjectileComponent> ent, ref ProjectileHitEvent args)
    {
        if (!TryComp<PhysicsComponent>(ent, out var projBody))
            return;

        var vel = projBody.LinearVelocity;
        if (vel.LengthSquared() < 0.01f)
            return;

        var dir = Vector2.Normalize(vel);
        ApplySmallImpulse(args.Target, dir, ProjectileImpulse);
    }

    private void OnAttacked(Entity<PhysicsComponent> ent, ref AttackedEvent args)
    {
        var attackerPos = _xform.GetWorldPosition(args.User);
        var targetPos = _xform.GetWorldPosition(ent);
        var diff = targetPos - attackerPos;
        if (diff.LengthSquared() < 0.0001f)
            return;

        var dir = Vector2.Normalize(diff);
        ApplySmallImpulse(ent.Owner, dir, MeleeImpulse);
    }

    private void ApplySmallImpulse(EntityUid target, Vector2 dir, float impulse)
    {
        if (Deleted(target) || Terminating(target))
            return;

        if (!TryComp<TransformComponent>(target, out var xform) || xform.Anchored)
            return;

        if (!TryComp<PhysicsComponent>(target, out var body))
            return;

        if (body.BodyType != BodyType.Dynamic || !body.CanCollide)
            return;

        var mass = MathF.Max(body.Mass, MinMass);
        var clampedImpulse = MathF.Min(impulse, mass * MaxAddedSpeed);
        _physics.ApplyLinearImpulse(target, dir * clampedImpulse, body: body);
    }
}