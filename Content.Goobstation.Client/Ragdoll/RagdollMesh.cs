// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Numerics;

namespace Content.Goobstation.Client.Ragdoll;

/// <summary>A bone is a segment between two simulated points.</summary>
public readonly record struct RagdollBone(int A, int B, float Radius, int Order);

/// <summary>
/// Grid mesh over the captured character image, deformed by linear blend skinning.
/// Clothes, markings and held items are part of the image, so they bend together with the body.
/// </summary>
public sealed class RagdollMesh
{
    private const int Influences = 3;

    public readonly Vector2[] Rest;
    public readonly Vector2[] Deformed;
    public readonly ushort[] Indices;

    private readonly RagdollBone[] _bones;
    private readonly int[] _bone;
    private readonly float[] _weight;
    private readonly float[] _angle;
    /// <summary>Rotation step of rigid parts, zero for the soft mesh. Stops pixel art edges from shimmering.</summary>
    private readonly float _snap;
    /// <summary>Arms and legs which bend smoothly at the elbow or knee, by bone index.</summary>
    private readonly Limb?[] _limbs;

    /// <summary>
    /// A limb is one continuous strip bent along a curve. Cutting it in two at the joint would open a gap
    /// there, which looks like a broken bone on a sprite this small.
    /// </summary>
    private sealed class Limb
    {
        private const float Spacing = 0.5f;
        /// <summary>Half length of the curved section around the joint, in pixels.</summary>
        private const float Softness = 1.6f;

        private Vector2 _start;
        private Vector2 _axis;
        private float _joint;
        private Vector2[] _curve = Array.Empty<Vector2>();
        private float _upper;
        private float _bend;

        /// <summary>Finds the line down the middle of the limb as it is really drawn on this species.</summary>
        public static Limb? Measure(bool[] mask, int size, RagdollMesh mesh, int bone)
        {
            var low = size;
            var high = -1;
            for (var i = 0; i < mask.Length; i++)
            {
                if (!mask[i])
                    continue;

                low = Math.Min(low, i / size);
                high = Math.Max(high, i / size);
            }

            if (high - low < 3)
                return null;

            var top = Vector2.Zero;
            var bottom = Vector2.Zero;
            var tops = 0;
            var bottoms = 0;
            for (var i = 0; i < mask.Length; i++)
            {
                if (!mask[i])
                    continue;

                var pixel = new Vector2(i % size + 0.5f - size / 2f, i / size + 0.5f - size / 2f);
                if (i / size >= high - 1)
                {
                    top += pixel;
                    tops++;
                }

                if (i / size <= low + 1)
                {
                    bottom += pixel;
                    bottoms++;
                }
            }

            var limb = new Limb { _start = top / tops };
            var line = bottom / bottoms - limb._start;
            limb._axis = Vector2.Normalize(line);
            limb._joint = line.Length() * 0.5f;

            var reach = line.Length();
            for (var v = 0; v < mesh.Rest.Length; v++)
            {
                if (mesh._bone[v * Influences] == bone)
                    reach = MathF.Max(reach, Vector2.Dot(mesh.Rest[v] - limb._start, limb._axis));
            }

            limb._curve = new Vector2[(int) (reach / Spacing) + 2];
            return limb;
        }

        private float AngleAt(float along)
        {
            var t = Math.Clamp((along - _joint + Softness) / (2f * Softness), 0f, 1f);
            return _upper + _bend * t * t * (3f - 2f * t);
        }

        /// <summary>Lays the middle line out again for the current angles of both halves.</summary>
        public void Bend(Vector2 pivot, Vector2 restPivot, float upper, float lower)
        {
            _upper = upper;
            _bend = RagdollBody.Wrap(lower - upper);
            _curve[0] = pivot + RagdollBody.Rotate(_start - restPivot, upper);
            for (var i = 1; i < _curve.Length; i++)
            {
                _curve[i] = _curve[i - 1] + RagdollBody.Rotate(_axis * Spacing, AngleAt((i - 0.5f) * Spacing));
            }
        }

