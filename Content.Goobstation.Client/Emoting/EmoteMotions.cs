// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Goobstation.Shared.Emoting;

namespace Content.Goobstation.Client.Emoting;

/// <summary>Sprite pose relative to the sprite's resting state. Offset in tiles, Rotation in radians.</summary>
public readonly record struct EmotePose(Vector2 Offset, float Rotation, Vector2 Scale)
{
    public static readonly EmotePose Rest = new(Vector2.Zero, 0f, Vector2.One);
}

/// <summary>Per-play data a motion function may need.</summary>
/// <param name="Intensity">Amplitude multiplier from the emote prototype.</param>
/// <param name="Facing">Screen-space direction the entity looks at (unit-ish vector, may be zero).</param>
/// <param name="Duration">Total seconds.</param>
public readonly record struct MotionContext(float Intensity, Vector2 Facing, float Duration)
{
    /// <summary>+1 when looking east / north / south, -1 when looking west. Sign convention for rotations.</summary>
    public float Dir => Facing.X < -0.1f ? -1f : 1f;

    /// <summary>1 if the entity looks sideways (east/west) – lean/slide emotes use it.</summary>
    public float Side => MathF.Abs(Facing.X) > 0.1f ? 1f : 0f;
}

public delegate EmotePose PoseFunc(float t, MotionContext ctx);
public delegate float AngleFunc(float t, MotionContext ctx);

/// <summary>
///     A motion is a pure function t∈[0,1] → pose. It is evaluated every frame (no keyframe interpolation
///     artifacts), must return <see cref="EmotePose.Rest"/> (or a full-turn multiple) at t = 1.
///     <paramref name="EntityRotation"/> optionally rotates the entity itself (real facing change, used by Spin).
/// </summary>
public sealed record MotionDef(PoseFunc Pose, AngleFunc? EntityRotation = null);

public static class EmoteMotions
{
    // Vertical distance (tiles) from sprite centre to the feet. Used to keep feet planted while squashing.
    private const float FootY = -0.44f;
    private const float Tau = MathF.Tau;
    private const float Pi = MathF.PI;

    // ───────────────────────── registry ─────────────────────────

    public static readonly MotionDef Flip = new(FlipPose);
    public static readonly MotionDef Jump = new(JumpPose);
    public static readonly MotionDef Spin = new(SpinPose, SpinAngle);

    private static readonly MotionDef Backflip = new(BackflipPose);
    private static readonly MotionDef Breakdance = new(BreakdancePose);
    private static readonly MotionDef Headspin = new(HeadspinPose);
    private static readonly MotionDef Pirouette = new(PirouettePose);
    private static readonly MotionDef Moonwalk = new(MoonwalkPose);
    private static readonly MotionDef Dab = new(DabPose);
    private static readonly MotionDef Floss = new(FlossPose);
    private static readonly MotionDef Robot = new(RobotPose);
    private static readonly MotionDef Wiggle = new(WigglePose);
    private static readonly MotionDef Boogie = new(BoogiePose);
    private static readonly MotionDef Bow = new(BowPose);
    private static readonly MotionDef Cheer = new(CheerPose);
    private static readonly MotionDef Shiver = new(ShiverPose);
    private static readonly MotionDef Cartwheel = new(CartwheelPose);
    private static readonly MotionDef Tantrum = new(TantrumPose);
    private static readonly MotionDef Sway = new(SwayPose);

    public static MotionDef? Get(EmoteAnimationKind kind) => kind switch
    {
        EmoteAnimationKind.Backflip => Backflip,
        EmoteAnimationKind.Breakdance => Breakdance,
        EmoteAnimationKind.Headspin => Headspin,
        EmoteAnimationKind.Pirouette => Pirouette,
        EmoteAnimationKind.Moonwalk => Moonwalk,
        EmoteAnimationKind.Dab => Dab,
        EmoteAnimationKind.Floss => Floss,
        EmoteAnimationKind.Robot => Robot,
        EmoteAnimationKind.Wiggle => Wiggle,
        EmoteAnimationKind.Boogie => Boogie,
        EmoteAnimationKind.Bow => Bow,
        EmoteAnimationKind.Cheer => Cheer,
        EmoteAnimationKind.Shiver => Shiver,
        EmoteAnimationKind.Cartwheel => Cartwheel,
        EmoteAnimationKind.Tantrum => Tantrum,
        EmoteAnimationKind.Sway => Sway,
        _ => null,
    };

    // ───────────────────────── helpers ─────────────────────────

