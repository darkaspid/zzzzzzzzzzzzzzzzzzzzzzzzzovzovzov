// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using System.Numerics;
using Content.Client.Animations;
using Content.Client.DamageState;
using Content.Goobstation.Shared.Emoting;
using Content.Shared._Goobstation.Wizard.SupermatterHalberd;
using Content.Shared.Chat.Prototypes;
using Content.Shared.Mobs.Systems;
using Robust.Client.Animations;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Animations;
using Robust.Shared.GameStates;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Goobstation.Client.Emoting;

public sealed partial class AnimatedEmotesSystem : SharedAnimatedEmotesSystem
{
    [Dependency] private AnimationPlayerSystem _anim = default!;
    [Dependency] private IPrototypeManager _prot = default!;
    [Dependency] private RaysSystem _rays = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private TransformSystem _transform = default!;
    [Dependency] private SpriteSystem _sprite = default!; // cranberry?
    [Dependency] private IEyeManager _eye = default!;
    [Dependency] private MobStateSystem _mob = default!;

    private const int TweakAnimationDurationMs = 1100; // 11 frames * 100ms per frame
    private const int FlexAnimationDurationMs = 200 * 7; // 7 frames * 200ms per frame
    private const float SpinDuration = 0.9f;
    private const float JumpDuration = 0.42f;
    private const float MoveInterruptSpeedSq = 0.35f * 0.35f;
    private static readonly TimeSpan MaxEmoteAge = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan MoveGrace = TimeSpan.FromMilliseconds(150);

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<AnimatedEmotesComponent, ComponentHandleState>(OnHandleState);

