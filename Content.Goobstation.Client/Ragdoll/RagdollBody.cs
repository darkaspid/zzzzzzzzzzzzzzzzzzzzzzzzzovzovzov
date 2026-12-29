// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Numerics;

namespace Content.Goobstation.Client.Ragdoll;

/// <summary>Muscle condition of the body. Drives tone, tremor and breathing.</summary>
public enum RagdollCondition : byte
{
    Stunned,
    Critical,
    Dead,
}

/// <summary>
/// 2D verlet ragdoll with point masses, damped joints and muscle tone.
/// Units are sprite pixels, origin is the sprite centre, +Y is screen up.
/// Pure math with no engine types, so it can be tested outside of the game.
/// </summary>
public sealed class RagdollBody
{
    public const int Head = 0, Neck = 1, Pelvis = 2,
        ShoulderL = 3, ElbowL = 4, HandL = 5,
        ShoulderR = 6, ElbowR = 7, HandR = 8,
        HipL = 9, KneeL = 10, FootL = 11,
        HipR = 12, KneeR = 13, FootR = 14,
        Count = 15;

    private const float Step = 1f / 120f;
    /// <summary>How far from horizontal a body on the floor may lie, radians.</summary>
    private const float MaxLieTilt = 0.3f;
    private const float FallTime = 0.65f;
    /// <summary>The knees give way first, the trunk starts to tip only after this.</summary>
    private const float BuckleTime = 0.12f;

    /// <summary>
    /// Ways a person really ends up on the floor. Per side: shoulder, elbow, hip, knee. Last value: head.
    /// Positive angles open away from the body, negative ones fold towards it.
    /// </summary>
    private static readonly float[][] Poses =
    {
        // Lopsided on purpose: matching limbs look like a toy, four spread ones like a starfish.
        // One arm thrown past the head, the other on the stomach, one knee up.
        new[] { 2.2f, 0.3f, 0.02f, 0f, 0.15f, -0.4f, 0.15f, -0.65f, 0.35f },
        // One arm out, the other across the chest, one leg folded.
        new[] { 1.2f, 0.45f, 0.35f, -0.7f, -0.2f, -0.35f, -0.05f, 0f, -0.35f },
        // Half curled, knees at different heights.
        new[] { 0.7f, -0.5f, 0.42f, -0.7f, 0.15f, -0.3f, 0f, -0.35f, 0.4f },
        // An arm trapped by the side, the other one up.
        new[] { -0.1f, 0f, 0.05f, 0f, 1.7f, 0.5f, 0.3f, -0.65f, -0.3f },
        // Arms fallen at different angles, legs loose.
        new[] { 1.0f, -0.5f, -0.05f, -0.1f, 2.0f, 0.35f, 0.3f, -0.3f, 0.25f },
    };

    /// <summary>Poses of someone alive and in pain: clutching and curling.</summary>
    private static readonly int[] HurtPoses = { 1, 2 };
    private const int Iterations = 8;

    /// <summary>A heavy torso drags the light limbs around, not the other way round.</summary>
    private static readonly float[] Mass =
    {
        2.0f, 4.0f, 5.0f,
        2.5f, 0.8f, 0.5f,
        2.5f, 0.8f, 0.5f,
        2.5f, 1.4f, 0.9f,
        2.5f, 1.4f, 0.9f,
    };

    private readonly record struct Link(int A, int B, float Length);

    /// <summary>Joint chain parent-pivot-child with a range of motion relative to the rest pose.</summary>
    private readonly record struct Joint(int Parent, int Pivot, int Child, float Rest, float Range, float Tone);

    public readonly Vector2[] Rest = new Vector2[Count];
    public readonly Vector2[] Pos = new Vector2[Count];
    private readonly Vector2[] _prev = new Vector2[Count];
    private readonly Link[] _links;
    private readonly Joint[] _joints;
    /// <summary>The relaxed angle of each joint, a little different on every fall.</summary>
    private readonly float[] _slack;
    /// <summary>The same for critical condition.</summary>
    private readonly float[] _hurt;
    private readonly float[] _phase;
    private readonly Random _random;
    private readonly bool _sideView;