    private static float Clamp01(float x) => x < 0f ? 0f : x > 1f ? 1f : x;
    private static float Mix(float a, float b, float k) => a + (b - a) * k;
    private static float Seg(float t, float a, float b) => Clamp01((t - a) / (b - a));
    private static float Smooth(float x) { x = Clamp01(x); return x * x * (3f - 2f * x); }
    private static float OutCubic(float x) { x = 1f - Clamp01(x); return 1f - x * x * x; }
    private static float OutQuad(float x) { x = 1f - Clamp01(x); return 1f - x * x; }

    /// <summary>Overshooting ease-out ("pop").</summary>
    private static float OutBack(float x, float s = 1.70158f)
    {
        x = Clamp01(x) - 1f;
        return 1f + (s + 1f) * x * x * x + s * x * x;
    }

    /// <summary>Smooth fade in over <paramref name="inT"/> and fade out over <paramref name="outT"/>.</summary>
    private static float Env(float t, float inT, float outT)
        => Smooth(t / inT) * Smooth((1f - t) / outT);

    /// <summary>
    ///     Fake rotation around the vertical axis: scale.X = cos(phase), never fully collapsing
    ///     so the sprite keeps a thin sliver and doesn't flicker.
    /// </summary>
    private static float Turn(float phase)
    {
        var c = MathF.Cos(phase);
        var mag = MathF.Max(MathF.Abs(c), 0.14f);
        return c < 0f ? -mag : mag;
    }

    private static EmotePose P(float x, float y, float rot = 0f, float sx = 1f, float sy = 1f)
        => new(new Vector2(x, y), rot, new Vector2(sx, sy));

    /// <summary>Offset that keeps the feet planted when scaling Y by <paramref name="sy"/>.</summary>
    private static float Anchor(float sy) => FootY * (1f - sy);

    private static float Frac(float x) => x - MathF.Floor(x);

    private readonly record struct HopState(float Y, float Sx, float Sy, float Air);

    /// <summary>
    ///     Anticipation crouch [0,a] → stretched airborne parabola [a,b] → squash landing [b,1].
    ///     Air goes 0→1 during flight. The building block of flips, jumps and cheers.
    /// </summary>
    private static HopState Hop(float t, float a, float b, float height, float crouch = 0.14f, float landSquash = 0.12f)
    {
        if (t < a)
        {
            var k = Smooth(Seg(t, 0f, a));
            var sy = 1f - crouch * k;
            return new HopState(Anchor(sy), 1f + crouch * 0.6f * k, sy, 0f);
        }

        if (t < b)
        {
            var u = Seg(t, a, b);
            var launch = Smooth(Seg(u, 0f, 0.2f)); // crouch → stretch
            var stretch = 0.07f * MathF.Sin(Pi * u);
            var sy = Mix(1f - crouch, 1f, launch) + stretch;
            var sx = Mix(1f + crouch * 0.6f, 1f, launch) - stretch * 0.5f;
            var y = height * 4f * u * (1f - u) + Anchor(sy) * (1f - launch);
            return new HopState(y, sx, sy, u);
        }

        var m = Seg(t, b, 1f);
        var sq = landSquash * MathF.Sin(Pi * m) * (1f - 0.3f * m);
        var lsy = 1f - sq;
        return new HopState(Anchor(lsy), 1f + sq * 0.7f, lsy, 1f);
    }

    // ───────────────────────── upgraded classics ─────────────────────────

    /// <summary>Forward flip in the direction the entity looks at, with crouch, stretch and a landing squash.</summary>
    private static EmotePose FlipPose(float t, MotionContext c)
    {
        var h = Hop(t, 0.14f, 0.86f, 0.5f * c.Intensity);
        var rot = -c.Dir * Tau * Mix(h.Air, Smooth(h.Air), 0.5f);
        return P(0f, h.Y, rot, h.Sx, h.Sy);
    }

    private static EmotePose BackflipPose(float t, MotionContext c)
    {
        var h = Hop(t, 0.18f, 0.88f, 0.62f * c.Intensity, 0.16f, 0.14f);
        var rot = c.Dir * Tau * Mix(h.Air, Smooth(h.Air), 0.5f);
        return P(-c.Dir * c.Side * 0.12f * MathF.Sin(Pi * h.Air), h.Y, rot, h.Sx, h.Sy);
    }

    private static EmotePose JumpPose(float t, MotionContext c)
    {
        var h = Hop(t, 0.2f, 0.78f, 0.38f * c.Intensity, 0.12f, 0.12f);
        return P(0f, h.Y, 0f, h.Sx, h.Sy);
    }

