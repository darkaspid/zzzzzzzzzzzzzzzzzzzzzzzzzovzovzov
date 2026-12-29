// SPDX-FileCopyrightText: 2026 SoftSim contributors
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Numerics;
using Content.Goobstation.Common.SoftSim;
using Content.Goobstation.Shared.SoftSim;
using Content.Shared.Construction.Components;
using Content.Shared.Item;
using Content.Shared.Mobs.Components;
using Content.Shared.Projectiles;
using Content.Shared.Throwing;
using Robust.Shared.Configuration;
using Robust.Shared.Containers;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Events;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Goobstation.Server.SoftSim;

/// <summary>Server-authoritative part: wall bounce with spin, and feet disturbing loose items.</summary>
public sealed partial class SoftSimPhysicsSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private const float KickInterval = 0.1f;
    private readonly HashSet<Entity<SoftSimBodyComponent>> _nearby = new();
    private float _kickTimer;
    private bool _kick;
    private bool _bounce;

    public override void Initialize()
    {
        base.Initialize();
        Subs.CVar(_cfg, SoftSimCVars.Kick, v => _kick = v, true);
        Subs.CVar(_cfg, SoftSimCVars.Bounce, v => _bounce = v, true);
        EntityManager.EntityInitialized += OnEntityInitialized;
        SubscribeLocalEvent<SoftSimBodyComponent, StartCollideEvent>(OnCollide);
    }

    public override void Shutdown()
    {
        base.Shutdown();
        EntityManager.EntityInitialized -= OnEntityInitialized;
    }

    private void OnEntityInitialized(Entity<MetaDataComponent> ent)
    {
        if (!HasComp<PhysicsComponent>(ent)
            || HasComp<MobStateComponent>(ent)
            || HasComp<ProjectileComponent>(ent)
            || !HasComp<ItemComponent>(ent) && !HasComp<AnchorableComponent>(ent))
            return;

        EnsureComp<SoftSimBodyComponent>(ent);
    }

    private void OnCollide(Entity<SoftSimBodyComponent> ent, ref StartCollideEvent args)
    {
        if (!_bounce
            || !args.OurFixture.Hard
            || !args.OtherFixture.Hard
            || args.OtherBody.BodyType != BodyType.Static
            || args.OurBody.BodyType == BodyType.Static)
            return;

        var velocity = args.OurBody.LinearVelocity;
        if (velocity.LengthSquared() < 6.25f) // under 2.5 m/s a bump is just a stop
            return;

        var normal = args.WorldNormal;
        var toOther = _transform.GetWorldPosition(args.OtherEntity) - _transform.GetWorldPosition(ent);
        if (Vector2.Dot(normal, toOther) < 0f)
            normal = -normal;

        var approach = Vector2.Dot(velocity, normal);
        if (approach <= 0f)
            return;

        // Heavier bodies bounce less.
        var restitution = Math.Clamp(0.55f - args.OurBody.Mass * 0.006f, 0.1f, 0.5f);
        _physics.SetLinearVelocity(ent, velocity - normal * ((1f + restitution) * approach), body: args.OurBody);

        if (args.OurBody.FixedRotation)
            return;

        // The tangential part of the hit turns into spin.
        var tangent = velocity.X * normal.Y - velocity.Y * normal.X;
        _physics.SetAngularVelocity(ent,
            args.OurBody.AngularVelocity + tangent * 1.5f + _random.NextFloat(-1f, 1f),
            body: args.OurBody);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (!_kick)
            return;

        _kickTimer += frameTime;
        if (_kickTimer < KickInterval)
            return;

        _kickTimer = 0f;

        var mobs = EntityQueryEnumerator<MobStateComponent, PhysicsComponent, TransformComponent>();
        while (mobs.MoveNext(out var uid, out _, out var body, out var xform))
        {
            var velocity = body.LinearVelocity;
            // Walking carefully (under 3 m/s) never disturbs anything.
            if (velocity.LengthSquared() < 9f || body.BodyStatus != BodyStatus.OnGround || _container.IsEntityInContainer(uid))
                continue;

            _nearby.Clear();
            _lookup.GetEntitiesInRange(xform.Coordinates, 0.3f, _nearby, LookupFlags.Dynamic | LookupFlags.Sundries);
            foreach (var item in _nearby)
                Kick(item, velocity);
        }
    }

    private void Kick(Entity<SoftSimBodyComponent> item, Vector2 moverVelocity)
    {
        if (_timing.CurTime < item.Comp.NextKick
            || !HasComp<ItemComponent>(item)
            || HasComp<ThrownItemComponent>(item)
            || !TryComp<PhysicsComponent>(item, out var body)
            || body.BodyType == BodyType.Static
            || body.BodyStatus != BodyStatus.OnGround
            || Transform(item).Anchored
            || _container.IsEntityInContainer(item))
            return;

        item.Comp.NextKick = _timing.CurTime + TimeSpan.FromSeconds(0.6);

        var strength = 0.25f * Math.Clamp(5f / MathF.Max(body.Mass, 0.1f), 0.15f, 1f);
        var direction = new Angle(_random.NextFloat(-0.6f, 0.6f)).RotateVec(moverVelocity);
        _physics.ApplyLinearImpulse(item, direction * strength * body.Mass, body: body);

        if (!body.FixedRotation)
            _physics.SetAngularVelocity(item, _random.NextFloat(-5f, 5f) * strength * 4f, body: body);
    }
}
