// SPDX-FileCopyrightText: 2026 SoftSim contributors
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Numerics;
using Content.Goobstation.Common.SoftSim;
using Content.Goobstation.Common.SoftSim.Core;
using Content.Goobstation.Shared.SoftSim;
using Content.Shared.Inventory;
using Content.Shared.Item;
using Content.Shared.Mobs.Components;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Configuration;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;

namespace Content.Goobstation.Client.SoftSim;

/// <summary>Items, furniture, body bags, flags, curtains and banners.</summary>
public sealed partial class SoftSimVisualSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IEyeManager _eye = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SpriteSystem _sprite = default!;
    [Dependency] private SoftSimWindClientSystem _wind = default!;

    private const string ShaderId = "softsim-lattice";
    private static readonly ProtoId<ShaderPrototype> Prototype = "SoftSimLattice";
    private static readonly string[] Uniforms = { "n0", "n1", "n2", "n3", "n4", "n5", "n6", "n7", "n8" };

    private readonly Dictionary<string, SoftSimKind?> _kinds = new();
    private readonly HashSet<EntityUid> _visible = new();
    private readonly List<(Vector2 Pos, Vector2 Velocity, EntityUid Grid)> _movers = new();
    private float _scanTimer;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<SoftSimVisualComponent, BeforePostShaderRenderEvent>(OnBeforeRender);
        SubscribeLocalEvent<SoftSimVisualComponent, ComponentShutdown>(OnShutdownVisual);
        SubscribeLocalEvent<PrototypesReloadedEventArgs>(_ => _kinds.Clear());
    }

    /// <summary>Cached prototype rule lookup, shared with the clothing system.</summary>
    public SoftSimKind? RuleFor(EntityUid uid)
    {
        if (MetaData(uid).EntityPrototype?.ID is not { } id)
            return null;

        if (!_kinds.TryGetValue(id, out var kind))
            _kinds[id] = kind = SoftSimRulePrototype.Find(_prototypes, id);

        return kind;
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        _scanTimer -= frameTime;
        if (_scanTimer <= 0f)
        {
            _scanTimer = 0.25f;
            Scan();
        }

        CollectMovers();
        var eyeRotation = _eye.CurrentEye.Rotation;

        var query = EntityQueryEnumerator<SoftSimVisualComponent, SpriteComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var comp, out var sprite, out var xform))
        {
            var profile = LatticeProfile.For(comp.Kind);
            comp.Motion.Update(xform, frameTime);

            var gridRotation = xform.GridUid is { } grid ? _transform.GetWorldRotation(grid) : Angle.Zero;
            var toScreen = gridRotation + eyeRotation;

            // Anchored furniture and items are bolted down.
            var rigid = xform.Anchored && comp.Kind is SoftSimKind.Item or SoftSimKind.Furniture;
            var acceleration = rigid ? Vector2.Zero : toScreen.RotateVec(comp.Motion.Acceleration);
            var wind = toScreen.RotateVec(_wind.GetWind(xform));

            var inAir = TryComp<PhysicsComponent>(uid, out var body) && body.BodyStatus == BodyStatus.InAir;
            if (comp.WasInAir && !inAir)
                comp.Lattice.Impulse(profile, new Vector2(0f, -35f)); // landing squash
            comp.WasInAir = inAir;
            var liftTarget = inAir && comp.Kind == SoftSimKind.Item ? 2.5f : 0f;
            comp.Lift = float.Lerp(comp.Lift, liftTarget, SoftMath.Smoothing(14f, frameTime));

            // Feet dent a body bag; the air someone drags along sets hanging fabric swaying.
            if (comp.Kind is SoftSimKind.SoftBag or SoftSimKind.Flag or SoftSimKind.Curtain or SoftSimKind.Banner)
                PokeFromMovers(comp, profile, xform, toScreen, frameTime);

            comp.Lattice.Update(profile, frameTime, acceleration, wind);

            var active = comp.Lift > 0.1f || !comp.Lattice.IsAtRest();
            if (active == comp.Applied)
                continue;

            // The post-shader costs a render target, so only moving things get one.
            comp.Applied = active;
            if (!active)
            {
                _sprite.RemovePostShader((uid, sprite), ShaderId);
                continue;
            }

            comp.Shader ??= _prototypes.Index(Prototype).InstanceUnique();
            _sprite.SetPostShader((uid, sprite), new SpriteComponent.PostShaderArgs(ShaderId, comp.Shader)
            {
                RaiseShaderEvent = true,
            });
        }
    }

    private void Scan()
    {
        _visible.Clear();

        if (_cfg.GetCVar(SoftSimCVars.Visuals))
        {
            var bounds = _eye.GetWorldViewport().Enlarged(1f);
            foreach (var uid in _lookup.GetEntitiesIntersecting(_eye.CurrentEye.Position.MapId, bounds,
                         LookupFlags.Dynamic | LookupFlags.Static | LookupFlags.Sundries))
            {
                if (!HasComp<SpriteComponent>(uid) || HasComp<MobStateComponent>(uid) || HasComp<InventoryComponent>(uid))
                    continue;

                var kind = RuleFor(uid);
                if (kind is null or SoftSimKind.Cloth)
                {
                    if (!HasComp<SoftSimBodyComponent>(uid))
                        continue;

                    var item = HasComp<ItemComponent>(uid);
                    // Don't add state to things that are bolted down and have never moved.
                    if (!item && Transform(uid).Anchored && !HasComp<SoftSimVisualComponent>(uid))
                        continue;

                    kind = item ? SoftSimKind.Item : SoftSimKind.Furniture;
                }

                _visible.Add(uid);
                EnsureComp<SoftSimVisualComponent>(uid).Kind = kind.Value;
            }
        }

        var query = EntityQueryEnumerator<SoftSimVisualComponent>();
        while (query.MoveNext(out var uid, out _))
        {
            if (!_visible.Contains(uid))
                RemCompDeferred<SoftSimVisualComponent>(uid);
        }
    }

    private void CollectMovers()
    {
        _movers.Clear();
        var query = EntityQueryEnumerator<MobStateComponent, PhysicsComponent, TransformComponent>();
        while (query.MoveNext(out _, out _, out var body, out var xform))
        {
            if (xform.GridUid is { } grid && xform.ParentUid == grid && body.LinearVelocity.LengthSquared() > 0.25f)
                _movers.Add((xform.LocalPosition, body.LinearVelocity, grid));
        }
    }

    private void PokeFromMovers(SoftSimVisualComponent comp, in LatticeProfile profile, TransformComponent xform,
        Angle toScreen, float frameTime)
    {
        foreach (var (position, velocity, grid) in _movers)
        {
            if (xform.GridUid != grid)
                continue;

            var delta = position - xform.LocalPosition;
            var reach = comp.Kind == SoftSimKind.SoftBag ? 0.6f : 1.1f;
            if (delta.LengthSquared() > reach * reach)
                continue;

            var point = Vector2.Clamp(toScreen.RotateVec(delta) + new Vector2(0.5f, 0.5f), Vector2.Zero, Vector2.One);
            var push = toScreen.RotateVec(velocity) * 6f;
            if (comp.Kind == SoftSimKind.SoftBag)
                push += new Vector2(0f, -25f); // weight pressing down
            comp.Lattice.Poke(profile, point, push * frameTime * 14f);
        }
    }

    private void OnBeforeRender(Entity<SoftSimVisualComponent> ent, ref BeforePostShaderRenderEvent args)
    {
        if (args.Id != ShaderId || args.Viewport.Eye is not { } eye)
            return;

        var comp = ent.Comp;
        var profile = LatticeProfile.For(comp.Kind);
        comp.Lattice.Resolve(profile, comp.Resolved);

        for (var i = 0; i < SoftLattice.Count; i++)
            args.Shader.SetParameter(Uniforms[i], comp.Resolved[i] + new Vector2(0f, comp.Lift));

        var size = _sprite.GetLocalBounds((ent.Owner, args.Sprite)).Size * EyeManager.PixelsPerMeter;
        args.Shader.SetParameter("spriteSize", Vector2.Max(size, Vector2.One));
        args.Shader.SetParameter("pxScale", args.Viewport.RenderScale.X / eye.Zoom.X);
    }

    private void OnShutdownVisual(Entity<SoftSimVisualComponent> ent, ref ComponentShutdown args)
    {
        if (ent.Comp.Applied && TryComp<SpriteComponent>(ent, out var sprite))
            _sprite.RemovePostShader((ent.Owner, sprite), ShaderId);

        ent.Comp.Applied = false;
        ent.Comp.Shader?.Dispose();
        ent.Comp.Shader = null;
    }
}