        SubscribeLocalEvent<AnimatedEmotesComponent, AnimationFlipEmoteEvent>(OnFlip);
        SubscribeLocalEvent<AnimatedEmotesComponent, AnimationSpinEmoteEvent>(OnSpin);
        SubscribeLocalEvent<AnimatedEmotesComponent, AnimationJumpEmoteEvent>(OnJump);
        SubscribeLocalEvent<AnimatedEmotesComponent, AnimationTweakEmoteEvent>(OnTweak);
        SubscribeLocalEvent<AnimatedEmotesComponent, AnimationFlexEmoteEvent>(OnFlex);
        SubscribeLocalEvent<AnimatedEmotesComponent, AnimationEmoteEvent>(OnProceduralEmote);
        SubscribeNetworkEvent<BibleFartSmiteEvent>(OnBibleSmite);
        SubscribeLocalEvent<AnimatedEmotesComponent, SpriteOverrideEvent>(OnSpriteOverride);
        SubscribeLocalEvent<EmoteMotionComponent, ComponentShutdown>(OnMotionShutdown);
    }

    public void OnBibleSmite(BibleFartSmiteEvent args)
    {
        EntityUid uid = GetEntity(args.Bible);
        if (!_timing.IsFirstTimePredicted || uid == EntityUid.Invalid)
            return;

        var rays = _rays.DoRays(_transform.GetMapCoordinates(uid),
            Color.LightGoldenrodYellow,
            Color.AntiqueWhite,
            10,
            15,
            minMaxRadius: new Vector2(3f, 6f),
            minMaxEnergy: new Vector2(2f, 4f),
            proto: "EffectRayCharge",
            server: false);

        if (rays == null)
            return;

        var track = EnsureComp<TrackUserComponent>(rays.Value);
        track.User = uid;
    }

    public void PlayEmote(EntityUid uid, Animation anim, string animationKey = "emoteAnimKeyId")
    {
        if (_anim.HasRunningAnimation(uid, animationKey))
            return;

        _anim.Play(uid, anim, animationKey);
    }

    private void OnHandleState(EntityUid uid, AnimatedEmotesComponent component, ref ComponentHandleState args)
    {
        if (args.Current is not AnimatedEmotesComponentState state)
            return;

        var fresh = state.EmoteTime > component.LastPlayedTime && _timing.CurTime - state.EmoteTime <= MaxEmoteAge;
        component.Emote = state.Emote;
        component.EmoteTime = state.EmoteTime;
        component.LastPlayedTime = state.EmoteTime;

        if (!fresh || !_prot.TryIndex<EmotePrototype>(state.Emote, out var emote))
            return;

        if (emote.Event != null)
            RaiseLocalEvent(uid, emote.Event);
    }

    // ───────────────────────── procedural motion player ─────────────────────────

    private void OnFlip(Entity<AnimatedEmotesComponent> ent, ref AnimationFlipEmoteEvent args)
        => StartMotion(ent, EmoteMotions.Flip, (float) FlipDuration.TotalSeconds, 1f, false);

    private void OnSpin(Entity<AnimatedEmotesComponent> ent, ref AnimationSpinEmoteEvent args)
        => StartMotion(ent, EmoteMotions.Spin, SpinDuration, 1f, false);

    private void OnJump(Entity<AnimatedEmotesComponent> ent, ref AnimationJumpEmoteEvent args)
        => StartMotion(ent, EmoteMotions.Jump, JumpDuration, 1f, false);

    private void OnProceduralEmote(Entity<AnimatedEmotesComponent> ent, ref AnimationEmoteEvent args)
    {
        var def = EmoteMotions.Get(args.Kind);
        if (def == null)
            return;

        StartMotion(ent, def, args.ResolvedDuration, args.ResolvedIntensity, args.InterruptOnMove);
    }

    private void StartMotion(EntityUid uid, MotionDef def, float duration, float intensity, bool interruptOnMove)
    {
        if (duration <= 0f
            || HasComp<EmoteMotionComponent>(uid) // already animating, ignore like the old PlayEmote did
            || !TryComp<SpriteComponent>(uid, out var sprite))
            return;

        var motion = AddComp<EmoteMotionComponent>(uid);
        motion.Def = def;
        motion.Duration = duration;
        motion.InterruptOnMove = interruptOnMove;
        motion.Start = _timing.RealTime;
        motion.BaseOffset = sprite.Offset;
        motion.BaseScale = sprite.Scale;
        motion.BaseRotation = sprite.Rotation;
        motion.BaseLocalRotation = Transform(uid).LocalRotation;
        motion.Context = new MotionContext(intensity, GetFacing(uid, sprite), duration);
    }

    /// <summary>Direction the entity looks at in sprite/screen space (offset space of the sprite).</summary>
    private Vector2 GetFacing(EntityUid uid, SpriteComponent sprite)
    {
        // Sprites that rotate with the entity have a local frame in which "forward" is always south.
        if (!sprite.NoRotation)
            return new Vector2(0f, -1f);

        var world = _transform.GetWorldRotation(uid);
        var vec = world.GetCardinalDir().ToVec();
        return _eye.CurrentEye.Rotation.RotateVec(vec);
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        var now = _timing.RealTime;
        var query = EntityQueryEnumerator<EmoteMotionComponent, SpriteComponent>();
        while (query.MoveNext(out var uid, out var motion, out var sprite))
        {
            var elapsed = now - motion.Start;
            var t = (float) (elapsed.TotalSeconds / motion.Duration);

            if (t >= 1f
                || _mob.IsIncapacitated(uid)
                || (motion.InterruptOnMove && elapsed > MoveGrace && IsMoving(uid)))
            {
                EndMotion((uid, motion, sprite), true);
                continue;
            }

            var pose = motion.Def.Pose(t, motion.Context);

            _sprite.SetOffset((uid, sprite), motion.BaseOffset + pose.Offset);
            _sprite.SetRotation((uid, sprite), motion.BaseRotation + new Angle(pose.Rotation));

            var scale = motion.BaseScale * pose.Scale;
            if (scale != sprite.Scale)
                _sprite.SetScale((uid, sprite), scale);

            if (motion.Def.EntityRotation is { } entityRotation)
                _transform.SetLocalRotation(uid, motion.BaseLocalRotation + new Angle(entityRotation(t, motion.Context)));
        }
    }

    private bool IsMoving(EntityUid uid)
        => TryComp<PhysicsComponent>(uid, out var phys) && phys.LinearVelocity.LengthSquared() > MoveInterruptSpeedSq;

    private void EndMotion(Entity<EmoteMotionComponent, SpriteComponent> ent, bool restoreRotation)
    {
        var (uid, motion, sprite) = ent;

        _sprite.SetOffset((uid, sprite), motion.BaseOffset);
        _sprite.SetScale((uid, sprite), motion.BaseScale);
        if (restoreRotation)
            _sprite.SetRotation((uid, sprite), motion.BaseRotation);

        // Entity rotation (Spin): only snap back when the entity wasn't turned by something else meanwhile.
        if (motion.Def.EntityRotation != null)
        {
            var xform = Transform(uid);
            if (MathF.Abs((float) Angle.ShortestDistance(xform.LocalRotation, motion.BaseLocalRotation).Degrees) < 1f)
                _transform.SetLocalRotation(uid, motion.BaseLocalRotation);
        }

        RemCompDeferred<EmoteMotionComponent>(uid);
    }

    private void OnMotionShutdown(Entity<EmoteMotionComponent> ent, ref ComponentShutdown args)
    {
        // Safety net: if the component is removed from outside, never leave the sprite squashed/offset.
        if (TerminatingOrDeleted(ent) || !TryComp<SpriteComponent>(ent, out var sprite))
            return;

        _sprite.SetOffset((ent, sprite), ent.Comp.BaseOffset);
        _sprite.SetScale((ent, sprite), ent.Comp.BaseScale);
    }

    // ───────────────────────── sprite-state emotes (unchanged) ─────────────────────────

    private void OnTweak(Entity<AnimatedEmotesComponent> ent, ref AnimationTweakEmoteEvent args)
    {
        NetEntity netEntity = EntityManager.GetNetEntity(ent.Owner);

        if (!EntityManager.TryGetEntityData(netEntity, out _, out var metaData))
        {
            var sawmill = Logger.GetSawmill("tweak-emotes");
            sawmill.Warning($"EntityPrototype is null for entity {netEntity}");
            return;
        }

        if (metaData.EntityPrototype == null)
        {
            var sawmill = Logger.GetSawmill("tweak-emotes");
            sawmill.Warning($"EntityPrototype is null for entity {netEntity} (Type: {metaData.EntityName})");
            return;
        }

        var stateNumber = string.Concat(metaData.EntityPrototype.ID.Where(Char.IsDigit));
        if (string.IsNullOrEmpty(stateNumber))
        {
            stateNumber = "0";
        }

        var a = new Animation
        {
            Length = TimeSpan.FromMilliseconds(TweakAnimationDurationMs),
            AnimationTracks =
            {
                new AnimationTrackSpriteFlick
                {
                    LayerKey = DamageStateVisualLayers.Base,
                    KeyFrames =
                    {
                        new AnimationTrackSpriteFlick.KeyFrame(new RSI.StateId($"{metaData.EntityPrototype.SetName}-tweaking-{stateNumber}"), 0f)
                    }
                }
            }
        };
        PlayEmote(ent, a);
    }

    private void OnFlex(Entity<AnimatedEmotesComponent> ent, ref AnimationFlexEmoteEvent args)
    {
        NetEntity netEntity = EntityManager.GetNetEntity(ent.Owner);

        if (!EntityManager.TryGetEntityData(netEntity, out _, out var metaData))
        {
            var sawmill = Logger.GetSawmill("flex-emotes");
            sawmill.Warning($"EntityPrototype is null for entity {netEntity}");
            return;
        }

        if (metaData.EntityPrototype == null)
        {
            var sawmill = Logger.GetSawmill("flex-emotes");
            sawmill.Warning($"EntityPrototype is null for entity {netEntity} (Type: {metaData.EntityName})");
            return;
        }

        var a = new Animation
        {
            Length = TimeSpan.FromMilliseconds(FlexAnimationDurationMs + 100), // give it time to reset
            AnimationTracks =
            {
                new AnimationTrackSpriteFlick
                {
                    LayerKey = DamageStateVisualLayers.Base,
                    KeyFrames =
                    {
                        new AnimationTrackSpriteFlick.KeyFrame(new RSI.StateId($"{metaData.EntityPrototype.SetName?.ToLower()}_flex"), 0f),
                        new AnimationTrackSpriteFlick.KeyFrame(new RSI.StateId($"{metaData.EntityPrototype.SetName?.ToLower()}"), FlexAnimationDurationMs / 1000f)
                    }
                },
                // don't display the glow while flexing
                new AnimationTrackSpriteFlick
                {
                    LayerKey = DamageStateVisualLayers.BaseUnshaded,
                    KeyFrames =
                    {
                        new AnimationTrackSpriteFlick.KeyFrame(new RSI.StateId($"{metaData.EntityPrototype.SetName?.ToLower()}_flex_damage"), 0f),
                        new AnimationTrackSpriteFlick.KeyFrame(new RSI.StateId($"nautdamage"), FlexAnimationDurationMs / 1000f)
                    }
                }
            }
        };
        PlayEmote(ent, a);
    }

    // Entity was knocked down / sprite got overridden: kill any running motion immediately.
    private void OnSpriteOverride(EntityUid ent, AnimatedEmotesComponent _, ref SpriteOverrideEvent args)
    {
        var sprite = CompOrNull<SpriteComponent>(ent);
        if (sprite == null)
            return;

        if (TryComp<EmoteMotionComponent>(ent, out var motion))
            EndMotion((ent, motion, sprite), false); // the override sets the rotation itself

        _anim.Stop(ent, "emoteAnimSpin");

        if (sprite.Rotation != 90)
            _sprite.SetRotation(ent, 90);
    }
}