    private static EmotePose SpinPose(float t, MotionContext c)
    {
        // small hop while the entity itself rotates (SpinAngle)
        var h = Hop(t, 0.08f, 0.92f, 0.1f * c.Intensity, 0.06f, 0.06f);
        return P(0f, h.Y, 0f, h.Sx, h.Sy);
    }

    /// <summary>Three full turns in 0.9s with ease-in/out. Real entity rotation → sprite cycles through all directions.</summary>
    private static float SpinAngle(float t, MotionContext c)
        => Tau * 3f * Mix(t, Smooth(t), 0.75f);

    // ───────────────────────── new emotes ─────────────────────────

    /// <summary>
    ///     Windmill: drop to the floor, spin on the back with body bumps, momentum stand-up.
    ///     Rotation is unwrapped (ends at 12π ≡ 0) so there is no snap at the end.
    /// </summary>
    private static EmotePose BreakdancePose(float t, MotionContext c)
    {
        const float lie = Pi * 0.5f;
        const float turns = 5f;
        var sgn = c.Dir;
        var I = c.Intensity;

        if (t < 0.12f)
        {
            var k = Seg(t, 0f, 0.12f);
            var r = OutCubic(k);
            var y = -0.12f * r + 0.05f * MathF.Sin(Pi * k);
            return P(0f, y, sgn * lie * r);
        }

        if (t < 0.84f)
        {
            var s = Seg(t, 0.12f, 0.84f);
            var phi = Tau * turns * Mix(s, Smooth(s), 0.6f);
            var y = -0.12f + 0.035f * I * MathF.Abs(MathF.Sin(2f * phi));
            var x = 0.03f * I * MathF.Sin(phi);
            return P(x, y, sgn * (lie + phi));
        }

        var g = Smooth(Seg(t, 0.84f, 1f));
        var rot = sgn * (lie + Tau * turns + Pi * 1.5f * g);
        var yy = -0.12f * (1f - g) + 0.08f * MathF.Sin(Pi * g);
        var sy = 1f + 0.06f * MathF.Sin(Pi * g);
        return P(0f, yy, rot, 1f, sy);
    }

    /// <summary>Handstand hop, 9 fast turntable turns with a wobbling axis, flip back onto the feet.</summary>
    private static EmotePose HeadspinPose(float t, MotionContext c)
    {
        var sgn = c.Dir;
        if (t < 0.14f)
        {
            var k = Smooth(Seg(t, 0f, 0.14f));
            return P(0f, 0.16f * MathF.Sin(Pi * k), sgn * Pi * k, 1f, 1f + 0.05f * MathF.Sin(Pi * k));
        }

        if (t < 0.86f)
        {
            var s = Seg(t, 0.14f, 0.86f);
            var phi = Tau * 9f * Smooth(s);
            var wobble = 0.06f * MathF.Sin(Tau * 1.5f * s) * MathF.Sin(Pi * s);
            return P(0.015f * MathF.Sin(phi * 0.5f), -0.04f, sgn * Pi + wobble, Turn(phi), 1f);
        }

        var g = Smooth(Seg(t, 0.86f, 1f));
        return P(0f, 0.16f * MathF.Sin(Pi * g), sgn * (Pi + Pi * g), 1f, 1f + 0.05f * MathF.Sin(Pi * g));
    }

    /// <summary>Ballerina turn: relevé (tiptoe stretch) and three fast turntable turns with a decelerating finish.</summary>
    private static EmotePose PirouettePose(float t, MotionContext c)
    {
        var prep = Smooth(Seg(t, 0f, 0.1f)) * (1f - Smooth(Seg(t, 0.1f, 0.18f)));
        var lift = Smooth(Seg(t, 0.1f, 0.25f)) * (1f - Smooth(Seg(t, 0.8f, 0.92f)));
        var s = Seg(t, 0.1f, 0.92f);
        var phi = Tau * 3f * Mix(Smooth(s), OutQuad(s), 0.5f);

        var sy = 1f - 0.1f * prep + 0.06f * lift;
        var y = 0.06f * lift * c.Intensity + Anchor(sy) * (1f - lift);

        // soft landing squash at the end
        var land = MathF.Sin(Pi * Seg(t, 0.9f, 1f)) * 0.05f;
        sy -= land;
        y += Anchor(1f - land) * 1f;
        return P(0f, y, 0f, Turn(phi), sy);
    }

