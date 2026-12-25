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
    private const float Gravity = 200f;
    private const float FallTime = 0.5f;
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
            J(Neck, ShoulderL, ElbowL, 2.3f * swing, 0.5f), J(ShoulderL, ElbowL, HandL, 1.3f * swing, 0.35f),
            J(Neck, ShoulderR, ElbowR, 2.3f * swing, 0.5f), J(ShoulderR, ElbowR, HandR, 1.3f * swing, 0.35f),
            J(Neck, HipL, KneeL, 0.55f, 0.8f), J(HipL, KneeL, FootL, 1.3f, 0.5f),
            J(Neck, HipR, KneeR, 0.55f, 0.8f), J(HipR, KneeR, FootR, 1.3f, 0.5f),
        };

        _slack = new float[_joints.Length];
        _phase = new float[_joints.Length];
        for (var j = 0; j < _joints.Length; j++)
        {
            var child = _joints[j].Child;
            // Limbs fall away from the body, not through it: outwards is negative on the left, positive on the right.
            var side = child is ElbowL or HandL or KneeL or FootL ? -1f : 1f;
            _slack[j] = child switch
            {
                Head => Range(-1f, 1f),
                // Elbows and knees fold either way when seen from above.
                HandL or HandR => Range(-0.55f, 0.55f),
                // Knees fold back towards the middle, so a splayed thigh does not become a split.
                FootL or FootR => side * Range(-0.75f, 0.1f),
                _ => side * Range(-0.1f, 0.85f),
            } * _joints[j].Range;
            _phase[j] = Range(0, MathF.Tau);
        }

        LieAngle = FallSign * (MathF.PI / 2f + Range(-0.95f, 0.95f));
        _home = new Vector2(Range(-3f, 3f), Range(-4f, 2f));

        if (startLying)
            Settle();

        return;

        void Set(int i, float x, float y) => Rest[i] = new Vector2(x, y);
        Link L(int a, int b) => new(a, b, Vector2.Distance(Rest[a], Rest[b]));
        Joint J(int a, int b, int c, float range, float tone) => new(a, b, c, Bend(Rest, a, b, c), range, tone);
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

    public void Slide(Vector2 velocity)
    {
        var speed = velocity.Length();
        if (speed < 1f)
            return;

        velocity *= MathF.Min(speed, 90f) / speed;
        for (var i = 0; i < Count; i++)
        {
            _prev[i] -= velocity * Step;
        }
    }

    /// <summary>Makes the body fall towards where it was heading, give or take.</summary>
    public void FallTowards(Vector2 velocity)
    {
        LieAngle = Wrap(HeadingAngle(velocity) + Range(-0.35f, 0.35f));
        FallSign = LieAngle < 0 ? -1f : 1f;
    }

    /// <summary>Initial toppling: the further a point is from the feet, the faster it swings.</summary>
    public void Topple(float strength = 1f)
    {
        // The knees give way and the arms fly up, never the same way twice.
        Impulse(KneeL, new Vector2(Range(-35, 35), Range(-10, 20)) * strength);
        Impulse(KneeR, new Vector2(Range(-35, 35), Range(-10, 20)) * strength);
        Impulse(HandL, new Vector2(Range(-60, 20), Range(-20, 60)) * strength);
        Impulse(HandR, new Vector2(Range(-20, 60), Range(-20, 60)) * strength);
        Impulse(Head, new Vector2(-FallSign * Range(10, 35), 0) * strength);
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
    private void Turn(float angle, float limbs = 1f)
    {
        var pivot = (Pos[Neck] + Pos[Pelvis]) * 0.5f;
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

        // Gravity only matters while falling. Once flat on the floor it pushes into the screen.
        var falling = !Weightless && _time < FallTime;
        var drag = Weightless ? 0.995f : falling ? 0.98f : 0.955f;
        var gravity = falling ? 110f : 0f;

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
            Pos[i] += velocity + new Vector2(0, -gravity * Step * Step);
        }

        _calm = motion < 0.0004f && MathF.Abs(_spin) < 0.05f ? _calm + Step : 0;

        // Spin dies on the floor and lasts forever in space.
        Turn(_spin * Step, 0.4f);
        if (!Weightless)
            _spin *= 0.975f;

        // Stay over the own tile.
        var drift = ((Pos[Neck] + Pos[Pelvis]) * 0.5f - (falling || Weightless ? Vector2.Zero : _home)) * 0.04f;
        for (var i = 0; i < Count; i++)
        {
            Pos[i] -= drift;
            _prev[i] -= drift;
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
                tone = 0.001f + 0.006f * MathF.Max(0, 1f - _since * 2f);
                tremor = 0f;
                break;
        }

        // While going down the limbs are still being thrown into their places.
        if (_time < FallTime * 3)
            tone = MathF.Max(tone, 0.008f);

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

        Twitch();

        for (var iteration = 0; iteration < Iterations; iteration++)
        {
            for (var j = 0; j < _joints.Length; j++)
            {
                var shake = tremor * MathF.Sin(_time * 34f + _phase[j]);
                if (Weightless)
                    shake = 0.45f * MathF.Sin(_time * 0.9f + _phase[j]);
                SolveJoint(_joints[j], _slack[j] + shake, tone * _joints[j].Tone);
            }

            foreach (var link in _links)
                SolveLink(link);

            // Only once the body is down: fighting the fall itself would add momentum.
            if (!_sideView && !Weightless && _time > FallTime * 2)
            {
                KeepOutside(ElbowL);
                KeepOutside(HandL);
                KeepOutside(ElbowR);
                KeepOutside(HandR);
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
            // A body nearly upright on screen reads as standing: ease it over once left alone.
            else if (_idle > 0.5f && MathF.Abs(Angle) < 0.7f)
                Turn((Angle < 0 ? -1f : 1f) * 0.006f);

            return;
        }

        var progress = _time / FallTime;
        var error = Wrap(LieAngle * progress * progress - Angle);

        // While falling never pull the body back up.
        if (error * MathF.Sign(LieAngle) > 0)
            Turn(error * 0.12f, 0.35f);
    }

    /// <summary>On hitting the floor the head whips and the loose ends bounce once.</summary>
    private void Slap()
    {
        Impulse(Head, new Vector2(-FallSign * Range(10, 30), Range(-30, 30)));
        foreach (var end in new[] { HandL, HandR, FootL, FootR })
        {
            Impulse(end, new Vector2(Range(-35, 35), Range(-45, 45)));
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
        var breath = MathF.Max(0, MathF.Sin(_time * (critical ? 1.8f : 5f)));
        if (critical)
            breath *= breath * breath * breath;

        var offset = new Vector2(0, breath * (critical ? 0.022f : 0.008f));
        Pos[Neck] += offset;
        Pos[Head] += offset;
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

    /// <summary>Stops an arm from passing through the chest to the other side of the body.</summary>
    private void KeepOutside(int point)
    {
        var spine = Pos[Neck] - Pos[Pelvis];
        if (spine.LengthSquared() < 0.01f)
            return;

        spine = Vector2.Normalize(spine);
        var normal = new Vector2(spine.Y, -spine.X) * MathF.Sign(Rest[point].X);
        var distance = Vector2.Dot(Pos[point] - Pos[Pelvis], normal);
        var minimum = MathF.Abs(Rest[point].X) * 0.75f;
        if (distance >= minimum)
            return;

        // Move the history too: a pure position fix must not add speed, or the body would fly off.
        var fix = normal * (minimum - distance) * 0.3f;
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
