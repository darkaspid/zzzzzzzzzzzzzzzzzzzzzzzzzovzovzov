// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections.Generic;
using System.Numerics;
using Content.Goobstation.Common.CCVar;
using Content.Shared.Buckle.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Gravity;
using Content.Shared.Humanoid;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Standing;
using Content.Shared.Stealth.Components;
using Content.Shared.Stunnable;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Configuration;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Goobstation.Client.Ragdoll;

/// <summary>
/// Turns stunned, critical and dead humanoids into ragdolls. Purely visual and client-side:
/// hitboxes, movement and networking are untouched.
/// </summary>
public sealed partial class RagdollSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _config = default!;
    [Dependency] private IOverlayManager _overlays = default!;
    [Dependency] private IEyeManager _eye = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private IClyde _clyde = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SpriteSystem _sprite = default!;
    [Dependency] private SharedGravitySystem _gravity = default!;

    private const float RecoveryTime = 0.3f;

    private static readonly ProtoId<ShaderPrototype> HideShader = "GoobRagdollHide";

    public readonly List<Puff> Puffs = new();
    public bool Effects { get; private set; }

    private bool _enabled;
    private int _limit;
    private ShaderInstance _hide = default!;
    private readonly List<EntityUid> _finished = new();

    public struct Puff
    {
        public EntityUid Parent;
        public Vector2 Position;
        public Vector2 Velocity;
        public float Age;
        public float Size;
    }

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ActiveRagdollComponent, DamageChangedEvent>(OnDamage);
        SubscribeLocalEvent<ActiveRagdollComponent, ComponentShutdown>(OnShutdown);

        Subs.CVar(_config, GoobCVars.RagdollEnabled, v => _enabled = v, true);
        Subs.CVar(_config, GoobCVars.RagdollEffects, v => Effects = v, true);
        Subs.CVar(_config, GoobCVars.RagdollLimit, v => _limit = v, true);

        _hide = _prototypes.Index(HideShader).Instance();
        _overlays.AddOverlay(new RagdollCaptureOverlay(EntityManager, this));
        _overlays.AddOverlay(new RagdollDrawOverlay(EntityManager, this));
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _overlays.RemoveOverlay<RagdollCaptureOverlay>();
        _overlays.RemoveOverlay<RagdollDrawOverlay>();

        var query = AllEntityQuery<ActiveRagdollComponent>();
        while (query.MoveNext(out var uid, out _))
        {
            RemCompDeferred<ActiveRagdollComponent>(uid);
        }
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);
        frameTime = MathF.Min(frameTime, 0.1f);
        UpdatePuffs(frameTime);

        var active = Count<ActiveRagdollComponent>();
        var query = AllEntityQuery<HumanoidAppearanceComponent, MobStateComponent, SpriteComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out var mob, out var sprite, out var xform))
        {
            var condition = _enabled ? GetCondition(uid, mob, sprite, xform) : null;

            if (!TryComp<ActiveRagdollComponent>(uid, out var ragdoll))
            {
                if (condition == null || (_limit > 0 && active >= _limit))
                    continue;

                Activate(uid, sprite, xform, condition.Value);
                active++;
                continue;
            }

            if (condition == null)
            {
                // Off-screen, hidden or disabled: drop instantly. Standing up: blend back.
                if (!_enabled || !CanShow(uid, sprite, xform) || !Recover(uid, ragdoll, frameTime))
                    _finished.Add(uid);
                continue;
            }

            ragdoll.Body.Weightless = _gravity.IsWeightless(uid);
            Simulate(ragdoll, condition.Value, xform, frameTime);
        }

        foreach (var uid in _finished)
        {
            RemComp<ActiveRagdollComponent>(uid);
        }

        _finished.Clear();
    }

    private bool CanShow(EntityUid uid, SpriteComponent sprite, TransformComponent xform)
    {
        // The capture ignores post-shaders, so stealthed mobs must never be ragdolled or they would show up.
        return xform.MapID != Robust.Shared.Map.MapId.Nullspace
               && sprite.Visible
               && !sprite.ContainerOccluded
               && !(TryComp<StealthComponent>(uid, out var stealth) && stealth.Enabled)
               && !(TryComp<BuckleComponent>(uid, out var buckle) && buckle.Buckled);
    }

    private RagdollCondition? GetCondition(EntityUid uid,
        MobStateComponent mob,
        SpriteComponent sprite,
        TransformComponent xform)
    {
        if (!CanShow(uid, sprite, xform))
            return null;

        if (mob.CurrentState == MobState.Dead)
            return RagdollCondition.Dead;

        if (mob.CurrentState == MobState.Critical)
            return RagdollCondition.Critical;

        // AutoStand is false for voluntary crawling, which should not go limp.
        if (HasComp<StunnedComponent>(uid)
            || TryComp<KnockedDownComponent>(uid, out var knocked) && knocked.AutoStand)
            return RagdollCondition.Stunned;

        return null;
    }

    private void Activate(EntityUid uid, SpriteComponent sprite, TransformComponent xform, RagdollCondition condition)
    {
        var eyeRotation = _eye.CurrentEye.Rotation;
        var facing = (_transform.GetWorldRotation(xform) + eyeRotation).Reduced().FlipPositive().GetCardinalDir();
        var side = facing is Direction.East or Direction.West;
        var alreadyDown = TryComp<StandingStateComponent>(uid, out var standing) && !standing.Standing
                          && MathF.Abs((float) sprite.Rotation.Theta) > 0.8f;

        var seed = GetNetEntity(uid).Id * 7919;
        var fallSign = facing switch
        {
            // Side views fall on their back.
            Direction.East => 1f,
            Direction.West => -1f,
            _ => new System.Random(seed).Next(2) == 0 ? 1f : -1f,
        };

        var ragdoll = EnsureComp<ActiveRagdollComponent>(uid);
        ragdoll.Facing = facing;
        ragdoll.Parent = xform.ParentUid;
        ragdoll.LastLocalPosition = xform.LocalPosition;
        ragdoll.Body = new RagdollBody(side, fallSign, sprite.Scale, seed, alreadyDown)
        {
            Condition = condition,
            Weightless = _gravity.IsWeightless(uid),
        };
        ragdoll.Mesh = new RagdollMesh(ragdoll.Body.Rest, RagdollMesh.Humanoid, RagdollCaptureOverlay.Size, 2);

        // Running mobs fall forwards and skid; thrown ones keep flying that way.
        if (!alreadyDown && TryComp<PhysicsComponent>(uid, out var physics) && physics.LinearVelocity.Length() > 1.5f)
        {
            var world = _transform.GetWorldRotation(xform.ParentUid).RotateVec(physics.LinearVelocity);
            var velocity = eyeRotation.RotateVec(world) * EyeManager.PixelsPerMeter;
            ragdoll.Body.FallTowards(velocity);
            ragdoll.Body.Slide(velocity * 0.5f);
        }

        if (!alreadyDown && !ragdoll.Body.Weightless)
            ragdoll.Body.Topple(condition == RagdollCondition.Stunned ? 1.25f : 1f);

        ragdoll.Mesh.Deform(ragdoll.Body.Rest, ragdoll.Body.Pos);
    }

    private void Simulate(ActiveRagdollComponent ragdoll,
        RagdollCondition condition,
        TransformComponent xform,
        float frameTime)
    {
        var body = ragdoll.Body;
        ragdoll.Recovery = 0;

        if (body.Condition != condition)
        {
            body.Condition = condition;
            // Death spasm, or the jolt of a fresh stun.
            if (condition != RagdollCondition.Critical)
                body.Hit(condition == RagdollCondition.Dead ? 14f : 8f);
        }

        // Movement in parent space, so a flying shuttle does not fling the corpses around.
        if (ragdoll.Parent == xform.ParentUid)
        {
            var moved = _transform.GetWorldRotation(xform.ParentUid).RotateVec(xform.LocalPosition - ragdoll.LastLocalPosition);
            var delta = _eye.CurrentEye.Rotation.RotateVec(moved) * EyeManager.PixelsPerMeter;
            if (delta.LengthSquared() < 48f * 48f)
            {
                delta = Vector2.Clamp(delta, new Vector2(-6), new Vector2(6));
                body.Drag(delta);
                ragdoll.Tail?.Drag(delta);
            }
        }

        ragdoll.Parent = xform.ParentUid;
        ragdoll.LastLocalPosition = xform.LocalPosition;

        body.Update(frameTime);
        ragdoll.Mesh.Deform(body.Rest, body.Pos);

        if (ragdoll.Tail is { } tail && ragdoll.TailMesh is { } tailMesh && !body.Asleep)
        {
            tail.Update(body, frameTime);
            tailMesh.Deform(tail.Rest, tail.Pos);
        }

        if (Effects && body.Impact is { } impact)
            SpawnDust(xform, impact, body.ImpactSpeed);
    }

    /// <summary>Blends the mesh into the pose of the normal sprite. Returns false once finished.</summary>
    private bool Recover(EntityUid uid, ActiveRagdollComponent ragdoll, float frameTime)
    {
        if (ragdoll.Recovery <= 0)
        {
            var down = TryComp<StandingStateComponent>(uid, out var standing) && !standing.Standing;
            ragdoll.RecoveryAngle = down ? ragdoll.Body.FallSign * MathF.PI / 2f : 0f;
        }

        ragdoll.Recovery += frameTime;
        var t = Math.Clamp(ragdoll.Recovery / RecoveryTime * frameTime * 12f, 0f, 1f);
        Blend(ragdoll.Mesh, ragdoll.RecoveryAngle, t);
        if (ragdoll.TailMesh != null)
            Blend(ragdoll.TailMesh, ragdoll.RecoveryAngle, t);

        return ragdoll.Recovery < RecoveryTime;

        static void Blend(RagdollMesh mesh, float angle, float amount)
        {
            for (var i = 0; i < mesh.Rest.Length; i++)
            {
                mesh.Deformed[i] = Vector2.Lerp(mesh.Deformed[i], RagdollBody.Rotate(mesh.Rest[i], angle), amount);
            }
        }
    }

    /// <summary>
    /// Makes the normal sprite invisible without touching <see cref="SpriteComponent.Visible"/>,
    /// so clicking and examining keep working.
    /// </summary>
    public void Hide(Entity<SpriteComponent> sprite)
    {
        _sprite.SetPostShader(sprite.AsNullable(), new SpriteComponent.PostShaderArgs
        {
            Id = HideShader,
            Shader = _hide,
        });
    }

    public void EnsureTargets(ActiveRagdollComponent ragdoll)
    {
        ragdoll.BodyTarget ??= CreateTarget("ragdoll-body");
        ragdoll.TailBackTarget ??= CreateTarget("ragdoll-tail-back");
        ragdoll.TailFrontTarget ??= CreateTarget("ragdoll-tail-front");
    }

    public IRenderTexture CreateTarget(string name, int columns = 1)
    {
        var size = new Vector2i(RagdollCaptureOverlay.Size * columns, RagdollCaptureOverlay.Size);
        return _clyde.CreateRenderTarget(size, new RenderTargetFormatParameters(RenderTargetColorFormat.Rgba8Srgb), name: name);
    }

    private void OnDamage(Entity<ActiveRagdollComponent> ent, ref DamageChangedEvent args)
    {
        if (!args.DamageIncreased || args.DamageDelta is not { } delta)
            return;

        // Damage over time (bleeding, suffocation) must not shake the body.
        var total = delta.GetTotal().Float();
        if (total >= 3f)
            ent.Comp.Body.Hit(total);
    }

    private void OnShutdown(Entity<ActiveRagdollComponent> ent, ref ComponentShutdown args)
    {
        ent.Comp.BodyTarget?.Dispose();
        ent.Comp.TailBackTarget?.Dispose();
        ent.Comp.TailFrontTarget?.Dispose();
        ent.Comp.ProbeTarget?.Dispose();
        ent.Comp.PartsTarget?.Dispose();

        if (TryComp<SpriteComponent>(ent, out var sprite) && !TerminatingOrDeleted(ent))
            _sprite.RemovePostShader((ent.Owner, sprite), HideShader);
    }

    private void SpawnDust(TransformComponent xform, Vector2 impact, float speed)
    {
        var parent = xform.ParentUid;
        var up = -(_eye.CurrentEye.Rotation + _transform.GetWorldRotation(parent));
        var origin = xform.LocalPosition + up.RotateVec(impact / EyeManager.PixelsPerMeter);
        var count = Math.Clamp((int) (speed / 25f), 2, 7);

        for (var i = 0; i < count && Puffs.Count < 200; i++)
        {
            Puffs.Add(new Puff
            {
                Parent = parent,
                Position = origin,
                Velocity = up.RotateVec(new Vector2(_random.NextFloat(-0.7f, 0.7f), _random.NextFloat(0f, 0.25f))),
                Size = _random.NextFloat(0.04f, 0.09f),
            });
        }
    }

    private void UpdatePuffs(float frameTime)
    {
        for (var i = Puffs.Count - 1; i >= 0; i--)
        {
            var puff = Puffs[i];
            puff.Age += frameTime;
            puff.Position += puff.Velocity * frameTime;
            puff.Velocity *= MathF.Max(0f, 1f - frameTime * 5f);
            if (puff.Age > 0.6f)
                Puffs.RemoveAt(i);
            else
                Puffs[i] = puff;
        }
    }
}