        public Vector2 Place(Vector2 point)
        {
            var offset = point - _start;
            var along = Vector2.Dot(offset, _axis);
            var across = offset - _axis * along;

            // Above the shoulder or hip the limb just continues straight.
            if (along <= 0)
                return _curve[0] + RagdollBody.Rotate(offset, _upper);

            var index = Math.Min((int) (along / Spacing), _curve.Length - 2);
            var middle = Vector2.Lerp(_curve[index], _curve[index + 1], along / Spacing - index);
            return middle + RagdollBody.Rotate(across, AngleAt(along));
        }
    }

    public static readonly RagdollBone[] Humanoid =
    {
        new(RagdollBody.Pelvis, RagdollBody.Neck, 4.5f, 1),
        new(RagdollBody.Neck, RagdollBody.Head, 5.5f, 2),
        new(RagdollBody.ShoulderL, RagdollBody.ElbowL, 1.8f, 3),
        new(RagdollBody.ElbowL, RagdollBody.HandL, 1.8f, 3),
        new(RagdollBody.ShoulderR, RagdollBody.ElbowR, 1.8f, 3),
        new(RagdollBody.ElbowR, RagdollBody.HandR, 1.8f, 3),
        new(RagdollBody.HipL, RagdollBody.KneeL, 2.2f, 0),
        new(RagdollBody.KneeL, RagdollBody.FootL, 2.2f, 0),
        new(RagdollBody.HipR, RagdollBody.KneeR, 2.2f, 0),
        new(RagdollBody.KneeR, RagdollBody.FootR, 2.2f, 0),
    };

    /// <summary>Order of the masks passed to <see cref="FromParts"/>.</summary>
    public const int Torso = 0, Head = 1, FirstArm = 2, FirstLeg = 4, PartCount = 6;

    public static RagdollBone[] Chain(int segments)
    {
        var bones = new RagdollBone[segments];
        for (var i = 0; i < segments; i++)
        {
            bones[i] = new RagdollBone(i, i + 1, 2.5f, i);
        }

        return bones;
    }

    /// <param name="size">Side of the square captured image in pixels, centred on the sprite.</param>
    /// <param name="cell">Grid cell size in pixels.</param>
    public RagdollMesh(Vector2[] points, RagdollBone[] bones, int size, int cell)
    {
        _bones = bones;
        _limbs = new Limb?[bones.Length];
        var side = size / cell + 1;
        Rest = new Vector2[side * side];
        Deformed = new Vector2[Rest.Length];
        _bone = new int[Rest.Length * Influences];
        _weight = new float[Rest.Length * Influences];
        _angle = new float[bones.Length];
        var order = new int[Rest.Length];
        var score = new float[bones.Length];

        for (var v = 0; v < Rest.Length; v++)
        {
            Rest[v] = new Vector2(v % side * cell - size / 2f, v / side * cell - size / 2f);

            for (var b = 0; b < bones.Length; b++)
            {
                // Distance to the bone's "flesh", sharpened so limbs stay distinct.
                var distance = MathF.Max(0.35f,
                    Distance(Rest[v], points[bones[b].A], points[bones[b].B]) - bones[b].Radius + 1f);
                score[b] = 1f / MathF.Pow(distance, 5f);
            }

            var total = 0f;
            for (var k = 0; k < Influences; k++)
            {
                var best = 0;
                for (var b = 1; b < bones.Length; b++)
                {
                    if (score[b] > score[best])
                        best = b;
                }

                _bone[v * Influences + k] = best;
                _weight[v * Influences + k] = MathF.Max(score[best], 0f);
                total += _weight[v * Influences + k];
                score[best] = -1f;
            }

            for (var k = 0; k < Influences; k++)
            {
                _weight[v * Influences + k] /= total;
            }

            order[v] = bones[_bone[v * Influences]].Order;
        }

        // Triangles are emitted back to front: legs, torso, head, arms.
        var cells = side - 1;
        Indices = new ushort[cells * cells * 6];
        var maxOrder = 0;
        foreach (var bone in bones)
        {
            maxOrder = Math.Max(maxOrder, bone.Order);
        }

        var n = 0;
        for (var layer = 0; layer <= maxOrder; layer++)
        {
            for (var y = 0; y < cells; y++)
            {
                for (var x = 0; x < cells; x++)
                {
                    var i = y * side + x;
                    if (Math.Max(order[i], Math.Max(order[i + 1], Math.Max(order[i + side], order[i + side + 1]))) != layer)
                        continue;

                    Indices[n++] = (ushort) i;
                    Indices[n++] = (ushort) (i + 1);
                    Indices[n++] = (ushort) (i + side + 1);
                    Indices[n++] = (ushort) i;
                    Indices[n++] = (ushort) (i + side + 1);
                    Indices[n++] = (ushort) (i + side);
                }
            }
        }
    }