    private float _accumulator;
    private Vector2 _motion;
    private float _nextTwitch = 1f;
    private float _time;
    private float _calm;
    /// <summary>Seconds since something last pushed the body.</summary>
    private float _idle;
    /// <summary>Seconds since the current condition began.</summary>
    private float _since;
    private RagdollCondition _previous;
    private bool _started;

    /// <summary>+1: head ends up on the left side of the screen, -1: on the right.</summary>
    public float FallSign { get; private set; }

    /// <summary>The angle this body falls to, radians from upright. Every corpse lies its own way.</summary>
    public float LieAngle { get; private set; }

    /// <summary>Where on the tile the middle of the torso comes to rest.</summary>
    private readonly Vector2 _home;
    private readonly Vector2 _start;

    /// <summary>Turning speed of the whole body, radians per second.</summary>
    private float _spin;
    private bool _weightless;

    /// <summary>No gravity: the body tumbles and its limbs float.</summary>
    public bool Weightless
    {
        get => _weightless;
        set
        {
            if (_weightless == value)
                return;

            _weightless = value;
            if (value)
                _spin = (_random.Next(2) == 0 ? -1f : 1f) * Range(0.25f, 0.8f);

            _calm = 0;
            _idle = 0;
        }
    }

    /// <summary>Where the spine points right now, radians from upright.</summary>
    public float Angle
    {
        get
        {
            var spine = Pos[Neck] - Pos[Pelvis];
            return MathF.Atan2(-spine.X, spine.Y);
        }
    }

    public RagdollCondition Condition;

    /// <summary>Set for one update when the torso or head slams into the floor.</summary>
    public Vector2? Impact;
    public float ImpactSpeed;

    public bool Asleep => !Weightless && Condition == RagdollCondition.Dead && _previous == Condition
                          && (_calm > 0.8f || _idle > 4f);
    public float Time => _time;

    public RagdollBody(bool sideView, float fallSign, Vector2 scale, int seed, bool startLying)
    {
        FallSign = fallSign;
        _sideView = sideView;
        _random = new Random(seed);

        // Side views stack left and right limbs almost on top of each other.
        var arm = sideView ? 1.0f : 5.0f;
        var hand = sideView ? 1.5f : 6.0f;
        var leg = sideView ? 1.0f : 2.5f;

        Set(Head, 0, 9);
        Set(Neck, 0, 4);
        Set(Pelvis, 0, -5);
        Set(ShoulderL, -arm * 0.85f, 2.5f);
        Set(ElbowL, -hand, -1.5f);
        Set(HandL, -hand, -6);
        Set(ShoulderR, arm * 0.85f, 2.5f);
        Set(ElbowR, hand, -1.5f);
        Set(HandR, hand, -6);
        Set(HipL, -leg * 0.8f, -5.5f);
        Set(KneeL, -leg, -10);
        Set(FootL, -leg, -15);
        Set(HipR, leg * 0.8f, -5.5f);
        Set(KneeR, leg, -10);
        Set(FootR, leg, -15);

        for (var i = 0; i < Count; i++)
        {
            Rest[i] *= scale;
            Pos[i] = _prev[i] = Rest[i];
        }

        _links = new[]
        {
            // Rigid torso: a braced quad so it cannot shear flat.
            L(Neck, Pelvis), L(ShoulderL, Neck), L(ShoulderR, Neck), L(ShoulderL, ShoulderR),
            L(ShoulderL, Pelvis), L(ShoulderR, Pelvis), L(HipL, Pelvis), L(HipR, Pelvis),
            L(HipL, HipR), L(HipL, Neck), L(HipR, Neck),
            L(Head, Neck),
            L(ShoulderL, ElbowL), L(ElbowL, HandL), L(ShoulderR, ElbowR), L(ElbowR, HandR),
            L(HipL, KneeL), L(KneeL, FootL), L(HipR, KneeR), L(KneeR, FootR),
        };

        // In profile both arms sit over the torso, so wide swings would look broken.
        var swing = sideView ? 0.3f : 1f;

        _joints = new[]
        {
            J(Pelvis, Neck, Head, 0.4f, 1.0f),
            J(Neck, ShoulderL, ElbowL, 2.3f * swing, 0.5f), J(ShoulderL, ElbowL, HandL, 0.55f * swing, 0.4f),
            J(Neck, ShoulderR, ElbowR, 2.3f * swing, 0.5f), J(ShoulderR, ElbowR, HandR, 0.55f * swing, 0.4f),
            J(Neck, HipL, KneeL, 0.45f, 0.9f), J(HipL, KneeL, FootL, 0.75f, 0.8f),
            J(Neck, HipR, KneeR, 0.45f, 0.9f), J(HipR, KneeR, FootR, 0.75f, 0.8f),
        };

        var mirror = _random.Next(2) == 0;
        _slack = MakePose(Poses[_random.Next(Poses.Length)], mirror);
        _hurt = MakePose(Poses[HurtPoses[_random.Next(HurtPoses.Length)]], mirror);
        _phase = new float[_joints.Length];
        for (var j = 0; j < _joints.Length; j++)
        {
            _phase[j] = Range(0, MathF.Tau);
        }

        LieAngle = FallSign * (MathF.PI / 2f + Range(-MaxLieTilt, MaxLieTilt));
        _home = new Vector2(Range(-1f, 1f), Range(-1f, 0f));

        _start = (Rest[Neck] + Rest[Pelvis]) * 0.5f;

        if (startLying)
            Settle();

        return;

        void Set(int i, float x, float y) => Rest[i] = new Vector2(x, y);
        Link L(int a, int b) => new(a, b, Vector2.Distance(Rest[a], Rest[b]));
        Joint J(int a, int b, int c, float range, float tone) => new(a, b, c, Bend(Rest, a, b, c), range, tone);
    }