    /// <summary>Glide backwards from where the entity looks, hold the pose, slide back to the start.</summary>
    private static EmotePose MoonwalkPose(float t, MotionContext c)
    {
        float pos;
        if (t < 0.55f)
            pos = OutQuad(Seg(t, 0f, 0.55f));
        else if (t < 0.7f)
            pos = 1f;
        else
            pos = 1f - Smooth(Seg(t, 0.7f, 1f));

        var env = Env(t, 0.1f, 0.1f);
        var back = -c.Facing * 0.55f * c.Intensity * pos;
        var step = 0.018f * MathF.Abs(MathF.Sin(Tau * 5f * t)) * env;
        var lean = c.Dir * c.Side * 0.07f * pos * env;
        var shimmy = 0.012f * MathF.Sin(Tau * 10f * t) * env;
        return new EmotePose(new Vector2(back.X, back.Y + step), lean + shimmy, Vector2.One);
    }

    /// <summary>Snap into the dab (overshooting lean, squash, pop), shaky hold, release.</summary>
    private static EmotePose DabPose(float t, MotionContext c)
    {
        var k = OutBack(Seg(t, 0f, 0.08f), 2.2f);
        var rel = Smooth(Seg(t, 0.72f, 1f));
        var a = k * (1f - rel);
        var hold = Smooth(Seg(t, 0.1f, 0.2f)) * (1f - Smooth(Seg(t, 0.68f, 0.76f)));

        var rot = -c.Dir * 0.5f * a * c.Intensity + 0.012f * MathF.Sin(Tau * 14f * t) * hold;
        var sy = 1f - 0.05f * a;
        var sx = 1f + 0.07f * MathF.Sin(Pi * Seg(t, 0f, 0.2f));
        return P(c.Dir * 0.05f * a, -0.04f * a + Anchor(sy), rot, sx, sy);
    }

    /// <summary>Hips swing one way while the torso tilts the other, ~4 Hz.</summary>
    private static EmotePose FlossPose(float t, MotionContext c)
    {
        var env = Env(t, 0.08f, 0.1f);
        var w = Tau * 11f * t;
        var x = 0.12f * c.Intensity * MathF.Sin(w) * env;
        var rot = -0.15f * c.Intensity * MathF.Sin(w) * env;
        var sx = 1f + 0.03f * MathF.Cos(2f * w) * env;
        var y = 0.012f * MathF.Abs(MathF.Cos(w)) * env;
        return P(x, y, rot, sx, 1f);
    }

    /// <summary>Stop-motion robot: hard 6 Hz poses, no interpolation.</summary>
    private static readonly float[] RobotRot = { 0f, 0.24f, 0.24f, 0f, -0.24f, -0.24f, 0f, 0.35f, -0.35f, 0f, 0.18f, 0f };
    private static readonly float[] RobotX = { 0f, 0.05f, 0.05f, 0f, -0.05f, -0.05f, 0f, 0.03f, -0.03f, 0f, 0.04f, 0f };
    private static readonly float[] RobotSy = { 1f, 1f, 0.95f, 1f, 1f, 0.95f, 1.04f, 1f, 1f, 0.96f, 1f, 1f };

    private static EmotePose RobotPose(float t, MotionContext c)
    {
        const float rate = 6f;
        var i = (int) MathF.Floor(t * c.Duration * rate);
        var last = (int) MathF.Floor(c.Duration * rate) - 1;
        if (i <= 0 || i >= last)
            return EmotePose.Rest; // neutral first/last step

        var n = i % RobotRot.Length;
        var sy = RobotSy[n];
        return P(RobotX[n] * c.Intensity, Anchor(sy), RobotRot[n] * c.Intensity, 1f, sy);
    }

    /// <summary>Quick shimmy: rotation and width pulse at ~8 Hz.</summary>
    private static EmotePose WigglePose(float t, MotionContext c)
    {
        var env = Env(t, 0.1f, 0.15f);
        var w = Tau * 8f * t;
        return P(0.03f * c.Intensity * MathF.Sin(w + Pi * 0.5f) * env,
            0.01f * MathF.Abs(MathF.Sin(w)) * env,
            0.22f * c.Intensity * MathF.Sin(w) * env,
            1f + 0.06f * MathF.Cos(w) * env,
            1f);
    }

