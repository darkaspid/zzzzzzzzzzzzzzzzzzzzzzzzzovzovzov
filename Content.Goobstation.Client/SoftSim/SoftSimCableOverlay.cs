// SPDX-FileCopyrightText: 2026 SoftSim contributors
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Numerics;
using Content.Goobstation.Common.SoftSim.Core;
using Robust.Client.Graphics;
using Robust.Shared.Enums;

namespace Content.Goobstation.Client.SoftSim;

public sealed class SoftSimCableOverlay : Overlay
{
    private readonly SoftSimCableSystem _cables;
    private readonly SharedTransformSystem _transform;
    private readonly DrawVertexUV2D[] _vertices = new DrawVertexUV2D[(CableNetwork.Segments + 1) * 2];

    // Above the floor, below every sprite, and lit like the floor.
    public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowEntities;

    public SoftSimCableOverlay(IEntityManager entities, SoftSimCableSystem cables)
    {
        _cables = cables;
        _transform = entities.System<SharedTransformSystem>();
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        var handle = args.WorldHandle;

        foreach (var net in _cables.Nets.Values)
        {
            if (_transform.GetMapId(net.Grid) != args.MapId)
                continue;

            handle.SetTransform(_transform.GetWorldMatrix(net.Grid));

            foreach (var ((x, y), tile) in net.Tiles)
            {
                if (!tile.Drawn)
                    continue;

                var center = new Vector2(x * 32 + 16, y * 32 + 16);
                foreach (var arm in net.Network.Arms(x, y))
                    DrawArm(handle, tile, arm, center);
            }
        }

        handle.SetTransform(Matrix3x2.Identity);
    }

    private void DrawArm(DrawingHandleWorld handle, SoftSimCableTile tile, CableNetwork.Node[] arm, Vector2 center)
    {
        var axis = arm[^1].Rest - arm[0].Rest;
        var vertical = MathF.Abs(axis.Y) > MathF.Abs(axis.X);
        var sign = (vertical ? axis.Y : axis.X) < 0f ? -1f : 1f;
        var texture = vertical ? tile.Vertical : tile.Horizontal;

        // Textured primitives need the atlas page and atlas UVs.
        var page = texture;
        var origin = Vector2.Zero;
        if (texture is AtlasTexture atlas)
        {
            page = atlas.SourceTexture;
            origin = new Vector2(atlas.SubRegion.Left, atlas.SubRegion.Top);
        }

        var half = (tile.Right - tile.Left) * 0.5f;

        for (var i = 0; i < arm.Length; i++)
        {
            var node = arm[i];
            var segment = i < arm.Length - 1 ? arm[i + 1].Position - node.Position : node.Position - arm[i - 1].Position;
            var tangent = segment;

            // Shared nodes use their neighbors, so both tiles build the same edge and leave no crack.
            if (node.Links.Count == 2)
            {
                tangent = node.Links[1].Position - node.Links[0].Position;
                if (Vector2.Dot(tangent, segment) < 0f)
                    tangent = -tangent;
            }

            tangent = tangent.LengthSquared() > 0.0001f ? Vector2.Normalize(tangent) : Vector2.Normalize(axis);
            tangent *= sign;
            var normal = new Vector2(-tangent.Y, tangent.X) * half;

            // Texture coordinates follow the rest shape: identical to the sprite at rest, stretched when pulled.
            var rest = node.Rest - center;
            var along = Math.Clamp(vertical ? 16f - rest.Y : 16f + rest.X, 0.05f, 31.95f);

            _vertices[i * 2] = Vertex(node.Position + normal, tile.Left);
            _vertices[i * 2 + 1] = Vertex(node.Position - normal, tile.Right);

            DrawVertexUV2D Vertex(Vector2 pixels, float across)
            {
                var point = vertical ? new Vector2(across, along) : new Vector2(along, across);
                var uv = new Vector2((origin.X + point.X) / page.Width, (page.Height - origin.Y - point.Y) / page.Height);
                return new DrawVertexUV2D(pixels / EyeManager.PixelsPerMeter, uv);
            }
        }

        handle.DrawPrimitives(DrawPrimitiveTopology.TriangleStrip, page, _vertices, tile.Color);
    }
}