    /// <summary>Turns a pose into joint offsets, with a little noise so no two bodies match exactly.</summary>
    private float[] MakePose(float[] pose, bool mirror)
    {
        var result = new float[_joints.Length];
        result[0] = pose[8] * (mirror ? -1f : 1f);
        for (var j = 1; j < _joints.Length; j++)
        {
            // Joints are listed as: head, left arm, right arm, left leg, right leg.
            var left = _joints[j].Child is ElbowL or HandL or KneeL or FootL;
            var lower = _joints[j].Child is HandL or HandR or FootL or FootR;
            var leg = _joints[j].Child is KneeL or KneeR or FootL or FootR;
            var column = (left ^ mirror ? 0 : 4) + (leg ? 2 : 0) + (lower ? 1 : 0);
            var angle = (pose[column] + Range(-0.06f, 0.06f)) * (left ? -1f : 1f);
            result[j] = Math.Clamp(angle, -_joints[j].Range, _joints[j].Range);
        }

        return result;
    }

    /// <summary>Puts a body which was found already down straight into its final sprawl.</summary>
    private void Settle()
    {
        // Parents come before children in the joint list, so each limb is posed from the shoulder or hip out.
        for (var j = 0; j < _joints.Length; j++)
        {
            var joint = _joints[j];
            Turn(joint.Child, Pos[joint.Pivot], _slack[j]);
            if (joint.Child is ElbowL or ElbowR or KneeL or KneeR)
                Turn(joint.Child + 1, Pos[joint.Pivot], _slack[j]);
        }

        var pivot = Pos[Pelvis];
        for (var i = 0; i < Count; i++)
        {
            Turn(i, pivot, LieAngle);
        }

        var shift = _home - (Pos[Neck] + Pos[Pelvis]) * 0.5f;
        for (var i = 0; i < Count; i++)
        {
            Pos[i] += shift;
            _prev[i] = Pos[i];
        }

        _time = FallTime * 2;
        _since = 10f;

        void Turn(int point, Vector2 around, float angle) => Pos[point] = around + Rotate(Pos[point] - around, angle);
    }