    /// <summary>Disco groove: bounce per beat, alternating lean, squash on the downbeat, a spin on the last beats.</summary>
    private static EmotePose BoogiePose(float t, MotionContext c)
    {
        const float beats = 7f;
        var b = t * beats;
        var bp = Frac(b);
        var env = Env(t, 0.1f, 0.1f);
        var up = MathF.Sin(Pi * bp);

        var y = 0.075f * c.Intensity * up * env;
        var rot = 0.13f * c.Intensity * MathF.Sin(Pi * b) * env;
        var x = 0.06f * c.Intensity * MathF.Sin(Pi * b) * env;
        var sy = 1f + (0.05f * up - 0.03f * (1f - up)) * env;
        var sx = 1f - (0.03f * up - 0.02f * (1f - up)) * env;

        var spin = Smooth(Seg(b, 5f, 6.6f));
        if (spin > 0f)
            sx *= Turn(Tau * spin);

        return P(x, y + Anchor(sy) * (1f - up), rot, sx, sy);
    }

    /// <summary>Respectful bow: lean in the facing direction, squash, hold, rise.</summary>
    private static EmotePose BowPose(float t, MotionContext c)
    {
        var a = Smooth(Seg(t, 0f, 0.28f)) * (1f - Smooth(Seg(t, 0.62f, 1f)));
        var sy = 1f - 0.16f * a;
        return P(c.Dir * c.Side * 0.07f * a, Anchor(sy) - 0.02f * a,
            -c.Dir * c.Side * 0.28f * c.Intensity * a, 1f + 0.06f * a, sy);
    }

    /// <summary>Three hops of growing height with alternating tilt; the last one ends with a full turn.</summary>
    private static EmotePose CheerPose(float t, MotionContext c)
    {
        var scaled = t * 3f;
        var idx = Math.Min(2, (int) MathF.Floor(scaled));
        var s = scaled - idx;
        var height = idx switch { 0 => 0.18f, 1 => 0.24f, _ => 0.36f } * c.Intensity;
        var h = Hop(s, 0.1f, 0.88f, height, 0.12f, 0.1f);

        var tilt = (idx % 2 == 0 ? 1f : -1f) * 0.12f * MathF.Sin(Pi * h.Air);
        var sx = h.Sx;
        if (idx == 2)
            sx *= Turn(Tau * Smooth(h.Air));

        return P(0f, h.Y, tilt, sx, h.Sy);
    }

    /// <summary>High-frequency layered-sine jitter, huddled posture.</summary>
    private static EmotePose ShiverPose(float t, MotionContext c)
    {
        var env = Env(t, 0.12f, 0.2f);
        var n = MathF.Sin(Tau * 23f * t) + 0.6f * MathF.Sin(Tau * 37f * t + 1.3f);
        var sy = 1f - 0.015f * env;
        return P(0.018f * c.Intensity * n * env,
            0.008f * MathF.Sin(Tau * 31f * t + 0.5f) * env + Anchor(sy),
            0.025f * MathF.Sin(Tau * 19f * t) * env, 1f, sy);
    }

    /// <summary>Roll sideways and back: rotation and travel share one phase so the "wheel" really rolls.</summary>
    private static EmotePose CartwheelPose(float t, MotionContext c)
    {
        var tau = Mix(t, Smooth(t), 0.7f);
        var ph = MathF.Sin(Pi * tau);
        var v = c.Dir;
        return P(v * 0.4f * c.Intensity * ph, 0.1f * c.Intensity * ph, -v * Tau * ph);
    }

    /// <summary>Four stomps: lift, slam with an impact squash that decays, angry shake.</summary>
    private static EmotePose TantrumPose(float t, MotionContext c)
    {
        var s = t * 4f;
        var sp = Frac(s);
        var env = Env(t, 0.05f, 0.1f);
        float lift = 0f, sq = 0f;
        if (sp < 0.55f)
        {
            lift = MathF.Sin(Pi * sp / 0.55f);
        }
        else
        {
            var m = (sp - 0.55f) / 0.45f;
            sq = 0.13f * (1f - m) * (1f - m);
        }

        var sy = 1f + 0.03f * lift - sq;
        var y = 0.06f * c.Intensity * lift + Anchor(sy);
        var rot = 0.07f * MathF.Sin(Pi * s) * env + 0.02f * MathF.Sin(Tau * 12f * t) * env;
        var x = 0.02f * MathF.Sin(Tau * 12f * t) * env;
        return P(x, y, rot, 1f + sq * 0.6f, sy);
    }

    /// <summary>Slow lazy side-to-side sway.</summary>
    private static EmotePose SwayPose(float t, MotionContext c)
    {
        var env = Env(t, 0.15f, 0.15f);
        var w = Tau * 2f * t;
        return P(0.06f * c.Intensity * MathF.Sin(w) * env,
            0.012f * MathF.Cos(2f * w) * env,
            0.14f * c.Intensity * MathF.Sin(w) * env);
    }
}
