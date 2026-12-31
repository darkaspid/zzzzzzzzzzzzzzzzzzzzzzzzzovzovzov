// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Shared.Explosion.Components;
using JetBrains.Annotations;
using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Client.Explosion;

[UsedImplicitly]
public sealed partial class ExplosionOverlay : Overlay
{
    private static readonly ProtoId<ShaderPrototype> RealisticTileShader = "ExplosionTileRealistic";
    private static readonly ProtoId<ShaderPrototype> GlowTileShader = "ExplosionTileGlow";
    private static readonly ProtoId<ShaderPrototype> UnshadedShader = "unshaded";

    [Dependency] private readonly IRobustRandom _robustRandom = default!;
    [Dependency] private readonly IEntityManager _entMan = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    private readonly SharedTransformSystem _transformSystem;
    private readonly SharedAppearanceSystem _appearance;

    public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowFOV;

    private readonly ShaderPrototype? _realisticProto;
    private readonly ShaderPrototype? _glowProto;
    private readonly ShaderInstance _fallbackShader;

    private readonly List<ShaderInstance> _realisticPool = new(8);
    private readonly List<ShaderInstance> _glowPool = new(4);

    public ExplosionOverlay(SharedAppearanceSystem appearanceSystem)
    {
        IoCManager.InjectDependencies(this);

        _proto.TryIndex(RealisticTileShader, out _realisticProto);
        _proto.TryIndex(GlowTileShader, out _glowProto);
        _fallbackShader = _proto.Index(UnshadedShader).Instance();

        _transformSystem = _entMan.System<SharedTransformSystem>();
        _appearance = appearanceSystem;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        var drawHandle = args.WorldHandle;
        var xforms = _entMan.GetEntityQuery<TransformComponent>();
        var query = _entMan.EntityQueryEnumerator<ExplosionVisualsComponent, ExplosionVisualsTexturesComponent>();
        var now = _timing.CurTime;

        var realisticIdx = 0;
        var glowIdx = 0;

        while (query.MoveNext(out var uid, out var visuals, out var textures))
        {
            if (visuals.Epicenter.MapId != args.MapId)
                continue;

            if (!_appearance.TryGetData(uid, ExplosionAppearanceData.Progress, out int index))
                continue;

            if (visuals.Intensity.Count == 0)
                continue;

            index = Math.Min(index, visuals.Intensity.Count - 1);

            if (_realisticProto != null)
            {
                var elapsed = (float) Math.Max(0.0, (now - textures.StartTime).TotalSeconds);
                DrawExplosionRealistic(
                    drawHandle,
                    args.WorldBounds,
                    visuals,
                    index,
                    xforms,
                    textures,
                    elapsed,
                    ref realisticIdx,
                    ref glowIdx);
            }
            else
            {
                drawHandle.UseShader(_fallbackShader);
                DrawExplosionFallback(drawHandle, args.WorldBounds, visuals, index, xforms, textures);
            }
        }

        drawHandle.SetTransform(Matrix3x2.Identity);
        drawHandle.UseShader(null);
    }

    private ShaderInstance RentRealistic(ref int idx)
    {
        if (idx >= _realisticPool.Count)
            _realisticPool.Add(_realisticProto!.InstanceUnique());
        return _realisticPool[idx++];
    }

    private ShaderInstance RentGlow(ref int idx)
    {
        if (idx >= _glowPool.Count)
            _glowPool.Add(_glowProto!.InstanceUnique());
        return _glowPool[idx++];
    }