    /// <summary>
    /// The body was moving at <paramref name="velocity"/> pixels per second when it gave out:
    /// it falls that way, slides past its spot and settles.
    /// </summary>
    public static float HeadingAngle(Vector2 velocity) => MathF.Atan2(-velocity.X, velocity.Y);


    /// <summary>Makes the body fall towards where it was heading, give or take.</summary>
    public void FallTowards(Vector2 velocity)
    {
        var heading = Wrap(HeadingAngle(velocity) + Range(-0.15f, 0.15f));
        // Running straight up or down has no side of its own: keep the one already picked.
        if (MathF.Abs(velocity.X) > MathF.Abs(velocity.Y) * 0.3f)
            FallSign = heading < 0 ? -1f : 1f;

        // The sprite is a side-on figure, so a corpse lies across the tile and never ends up on its head.
        LieAngle = FallSign * Math.Clamp(MathF.Abs(heading), MathF.PI / 2f - MaxLieTilt, MathF.PI / 2f + MaxLieTilt);
    }

    /// <summary>Initial toppling: the further a point is from the feet, the faster it swings.</summary>
    public void Topple(float strength = 1f)
    {
        // Loose arms and a head which drops late.
        Impulse(HandL, new Vector2(Range(-16, 4), Range(-6, 18)) * strength);
        Impulse(HandR, new Vector2(Range(-4, 16), Range(-6, 18)) * strength);
        Impulse(Head, new Vector2(-FallSign * Range(4, 14), 0) * strength);
    }

    public void Impulse(int point, Vector2 velocity)
    {
        _prev[point] -= velocity * Step;
        _calm = 0;
        _idle = 0;
    }

    /// <summary>A hit shoves the whole torso and whips one limb or the head.</summary>
    public void Hit(float damage)
    {
        var power = MathF.Min(10f + damage * 1.5f, 55f);
        var angle = Range(0, MathF.Tau);
        var direction = new Vector2(MathF.Cos(angle), MathF.Abs(MathF.Sin(angle)) * 0.5f);
        Impulse(Neck, direction * power * 0.6f);
        Impulse(Pelvis, direction * power * 0.4f);
        var limb = _random.Next(3) switch { 0 => Head, 1 => _random.Next(2) == 0 ? HandL : HandR, _ => _random.Next(2) == 0 ? FootL : FootR };
        Impulse(limb, direction * power);
        // Off-centre blows turn the body.
        _spin += Range(-1f, 1f) * MathF.Min(damage * 0.12f, 2.5f);
    }

    /// <summary>
    /// Entity moved by <paramref name="delta"/> pixels this frame. Loose parts react to changes of speed:
    /// they lag when the pull starts and carry on when it stops.
    /// </summary>
    public void Drag(Vector2 delta)
    {
        var change = delta - _motion;
        _motion = delta;
        if (delta.LengthSquared() < 0.0001f && change.LengthSquared() < 0.0001f)
            return;

        for (var i = 0; i < Count; i++)
        {
            var loose = 1f / MathF.Sqrt(Mass[i]);
            // A shift of the history is a change of velocity.
            _prev[i] += change * loose * 0.3f;
            Pos[i] -= delta * loose * 0.06f;
            _prev[i] -= delta * loose * 0.06f;
        }

        // A dragged body trails behind whatever pulls it, head first.
        var heading = MathF.Atan2(-delta.X, delta.Y);
        var turn = Wrap(heading - Angle) * MathF.Min(delta.Length() * 0.025f, 0.12f);
        Turn(turn);

        _calm = 0;
        _idle = 0;
    }

    /// <summary>Rotates the whole body around its middle without adding speed to the limbs.</summary>
    private void Turn(float angle, float limbs = 1f, Vector2? around = null)
    {
        var pivot = around ?? (Pos[Neck] + Pos[Pelvis]) * 0.5f;
        for (var i = 0; i < Count; i++)
        {
            var part = i is Neck or Pelvis or ShoulderL or ShoulderR or HipL or HipR or Head ? angle : angle * limbs;
            Pos[i] = pivot + Rotate(Pos[i] - pivot, part);
            _prev[i] = pivot + Rotate(_prev[i] - pivot, part);
        }
    }

