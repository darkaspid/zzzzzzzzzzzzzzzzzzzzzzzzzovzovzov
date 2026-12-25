// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections.Generic;
using System.Numerics;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Markings;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.Timing;
using Robust.Client.Utility;
using Robust.Shared.Utility;
using SixLabors.ImageSharp.PixelFormats;

namespace Content.Goobstation.Client.Ragdoll;

/// <summary>
/// Draws each ragdolled character upright into its own textures, before the world is rendered.
/// Body and tail are captured separately so the tail can move on its own chain.
/// </summary>
public sealed partial class RagdollCaptureOverlay : Overlay
{
    /// <summary>Side of the capture texture in sprite pixels.</summary>
    public const int Size = 96;

    private const float Interval = 0.1f;

    /// <summary>Body layers of each part, in <see cref="RagdollMesh.FromParts"/> order.</summary>
    private static readonly HumanoidVisualLayers[][] PartLayers =
    {
        new[] { HumanoidVisualLayers.Chest, HumanoidVisualLayers.Groin },
        new[] { HumanoidVisualLayers.Head },
        new[] { HumanoidVisualLayers.LArm, HumanoidVisualLayers.LHand },
        new[] { HumanoidVisualLayers.RArm, HumanoidVisualLayers.RHand },
        new[] { HumanoidVisualLayers.LLeg, HumanoidVisualLayers.LFoot },
        new[] { HumanoidVisualLayers.RLeg, HumanoidVisualLayers.RFoot },
    };

    private readonly IEntityManager _entities;
    private readonly RagdollSystem _ragdoll;
    private readonly SpriteSystem _sprite;
    private readonly MarkingManager _markings;
    [Dependency] private IGameTiming _timing = default!;

    private readonly HashSet<int> _tailBack = new();
    private readonly HashSet<int> _tailFront = new();
    private readonly List<int> _visible = new();
    private uint _lastFrame;

    public override OverlaySpace Space => OverlaySpace.ScreenSpaceBelowWorld;

    public RagdollCaptureOverlay(IEntityManager entities, RagdollSystem ragdoll)
    {
        IoCManager.InjectDependencies(this);
        _entities = entities;
        _ragdoll = ragdoll;
        _sprite = entities.System<SpriteSystem>();
        _markings = IoCManager.Resolve<MarkingManager>();
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        var newFrame = _lastFrame != _timing.CurFrame;
        _lastFrame = _timing.CurFrame;
        var handle = args.ScreenHandle;

        var query = _entities.AllEntityQueryEnumerator<ActiveRagdollComponent, SpriteComponent>();
        while (query.MoveNext(out var uid, out var ragdoll, out var sprite))
        {
            // Other systems (hover outline) may wipe post-shaders, so re-apply right before the world pass.
            _ragdoll.Hide((uid, sprite));

            // Keep the click mask lying the same way as the ragdoll.
            if (ragdoll.Recovery <= 0 && MathF.Abs((float) sprite.Rotation.Theta) > 0.01f)
                _sprite.SetRotation((uid, sprite), new Angle(ragdoll.Body.Angle));

            if (newFrame)
                ragdoll.CaptureTimer -= (float) _timing.FrameTime.TotalSeconds;

            if (ragdoll.Captured && ragdoll.CaptureTimer > 0)
                continue;

            ragdoll.CaptureTimer = Interval;
            Capture(handle, (uid, sprite), ragdoll);
        }
    }

    private void Capture(DrawingHandleScreen handle, Entity<SpriteComponent> entity, ActiveRagdollComponent ragdoll)
    {
        _ragdoll.EnsureTargets(ragdoll);
        FindTailLayers(entity);

        var sprite = entity.Comp;
        var rotation = sprite.Rotation;
        var offset = sprite.Offset;
        _sprite.SetRotation(entity.AsNullable(), Angle.Zero);
        _sprite.SetOffset(entity.AsNullable(), Vector2.Zero);

        _visible.Clear();
        var index = 0;
        foreach (var layer in sprite.AllLayers)
        {
            if (layer.Visible)
                _visible.Add(index);
            index++;
        }

        var hasTail = _tailBack.Count + _tailFront.Count > 0;
        if (hasTail && !ragdoll.TailProbed)
            Probe(handle, entity, ragdoll);

        if (!ragdoll.PartsProbed)
            ProbeParts(handle, entity, ragdoll);

        // Until the tail shape is known it stays part of the body.
        var split = hasTail && ragdoll.Tail != null;
        Render(handle, entity, ragdoll, ragdoll.BodyTarget!, i => !split || !_tailBack.Contains(i) && !_tailFront.Contains(i));

        if (split)
        {
            Render(handle, entity, ragdoll, ragdoll.TailBackTarget!, _tailBack.Contains);
            Render(handle, entity, ragdoll, ragdoll.TailFrontTarget!, _tailFront.Contains);
        }

        _sprite.SetRotation(entity.AsNullable(), rotation);
        _sprite.SetOffset(entity.AsNullable(), offset);
        ragdoll.Captured = true;
    }

    private void Render(DrawingHandleScreen handle,
        Entity<SpriteComponent> entity,
        ActiveRagdollComponent ragdoll,
        IRenderTexture target,
        Predicate<int> filter)
    {
        foreach (var i in _visible)
        {
            _sprite.LayerSetVisible(entity.AsNullable(), i, filter(i));
        }

        handle.RenderInRenderTarget(target,
            () => handle.DrawEntity(entity.Owner,
                new Vector2(Size / 2f, Size / 2f),
                Vector2.One,
                Angle.Zero,
                Angle.Zero,
                ragdoll.Facing,
                entity.Comp),
            Color.Transparent);

        foreach (var i in _visible)
        {
            _sprite.LayerSetVisible(entity.AsNullable(), i, true);
        }
    }

