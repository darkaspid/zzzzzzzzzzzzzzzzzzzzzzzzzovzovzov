// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Numerics;

namespace Content.Goobstation.Client.Ragdoll;

/// <summary>Segmented tail hanging off the pelvis. Its shape is measured from the actual tail sprite.</summary>
public sealed class RagdollTail
{
    public const int Segments = 6;

    public readonly Vector2[] Rest = new Vector2[Segments + 1];
    public readonly Vector2[] Pos = new Vector2[Segments + 1];
    private readonly Vector2[] _prev = new Vector2[Segments + 1];
    private float _accumulator;
    /// <summary>Which way the limp tail curls, fixed when the chain is built.</summary>
    private float _curl;

    private RagdollTail()
    {
    }

    /// <summary>
    /// Builds a centre line from the opaque pixels of the tail: pixels are grouped by distance from the root
    /// and each group's centroid becomes a chain point. Handles curled, fluffy and thin tails alike.
    /// </summary>
    public static RagdollTail? FromPixels(IReadOnlyList<Vector2> pixels, RagdollBody body)
    {
        if (pixels.Count < 6)
            return null;

        // The root is the tail pixel nearest to the pelvis.
        var hip = body.Rest[RagdollBody.Pelvis];
        var root = pixels[0];
        foreach (var pixel in pixels)
        {
            if (Vector2.DistanceSquared(pixel, hip) < Vector2.DistanceSquared(root, hip))
                root = pixel;
        }

        var reach = 0f;
        foreach (var pixel in pixels)
        {
            reach = MathF.Max(reach, Vector2.Distance(pixel, root));
        }

        if (reach < 3f)
            return null;

        var sum = new Vector2[Segments];
        var count = new int[Segments];
        foreach (var pixel in pixels)
        {
            var bin = Math.Min(Segments - 1, (int) (Vector2.Distance(pixel, root) / reach * Segments));
            sum[bin] += pixel;
            count[bin]++;
        }

        var tail = new RagdollTail { _curl = MathF.Sin(body.LieAngle * 7.3f) * 0.34f };
        tail.Rest[0] = root;
        for (var i = 0; i < Segments; i++)
        {
            tail.Rest[i + 1] = count[i] > 0
                ? sum[i] / count[i]
                : tail.Rest[i] + new Vector2(0, -reach / Segments);
        }

        for (var i = 0; i <= Segments; i++)
        {
            tail.Pos[i] = tail._prev[i] = tail.Anchor(body, tail.Rest[i]);
        }

        return tail;
    }

    private static float TorsoAngle(RagdollBody body)
    {
        var now = body.Pos[RagdollBody.Neck] - body.Pos[RagdollBody.Pelvis];
        var rest = body.Rest[RagdollBody.Neck] - body.Rest[RagdollBody.Pelvis];
        return RagdollBody.Wrap(MathF.Atan2(now.Y, now.X) - MathF.Atan2(rest.Y, rest.X));
    }

    private Vector2 Anchor(RagdollBody body, Vector2 restPoint)
    {
        return body.Pos[RagdollBody.Pelvis] +
               RagdollBody.Rotate(restPoint - body.Rest[RagdollBody.Pelvis], TorsoAngle(body));
    }

    public void Drag(Vector2 delta)
    {
        for (var i = 1; i <= Segments; i++)
        {
            Pos[i] -= delta * 0.6f;
            _prev[i] -= delta * 0.4f;
        }
    }

    public void Update(RagdollBody body, float frameTime)
    {
        const float step = 1f / 90f;
        _accumulator = MathF.Min(_accumulator + frameTime, step * 8);
        var torso = TorsoAngle(body);

        while (_accumulator >= step)
        {
            _accumulator -= step;
            Pos[0] = Anchor(body, Rest[0]);

            var stiffness = body.Condition switch
            {
                RagdollCondition.Stunned => 0.10f,
                RagdollCondition.Critical => 0.025f,
                _ => 0.004f,
            };

            for (var i = 1; i <= Segments; i++)
            {
                var velocity = (Pos[i] - _prev[i]) * (body.Weightless ? 0.99f : 0.92f);
                _prev[i] = Pos[i];
                // Gravity only while falling: a tail on the floor or in space does not hang down.
                var gravity = !body.Weightless && body.Time < 0.65f ? 110f : 0f;
                Pos[i] += velocity + new Vector2(0, -gravity * step * step);

                // A living tail lashes (stun) or sways weakly (critical). The tip moves the most.
                var wave = body.Condition switch
                {
                    RagdollCondition.Stunned => MathF.Sin(body.Time * 18f - i * 0.9f) * 0.035f,
                    RagdollCondition.Critical => MathF.Sin(body.Time * 1.7f - i * 0.6f) * 0.012f,
                    _ => 0f,
                };
                var side = Pos[i] - Pos[i - 1];
                if (side.LengthSquared() > 0.001f)
                    Pos[i] += Vector2.Normalize(new Vector2(-side.Y, side.X)) * wave * i / Segments * 2f;
            }

            // Rotation of the previous segment relative to its rest pose. The root follows the torso.
            var parent = torso;
            for (var i = 1; i <= Segments; i++)
            {
                var restSegment = Rest[i] - Rest[i - 1];
                var length = restSegment.Length();
                if (length < 0.01f)
                    continue;

                var sway = body.Weightless ? MathF.Sin(body.Time * 1.1f - i * 0.7f) * 0.25f : 0f;
                var ideal = Pos[i - 1] + RagdollBody.Rotate(restSegment, torso + (_curl + sway) * i);
                Pos[i] = Vector2.Lerp(Pos[i], ideal, stiffness);

                var delta = Pos[i] - Pos[i - 1];
                var turn = RagdollBody.Wrap(MathF.Atan2(delta.Y, delta.X) - MathF.Atan2(restSegment.Y, restSegment.X));
                // A tail is a spine: every vertebra bends only a little, so it curves instead of crumpling.
                var limit = i == 1 ? 1.1f : 0.38f;
                parent += Math.Clamp(RagdollBody.Wrap(turn - parent), -limit, limit);
                Pos[i] = Pos[i - 1] + RagdollBody.Rotate(restSegment, parent);
            }
        }
    }
}