    public void Update(float frameTime)
    {
        Impact = null;
        ImpactSpeed = 0;
        if (Asleep)
            return;

        _accumulator = MathF.Min(_accumulator + frameTime, Step * 10);
        while (_accumulator >= Step)
        {
            _accumulator -= Step;
            Tick();
        }
    }

    private void Tick()
    {
        // A new condition wakes a sleeping body.
        if (!_started || _previous != Condition)
        {
            if (_started)
                _since = 0;

            _started = true;
            _previous = Condition;
        }

        _time += Step;
        _idle += Step;
        _since += Step;
        Breathe();

        // Seen from above, gravity pushes into the screen: the fall itself is driven by GuideFall.
        var falling = !Weightless && _time < FallTime;
        var drag = Weightless ? 0.995f : falling ? 0.98f : 0.955f;

        var motion = 0f;
        for (var i = 0; i < Count; i++)
        {
            var velocity = (Pos[i] - _prev[i]) * drag;
            // Never faster than this, whatever hits it.
            var speed = velocity.Length();
            if (speed > 110f * Step)
                velocity *= 110f * Step / speed;

            motion = MathF.Max(motion, velocity.LengthSquared());
            _prev[i] = Pos[i];
            Pos[i] += velocity;
        }

        _calm = motion < 0.0004f && MathF.Abs(_spin) < 0.05f ? _calm + Step : 0;

        // Spin dies on the floor and lasts forever in space.
        Turn(_spin * Step, 0.4f);
        if (!Weightless)
            _spin *= 0.975f;

        // The middle of the torso glides once to its resting spot: no dip on the way and no pull back.
        var settle = Math.Clamp(_time / FallTime, 0f, 1f);
        var drift = Weightless
            ? (Pos[Neck] + Pos[Pelvis]) * 0.5f * 0.03f
            : ((Pos[Neck] + Pos[Pelvis]) * 0.5f - Vector2.Lerp(_start, _home, settle * settle)) * 0.25f;
        for (var i = 0; i < Count; i++)
        {
            Pos[i] -= drift;
            _prev[i] -= drift;
        }

        // Upright or head down reads as broken: ease the body back to lying, whatever turned it.
        if (!Weightless && _time > FallTime * 3 && MathF.Abs(MathF.Abs(Angle) - MathF.PI / 2f) > MaxLieTilt + 0.1f)
        {
            Turn(Math.Clamp(Wrap(LieAngle - Angle), -0.012f, 0.012f));
            _calm = 0;
        }

        // Muscles. A stun locks the body up in a tremor which wears off; death lets go over half a second.
        float tone, tremor;
        switch (Condition)
        {
            case RagdollCondition.Stunned:
                var spasm = MathF.Exp(-_since * 1.6f);
                tone = 0.012f + 0.03f * spasm;
                tremor = 0.16f * spasm;
                break;
            case RagdollCondition.Critical:
                tone = 0.004f;
                tremor = 0f;
                break;
            default:
                tone = 0.01f;
                tremor = 0f;
                break;
        }

        // While going down the limbs are still being thrown into their places.
        if (_time < FallTime * 2.5f)
            tone = MathF.Max(tone, _time < FallTime ? 0.006f : 0.025f);

        if (Weightless)
        {
            // Limbs drift lazily around their relaxed pose.
            tone = 0.002f;
            tremor = 0f;
        }
        else
        {
            GuideFall();
        }

        // Loose ends have weight: while the trunk goes down they lag and swing towards the floor.
        if (!Weightless && _time < FallTime * 1.4f)
        {
            foreach (var end in new[] { Head, ElbowL, HandL, ElbowR, HandR, KneeL, FootL, KneeR, FootR })
            {
                Pos[end] -= new Vector2(0, (end is HandL or HandR ? 130f : 70f) * Step * Step);
            }
        }

        Twitch();

        for (var iteration = 0; iteration < Iterations; iteration++)
        {
            var buckle = !Weightless && _time < FallTime
                ? MathF.Sin(MathF.PI * MathF.Min(1f, _time / FallTime * 1.15f))
                : 0f;
            // A stunned body goes stiff as a board and only relaxes as the shock wears off.
            var relax = Condition == RagdollCondition.Stunned ? 1f - MathF.Exp(-_since * 1.6f) : 1f;
            var pose = Condition == RagdollCondition.Critical ? _hurt : _slack;

            for (var j = 0; j < _joints.Length; j++)
            {
                var joint = _joints[j];
                var shake = tremor * MathF.Sin(_time * 34f + _phase[j]);
                if (Weightless)
                    shake = 0.3f * MathF.Sin(_time * 0.9f + _phase[j]);

                var target = pose[j] * relax + shake;
                var strength = tone * joint.Tone;

                // Both knees fold to the same side as the legs give way, the head drops with them.
                if (buckle > 0f && joint.Child is FootL or FootR)
                {
                    target = Math.Clamp(target + FallSign * 0.3f * buckle, -joint.Range, joint.Range);
                    strength = MathF.Max(strength, 0.008f);
                }
                else if (buckle > 0f && joint.Child is KneeL or KneeR)
                {
                    target -= FallSign * 0.12f * buckle;
                    strength = MathF.Max(strength, 0.008f);
                }

                SolveJoint(joint, target, strength);
            }

            foreach (var link in _links)
                SolveLink(link);

            if (!_sideView)
            {
                KeepApart(KneeL, -1f, 1.6f);
                KeepApart(KneeR, 1f, 1.6f);
                KeepApart(FootL, -1f, 1.8f);
                KeepApart(FootR, 1f, 1.8f);
            }

        }

        DampJoints();
    }