    private void DrawExplosionRealistic(
        DrawingHandleWorld drawHandle,
        Box2Rotated worldBounds,
        ExplosionVisualsComponent visuals,
        int index,
        EntityQuery<TransformComponent> xforms,
        ExplosionVisualsTexturesComponent textures,
        float elapsed,
        ref int realisticIdx,
        ref int glowIdx)
    {
        var tint = textures.FireColor ?? Color.White;
        var isCustomTint = textures.FireColor is { } fc &&
                           (fc.B > fc.R + 0.15f || (fc.G > fc.R + 0.15f && fc.G > 0.4f));

        var maxRings = Math.Max(visuals.Intensity.Count, 1);
        var lifeFade = Math.Clamp(1f - MathF.Max(0f, elapsed - 0.85f) * 0.34f, 0.25f, 1f);
        var progressRatio = (float) (index + 1) / maxRings;
        var baseHeat = Math.Clamp(0.55f + (1f - progressRatio) * 0.45f - elapsed * 0.16f, 0.18f, 1f);

        // 4 слоя:
        // 0 = плотный чёрный клубящийся дым
        // 1 = кипящее багрово-оранжевое пламя
        // 2 = ослепительная бело-жёлтая плазма передового фронта и ядра
        // 3 = мягкий аддитивный glow/bloom вокруг огня
        for (var pass = 0; pass < 4; pass++)
        {
            if (pass == 3 && _glowProto == null)
                continue;

            float cloudScale;
            if (pass < 3)
            {
                var shader = RentRealistic(ref realisticIdx);
                cloudScale = pass == 0 ? 2.45f : (pass == 1 ? 2.15f : 1.95f);

                shader.SetParameter("layerMode", (float) pass);
                shader.SetParameter("cloudScale", cloudScale);
                shader.SetParameter("elapsed", elapsed);
                shader.SetParameter("lifeAlpha", pass == 0 ? lifeFade * 0.95f : lifeFade);
                shader.SetParameter("heatBoost", pass == 2 ? Math.Clamp(baseHeat + 0.28f, 0.4f, 1f) : baseHeat);
                shader.SetParameter("seed", textures.Seed);
                shader.SetParameter("customTint", new Vector3(tint.R, tint.G, tint.B));
                shader.SetParameter("useCustomTint", isCustomTint ? 0.82f : 0f);
                drawHandle.UseShader(shader);
            }
            else
            {
                var glowShader = RentGlow(ref glowIdx);
                cloudScale = 3.1f;

                var glowCol = isCustomTint
                    ? new Vector3(tint.R, tint.G, tint.B)
                    : new Vector3(1.0f, 0.56f, 0.14f);

                glowShader.SetParameter("cloudScale", cloudScale);
                glowShader.SetParameter("elapsed", elapsed);
                glowShader.SetParameter("glowIntensity", Math.Clamp(0.24f * lifeFade * (0.5f + baseHeat * 0.7f), 0.04f, 0.34f));
                glowShader.SetParameter("seed", textures.Seed);
                glowShader.SetParameter("glowColor", glowCol);
                drawHandle.UseShader(glowShader);
            }

            foreach (var (gridId, tiles) in visuals.Tiles)
            {
                if (!_entMan.TryGetComponent(gridId, out MapGridComponent? grid))
                    continue;

                var xform = xforms.GetComponent(gridId);
                var (_, _, worldMatrix, invWorldMatrix) = _transformSystem.GetWorldPositionRotationMatrixWithInv(xform, xforms);

                var gridBounds = invWorldMatrix.TransformBox(worldBounds).Enlarged(grid.TileSize * 3.2f);
                drawHandle.SetTransform(worldMatrix);

                DrawTilesPass(drawHandle, gridBounds, index, tiles, visuals, grid.TileSize, textures, pass, cloudScale);
            }

            if (visuals.SpaceTiles == null)
                continue;

            Matrix3x2.Invert(visuals.SpaceMatrix, out var invSpace);
            var spaceBounds = invSpace.TransformBox(worldBounds).Enlarged(3.2f);
            drawHandle.SetTransform(visuals.SpaceMatrix);

            DrawTilesPass(drawHandle, spaceBounds, index, visuals.SpaceTiles, visuals, visuals.SpaceTileSize, textures, pass, cloudScale);
        }
    }