    private RagdollMesh(Vector2[] rest, int[] bone, ushort[] indices, RagdollBone[] bones)
    {
        _bones = bones;
        _angle = new float[bones.Length];
        _limbs = new Limb?[bones.Length];
        _snap = MathF.Tau / 144f;
        Rest = rest;
        Deformed = new Vector2[rest.Length];
        Indices = indices;
        _bone = new int[rest.Length * Influences];
        _weight = new float[rest.Length * Influences];
        for (var v = 0; v < rest.Length; v++)
        {
            _bone[v * Influences] = bone[v];
            _weight[v * Influences] = 1f;
        }
    }

    /// <summary>
    /// Cuts the image into rigid head, torso, arms and legs. Every pixel goes to the part whose body mask is
    /// nearest, so sleeves, boots, hair and held items follow the limb they are on. Nothing is stretched.
    /// </summary>
    /// <param name="masks">Row-major <paramref name="size"/> x size masks, row 0 at the bottom.</param>
    public static RagdollMesh? FromParts(bool[][] masks, Vector2[] points, int size)
    {
        // Later parts are on top, both for labelling overlaps and for drawing.
        var half = size / 2f;
        var order = new[] { FirstLeg, FirstLeg + 1, Torso, FirstArm, FirstArm + 1, Head };
        var label = new int[size * size];
        Array.Fill(label, -1);
        var queue = new Queue<int>();

        foreach (var part in order)
        {
            for (var i = 0; i < label.Length; i++)
            {
                if (masks[part][i])
                    label[i] = part;
            }
        }

        for (var i = 0; i < label.Length; i++)
        {
            if (label[i] >= 0)
                queue.Enqueue(i);
        }

        if (queue.Count == 0)
            return null;

        while (queue.TryDequeue(out var i))
        {
            var x = i % size;
            var y = i / size;
            Spread(x - 1, y, label[i]);
            Spread(x + 1, y, label[i]);
            Spread(x, y - 1, label[i]);
            Spread(x, y + 1, label[i]);
        }

        // Parts are assigned to the skeleton's left or right by where they are on screen, not by name.
        var bones = new RagdollBone[PartCount];
        bones[Torso] = new(RagdollBody.Pelvis, RagdollBody.Neck, 0, 0);
        bones[Head] = new(RagdollBody.Neck, RagdollBody.Head, 0, 0);
        Pair(FirstArm, new(RagdollBody.ShoulderL, RagdollBody.HandL, 0, 0), new(RagdollBody.ShoulderR, RagdollBody.HandR, 0, 0));
        Pair(FirstLeg, new(RagdollBody.HipL, RagdollBody.FootL, 0, 0), new(RagdollBody.HipR, RagdollBody.FootR, 0, 0));

        var rest = new List<Vector2>();
        var bone = new List<int>();
        var indices = new List<ushort>();
        foreach (var part in order)
        {
            var joint = points[bones[part].A];
            var torsoJoint = part == Torso;

            for (var y = 0; y < size; y++)
            {
                var start = -1;
                for (var x = 0; x <= size; x++)
                {
                    var inside = x < size && Belongs(x, y, part, joint, torsoJoint);
                    if (inside && start < 0)
                        start = x;

                    var full = part >= FirstArm && start >= 0 && x - start >= 2;
                    if (inside && !full || start < 0)
                        continue;

                    // One quad per horizontal run of pixels.
                    var n = (ushort) rest.Count;
                    rest.Add(new Vector2(start - half, y - half));
                    rest.Add(new Vector2(x - half, y - half));
                    rest.Add(new Vector2(x - half, y + 1 - half));
                    rest.Add(new Vector2(start - half, y + 1 - half));
                    for (var k = 0; k < 4; k++)
                    {
                        bone.Add(part);
                    }

                    indices.AddRange(new[] { n, (ushort) (n + 1), (ushort) (n + 2), n, (ushort) (n + 2), (ushort) (n + 3) });
                    start = inside ? x : -1;
                }
            }
        }

        var mesh = new RagdollMesh(rest.ToArray(), bone.ToArray(), indices.ToArray(), bones);
        for (var part = FirstArm; part < PartCount; part++)
        {
            mesh._limbs[part] = Limb.Measure(masks[part], size, mesh, part);
        }

        return mesh;

        void Spread(int x, int y, int part)
        {
            if (x < 0 || y < 0 || x >= size || y >= size || label[y * size + x] >= 0)
                return;

            label[y * size + x] = part;
            queue.Enqueue(y * size + x);
        }

        void Pair(int first, RagdollBone left, RagdollBone right)
        {
            var swap = CentreX(first) > CentreX(first + 1);
            bones[first] = swap ? right : left;
            bones[first + 1] = swap ? left : right;
        }

        float CentreX(int part)
        {
            var sum = 0f;
            var count = 0;
            for (var i = 0; i < label.Length; i++)
            {
                if (!masks[part][i])
                    continue;

                sum += i % size;
                count++;
            }

            return count > 0 ? sum / count : half;
        }

        // A one pixel overlap around shoulders, hips and neck hides the seam while a joint is turning.
        bool Belongs(int x, int y, int part, Vector2 joint, bool torso)
        {
            var own = label[y * size + x];
            if (own == part)
                return true;

            var pixel = new Vector2(x + 0.5f - half, y + 0.5f - half);
            if (torso || own != Torso || Vector2.Distance(pixel, joint) > 2.5f)
                return false;

            return x > 0 && label[y * size + x - 1] == part
                   || x < size - 1 && label[y * size + x + 1] == part
                   || y > 0 && label[(y - 1) * size + x] == part
                   || y < size - 1 && label[(y + 1) * size + x] == part;
        }
    }