    /// <summary>Tips the whole body over like an accelerating inverted pendulum.</summary>
    private void GuideFall()
    {
        if (_time > FallTime)
        {
            // The body slams down the moment the fall completes.
            if (_time - Step <= FallTime)
            {
                Impact = (Pos[Neck] + Pos[Pelvis]) * 0.5f - new Vector2(0, 3f);
                ImpactSpeed = 150f;
                Slap();
            }

            if (_time < FallTime * 3 && _idle > FallTime)
                Turn(Wrap(LieAngle - Angle) * 0.04f);

            return;
        }

        var progress = Math.Clamp((_time - BuckleTime) / (FallTime - BuckleTime), 0f, 1f);
        var error = Wrap(LieAngle * MathF.Pow(progress, 2.2f) - Angle);

        // While falling never pull the body back up.
        if (error * MathF.Sign(LieAngle) > 0)
            Turn(error * 0.14f, 0.55f);
    }

    /// <summary>On hitting the floor the head whips and the loose ends bounce once.</summary>
    private void Slap()
    {
        Impulse(Head, new Vector2(-FallSign * Range(6, 16), Range(-14, 14)));
        foreach (var end in new[] { HandL, HandR, FootL, FootR })
        {
            Impulse(end, new Vector2(Range(-7, 7), Range(-4, 12)));
        }
    }

    /// <summary>Friction inside the joints. Without it limbs swing like pendulums forever.</summary>
    private void DampJoints()
    {
        foreach (var joint in _joints)
        {
            var a = joint.Pivot;
            var b = joint.Child;
            var relative = (Pos[b] - _prev[b]) - (Pos[a] - _prev[a]);
            var share = Mass[a] / (Mass[a] + Mass[b]);
            _prev[b] += relative * 0.045f * share;
            _prev[a] -= relative * 0.045f * (1f - share);
        }
    }

