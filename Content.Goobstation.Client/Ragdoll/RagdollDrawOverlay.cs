// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections.Generic;
using System.Numerics;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Enums;

namespace Content.Goobstation.Client.Ragdoll;

/// <summary>Draws the deformed, lit ragdolls into the world, plus their shadows and dust.</summary>
public sealed partial class RagdollDrawOverlay : Overlay
{
    private const float Metre = EyeManager.PixelsPerMeter;

    private readonly IEntityManager _entities;
    private readonly RagdollSystem _ragdoll;
    private readonly SharedTransformSystem _transform;

    private readonly List<(float Height, ActiveRagdollComponent Ragdoll, Vector2 Position)> _queue = new();
    private readonly Vector2[] _shadow = new Vector2[18];
    private DrawVertexUV2DColor[] _vertices = Array.Empty<DrawVertexUV2DColor>();

    public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowFOV;

    public RagdollDrawOverlay(IEntityManager entities, RagdollSystem ragdoll)
    {
        _entities = entities;
        _ragdoll = ragdoll;
        _transform = entities.System<SharedTransformSystem>();
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        var handle = args.WorldHandle;
        var eyeRotation = args.Viewport.Eye?.Rotation ?? Angle.Zero;
        var bounds = args.WorldAABB.Enlarged(2f);

        _queue.Clear();
        var query = _entities.AllEntityQueryEnumerator<ActiveRagdollComponent, SpriteComponent, TransformComponent>();
        while (query.MoveNext(out _, out var ragdoll, out var sprite, out var xform))
        {
            if (!ragdoll.Captured || xform.MapID != args.MapId || !sprite.Visible || sprite.ContainerOccluded)
                continue;

            var position = _transform.GetWorldPosition(xform);
            if (bounds.Contains(position))
                _queue.Add((eyeRotation.RotateVec(position).Y, ragdoll, position));
        }

        // Lower on screen is drawn on top.
        _queue.Sort(static (a, b) => b.Height.CompareTo(a.Height));

        foreach (var (_, ragdoll, position) in _queue)
        {
            // Ragdoll space is screen aligned.
            handle.SetTransform(Matrix3Helpers.CreateTransform(position, -eyeRotation));

            if (_ragdoll.Effects && ragdoll.Recovery <= 0)
                DrawShadow(handle, ragdoll.Body);

            var tail = ragdoll.TailMesh;
            if (tail != null)
                DrawMesh(handle, tail, ragdoll.TailBackTarget!.Texture);

            DrawMesh(handle, ragdoll.Mesh, ragdoll.BodyTarget!.Texture);

            if (tail != null)
                DrawMesh(handle, tail, ragdoll.TailFrontTarget!.Texture);
        }

        handle.SetTransform(Matrix3x2.Identity);

        foreach (var puff in _ragdoll.Puffs)
        {
            if (!_entities.TryGetComponent(puff.Parent, out TransformComponent? parent) || parent.MapID != args.MapId)
                continue;

            var position = Vector2.Transform(puff.Position, _transform.GetWorldMatrix(parent));
            var life = puff.Age / 0.6f;
            handle.DrawCircle(position, puff.Size * (1f + life * 1.5f), new Color(0.62f, 0.58f, 0.52f, 0.35f * (1f - life)));
        }
    }

    private void DrawShadow(DrawingHandleWorld handle, RagdollBody body)
    {
        // Nothing to cast a contact shadow on in space, and none before the body is down.
        if (body.Weightless || body.Time < 0.45f)
            return;

        var head = body.Pos[RagdollBody.Head];
        var feet = (body.Pos[RagdollBody.FootL] + body.Pos[RagdollBody.FootR]) * 0.5f;
        var axis = head - feet;
        var turn = MathF.Atan2(axis.Y, axis.X);
        var radius = new Vector2(axis.Length() * 0.55f + 2f, 5f);
        var middle = (head + feet) * 0.5f - new Vector2(0, 1.5f);
        _shadow[0] = middle / Metre;
        for (var i = 1; i < _shadow.Length; i++)
        {
            var angle = (i - 1) * MathF.Tau / (_shadow.Length - 2);
            var rim = new Vector2(MathF.Cos(angle) * radius.X, MathF.Sin(angle) * radius.Y);
            _shadow[i] = (middle + RagdollBody.Rotate(rim, turn)) / Metre;
        }

        handle.DrawPrimitives(DrawPrimitiveTopology.TriangleFan, _shadow, Color.Black.WithAlpha(0.2f));
    }

    private void DrawMesh(DrawingHandleWorld handle, RagdollMesh mesh, Texture texture)
    {
        if (_vertices.Length != mesh.Rest.Length)
            _vertices = new DrawVertexUV2DColor[mesh.Rest.Length];

        const float size = RagdollCaptureOverlay.Size;
        for (var i = 0; i < mesh.Rest.Length; i++)
        {
            var uv = mesh.Rest[i] / size + new Vector2(0.5f, 0.5f);
            _vertices[i] = new DrawVertexUV2DColor(mesh.Deformed[i] / Metre, uv, Color.White);
        }

        handle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, texture, mesh.Indices, _vertices);
    }
}