    /// <summary>Reads the tail pixels back once, to fit the bone chain to whatever tail this species has.</summary>
    private void Probe(DrawingHandleScreen handle, Entity<SpriteComponent> entity, ActiveRagdollComponent ragdoll)
    {
        ragdoll.TailProbed = true;
        ragdoll.ProbeTarget = _ragdoll.CreateTarget("ragdoll-tail-probe");
        Render(handle, entity, ragdoll, ragdoll.ProbeTarget, i => _tailBack.Contains(i) || _tailFront.Contains(i));

        var uid = entity.Owner;
        ragdoll.ProbeTarget.CopyPixelsToMemory<Rgba32>(image =>
        {
            // Arrives a few frames later; the ragdoll may be gone or replaced by then.
            if (!_entities.TryGetComponent(uid, out ActiveRagdollComponent? current) || current != ragdoll)
                return;

            var span = image.GetPixelSpan();
            var pixels = new List<Vector2>();
            for (var y = 0; y < image.Height; y++)
            {
                for (var x = 0; x < image.Width; x++)
                {
                    if (span[y * image.Width + x].A > 100)
                        pixels.Add(new Vector2(x + 0.5f - Size / 2f, Size / 2f - y - 0.5f));
                }
            }

            ragdoll.Tail = RagdollTail.FromPixels(pixels, ragdoll.Body);
            if (ragdoll.Tail == null)
                return;

            ragdoll.TailMesh = new RagdollMesh(ragdoll.Tail.Rest, RagdollMesh.Chain(RagdollTail.Segments), Size, 2);
            ragdoll.Tail.Update(ragdoll.Body, 0.05f);
            ragdoll.TailMesh.Deform(ragdoll.Tail.Rest, ragdoll.Tail.Pos);
            ragdoll.CaptureTimer = 0;
        });
    }

    /// <summary>
    /// Draws the bare limbs side by side and reads them back once. The result cuts the dressed image into parts.
    /// </summary>
    private void ProbeParts(DrawingHandleScreen handle, Entity<SpriteComponent> entity, ActiveRagdollComponent ragdoll)
    {
        ragdoll.PartsProbed = true;
        ragdoll.PartsTarget = _ragdoll.CreateTarget("ragdoll-parts", RagdollMesh.PartCount);

        handle.RenderInRenderTarget(ragdoll.PartsTarget,
            () =>
            {
                for (var part = 0; part < RagdollMesh.PartCount; part++)
                {
                    var layers = new HashSet<int>();
                    foreach (var key in PartLayers[part])
                    {
                        if (_sprite.LayerMapTryGet(entity.AsNullable(), key, out var layer, false))
                            layers.Add(layer);
                    }

                    foreach (var i in _visible)
                    {
                        _sprite.LayerSetVisible(entity.AsNullable(), i, layers.Contains(i));
                    }

                    handle.DrawEntity(entity.Owner,
                        new Vector2(Size * part + Size / 2f, Size / 2f),
                        Vector2.One,
                        Angle.Zero,
                        Angle.Zero,
                        ragdoll.Facing,
                        entity.Comp);
                }
            },
            Color.Transparent);

        foreach (var i in _visible)
        {
            _sprite.LayerSetVisible(entity.AsNullable(), i, true);
        }

        var uid = entity.Owner;
        ragdoll.PartsTarget.CopyPixelsToMemory<Rgba32>(image =>
        {
            if (!_entities.TryGetComponent(uid, out ActiveRagdollComponent? current) || current != ragdoll)
                return;

            var span = image.GetPixelSpan();
            var masks = new bool[RagdollMesh.PartCount][];
            for (var part = 0; part < RagdollMesh.PartCount; part++)
            {
                masks[part] = new bool[Size * Size];
                for (var y = 0; y < Size; y++)
                {
                    for (var x = 0; x < Size; x++)
                    {
                        // The image starts at the top, masks start at the bottom.
                        masks[part][(Size - 1 - y) * Size + x] = span[y * image.Width + part * Size + x].A > 100;
                    }
                }
            }

            // Mobs without humanoid limb layers keep the soft mesh.
            if (RagdollMesh.FromParts(masks, ragdoll.Body.Rest, Size) is not { } mesh)
                return;

            ragdoll.Mesh = mesh;
            mesh.Deform(ragdoll.Body.Rest, ragdoll.Body.Pos);
        });
    }

    private void FindTailLayers(Entity<SpriteComponent> entity)
    {
        _tailBack.Clear();
        _tailFront.Clear();

        if (!_entities.TryGetComponent(entity.Owner, out HumanoidAppearanceComponent? humanoid)
            || !_sprite.LayerMapTryGet(entity.AsNullable(), HumanoidVisualLayers.Chest, out var chest, false))
            return;

        foreach (var list in humanoid.MarkingSet.Markings.Values)
        {
            foreach (var marking in list)
            {
                if (!_markings.TryGetMarking(marking, out var prototype)
                    || prototype.MarkingCategory != MarkingCategories.Tail && prototype.BodyPart != HumanoidVisualLayers.Tail)
                    continue;

                foreach (var specifier in prototype.Sprites)
                {
                    if (specifier is SpriteSpecifier.Rsi rsi
                        && _sprite.LayerMapTryGet(entity.AsNullable(), $"{marking.MarkingId}-{rsi.RsiState}", out var layer, false))
                    {
                        (layer < chest ? _tailBack : _tailFront).Add(layer);
                    }
                }
            }
        }
    }
}