    private void Breathe()
    {
        if (Condition == RagdollCondition.Dead || _time < FallTime * 2)
            return;

        // Critical patients breathe slowly and in gasps (agonal breathing).
        var critical = Condition == RagdollCondition.Critical;
        var rate = critical ? 1.8f : 5f;
        var depth = critical ? 0.7f : 0.3f;
        var change = (Chest(_time) - Chest(_time - Step)) * depth;
        var spine = Pos[Neck] - Pos[Pelvis];
        if (spine.LengthSquared() < 0.01f)
            return;

        // Along the spine and into the history as well: breathing must never add speed, or the body creeps.
        var offset = Vector2.Normalize(spine) * change;
        foreach (var i in new[] { Head, Neck, ShoulderL, ShoulderR })
        {
            Pos[i] += offset;
            _prev[i] += offset;
        }

        float Chest(float time)
        {
            var breath = MathF.Max(0, MathF.Sin(time * rate));
            return critical ? breath * breath * breath * breath : breath;
        }
    }

    /// <summary>Rare single jerks of one hand, foot or the head.</summary>
    private void Twitch()
    {
        if (Condition == RagdollCondition.Dead || _time < _nextTwitch)
            return;

        var stunned = Condition == RagdollCondition.Stunned;
        _nextTwitch = _time + (stunned ? Range(0.6f, 1.6f) : Range(2.5f, 6f));
        var target = _random.Next(5) switch { 0 => HandL, 1 => HandR, 2 => FootL, 3 => FootR, _ => Head };
        var power = stunned ? 26f : 14f;
        Impulse(target, new Vector2(Range(-power, power), Range(0, power)));
    }

    private void SolveLink(Link link)
    {
        var delta = Pos[link.B] - Pos[link.A];
        var length = delta.Length();
        if (length < 0.0001f)
            return;

        var fix = delta * ((length - link.Length) / length);
        var share = Mass[link.B] / (Mass[link.A] + Mass[link.B]);
        Pos[link.A] += fix * share;
        Pos[link.B] -= fix * (1f - share);
    }

    /// <summary>Hard limit on the range of motion plus a soft muscle pull towards <paramref name="relaxed"/>.</summary>
    private void SolveJoint(Joint joint, float relaxed, float tone)
    {
        var bend = Wrap(Bend(Pos, joint.Parent, joint.Pivot, joint.Child) - joint.Rest);
        var target = Math.Clamp(bend, -joint.Range, joint.Range);
        var correction = Wrap(target - bend) * 0.4f + Wrap(relaxed - target) * tone;
        if (MathF.Abs(correction) < 0.0001f)
            return;

        var pivot = Pos[joint.Pivot];
        var moved = pivot + Rotate(Pos[joint.Child] - pivot, correction);
        var shift = moved - Pos[joint.Child];
        var share = Mass[joint.Pivot] / (Mass[joint.Pivot] + Mass[joint.Child]);
        Pos[joint.Child] += shift * share;
        Pos[joint.Pivot] -= shift * (1f - share);
    }

    /// <summary>Keeps a leg on its own side of the body's middle line.</summary>
    private void KeepApart(int point, float side, float minimum)
    {
        var spine = Pos[Neck] - Pos[Pelvis];
        if (spine.LengthSquared() < 0.01f)
            return;

        spine = Vector2.Normalize(spine);
        var normal = new Vector2(spine.Y, -spine.X) * side;
        var distance = Vector2.Dot(Pos[point] - Pos[Pelvis], normal);
        if (distance >= minimum)
            return;

        // Into the history too: a pure position fix adds no speed.
        var fix = normal * (minimum - distance) * 0.5f;
        Pos[point] += fix;
        _prev[point] += fix;
    }

    private float Range(float min, float max) => min + (max - min) * _random.NextSingle();

    private static float Bend(Vector2[] p, int a, int b, int c)
    {
        var first = p[b] - p[a];
        var second = p[c] - p[b];
        return MathF.Atan2(first.X * second.Y - first.Y * second.X, Vector2.Dot(first, second));
    }

    public static float Wrap(float angle) => MathF.IEEERemainder(angle, MathF.Tau);

    public static Vector2 Rotate(Vector2 v, float angle)
    {
        var (sin, cos) = MathF.SinCos(angle);
        return new Vector2(v.X * cos - v.Y * sin, v.X * sin + v.Y * cos);
    }
}