    public void Deform(Vector2[] rest, Vector2[] current)
    {
        for (var b = 0; b < _bones.Length; b++)
        {
            var from = rest[_bones[b].B] - rest[_bones[b].A];
            var to = current[_bones[b].B] - current[_bones[b].A];
            var angle = MathF.Atan2(to.Y, to.X) - MathF.Atan2(from.Y, from.X);
            _angle[b] = _snap > 0 ? MathF.Round(angle / _snap) * _snap : angle;

            if (_limbs[b] is not { } limb)
                continue;

            // Shoulder or hip, then elbow or knee, then hand or foot: neighbouring points of the skeleton.
            var a = _bones[b].A;
            limb.Bend(current[a], rest[a], Turned(a), Turned(a + 1));

            float Turned(int from)
            {
                var before = rest[from + 1] - rest[from];
                var after = current[from + 1] - current[from];
                var turn = RagdollBody.Wrap(MathF.Atan2(after.Y, after.X) - MathF.Atan2(before.Y, before.X));
                return MathF.Round(turn / _snap) * _snap;
            }
        }

        for (var v = 0; v < Rest.Length; v++)
        {
            if (_limbs[_bone[v * Influences]] is { } bent)
            {
                Deformed[v] = bent.Place(Rest[v]);
                continue;
            }

            var result = Vector2.Zero;
            for (var k = 0; k < Influences; k++)
            {
                var weight = _weight[v * Influences + k];
                if (weight < 0.001f)
                {
                    result += Rest[v] * weight;
                    continue;
                }

                var b = _bone[v * Influences + k];
                var a = _bones[b].A;
                result += (current[a] + RagdollBody.Rotate(Rest[v] - rest[a], _angle[b])) * weight;
            }

            Deformed[v] = result;
        }
    }

    private static float Distance(Vector2 p, Vector2 a, Vector2 b)
    {
        var ab = b - a;
        var length = ab.LengthSquared();
        var t = length > 0.0001f ? Math.Clamp(Vector2.Dot(p - a, ab) / length, 0f, 1f) : 0f;
        return Vector2.Distance(p, a + ab * t);
    }
}