    private static void DrawTilesPass(
        DrawingHandleWorld drawHandle,
        Box2 gridBounds,
        int index,
        Dictionary<int, List<Vector2i>> tileSets,
        ExplosionVisualsComponent visuals,
        ushort tileSize,
        ExplosionVisualsTexturesComponent textures,
        int pass,
        float cloudScale)
    {
        var maxIntensity = MathF.Max(textures.IntensityPerState * Math.Max(textures.FireFrames.Count, 3), 1f);
        var maxRings = Math.Max(visuals.Intensity.Count, 1);

        var whiteTex = Texture.White;
        var tw = (float) whiteTex.Width;
        var th = (float) whiteTex.Height;
        var quadSize = new Vector2(tileSize * cloudScale, tileSize * cloudScale);

        for (var j = 0; j <= index; j++)
        {
            if (!tileSets.TryGetValue(j, out var tiles) || tiles.Count == 0)
                continue;

            var stepsBehindFront = index - j;
            var intensityNorm = Math.Clamp(visuals.Intensity[j] / maxIntensity, 0.08f, 1f);

            // Распределение слоёв по волне:
            // - Дым (pass 0): покрывает всю зону взрыва.
            // - Огонь (pass 1): вся горячая зона и тыл.
            // - Белая плазма (pass 2): передовой фронт волны (первые 4 кольца) + сверхгорячее ядро.
            // - Аддитивное сияние (pass 3): передовой фронт и горячие участки (разрежено для красивого bloom без засвета).
            if (pass == 1 && stepsBehindFront > 10 && intensityNorm < 0.35f)
                continue;

            if (pass == 2 && stepsBehindFront > 4 && intensityNorm < 0.62f)
                continue;

            if (pass == 3 && stepsBehindFront > 6 && intensityNorm < 0.50f)
                continue;

            var stride = 1;
            if (pass == 3)
                stride = maxRings > 14 ? 3 : 2;
            else if (maxRings > 18 && stepsBehindFront > 6 && pass == 0)
                stride = 2;

            for (var i = 0; i < tiles.Count; i += stride)
            {
                var tile = tiles[i];
                var centre = (tile + Vector2Helpers.Half) * tileSize;

                if (!gridBounds.Contains(centre))
                    continue;

                // Кодируем координаты тайла (0..63) в UV для бесшовного мирового FBM в сетке 32px/тайл
                var sx = (float) (tile.X & 63);
                var sy = (float) (tile.Y & 63);
                var subRegion = new UIBox2(
                    (sx + 0.02f) * tw,
                    (sy + 0.02f) * th,
                    (sx + 0.98f) * tw,
                    (sy + 0.98f) * th);

                var box = Box2.CenteredAround(centre, quadSize);
                drawHandle.DrawTextureRectRegion(whiteTex, box, Color.White, subRegion);
            }
        }
    }

    private void DrawExplosionFallback(
        DrawingHandleWorld drawHandle,
        Box2Rotated worldBounds,
        ExplosionVisualsComponent visuals,
        int index,
        EntityQuery<TransformComponent> xforms,
        ExplosionVisualsTexturesComponent textures)
    {
        if (textures.FireFrames.Count == 0)
            return;

        foreach (var (gridId, tiles) in visuals.Tiles)
        {
            if (!_entMan.TryGetComponent(gridId, out MapGridComponent? grid))
                continue;

            var xform = xforms.GetComponent(gridId);
            var (_, _, worldMatrix, invWorldMatrix) = _transformSystem.GetWorldPositionRotationMatrixWithInv(xform, xforms);

            var gridBounds = invWorldMatrix.TransformBox(worldBounds).Enlarged(grid.TileSize * 2);
            drawHandle.SetTransform(worldMatrix);

            DrawTilesFallback(drawHandle, gridBounds, index, tiles, visuals, grid.TileSize, textures);
        }

        if (visuals.SpaceTiles == null)
            return;

        Matrix3x2.Invert(visuals.SpaceMatrix, out var invSpace);
        var spaceBounds = invSpace.TransformBox(worldBounds).Enlarged(2);
        drawHandle.SetTransform(visuals.SpaceMatrix);

        DrawTilesFallback(drawHandle, spaceBounds, index, visuals.SpaceTiles, visuals, visuals.SpaceTileSize, textures);
    }

    private void DrawTilesFallback(
        DrawingHandleWorld drawHandle,
        Box2 gridBounds,
        int index,
        Dictionary<int, List<Vector2i>> tileSets,
        ExplosionVisualsComponent visuals,
        ushort tileSize,
        ExplosionVisualsTexturesComponent textures)
    {
        for (var j = 0; j <= index; j++)
        {
            if (!tileSets.TryGetValue(j, out var tiles))
                continue;

            var frameIndex = (int) Math.Min(visuals.Intensity[j] / textures.IntensityPerState, textures.FireFrames.Count - 1);
            var frames = textures.FireFrames[frameIndex];

            foreach (var tile in tiles)
            {
                var centre = (tile + Vector2Helpers.Half) * tileSize;

                if (!gridBounds.Contains(centre))
                    continue;

                var texture = _robustRandom.Pick(frames);
                drawHandle.DrawTextureRect(texture, Box2.CenteredAround(centre, new Vector2(tileSize, tileSize)), textures.FireColor);
            }
        }
    }
}