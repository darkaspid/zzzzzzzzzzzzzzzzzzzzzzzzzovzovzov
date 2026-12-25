// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Client.Graphics;
using Content.Goobstation.Common.Footprints;
using Content.Shared._Funkystation.WallStains.Components;
using Content.Shared.CCVar;
using Content.Shared.Decals;
using Content.Shared.DrawDepth;
using Content.Shared.Fluids.Components;
using Content.Shared.Tag;
using Robust.Client.ComponentTrees;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.ComponentTrees;
using Robust.Shared.Configuration;
using Robust.Shared.Graphics;
using Robust.Shared.Graphics.RSI;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Map.Enumerators;
using Robust.Shared.Physics;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.Shared.Utility;
using DrawDepth = Content.Shared.DrawDepth.DrawDepth;

namespace Content.Goobstation.Client.Graphics.Reflections;

/// <summary>
/// Prepares offscreen reflection and mask buffers once per frame per viewport for puddles and windows.
/// </summary>
/// <remarks>
/// The renderer works in screen space for placement. This keeps reflections correct under camera rotation,
/// zoom and render scaling, and makes it easy to mirror an arbitrary sprite (mob, furniture, structure, etc.)
/// without ever clipping it to a fraction of its bounds.
/// </remarks>
public sealed partial class SurfaceReflectionRenderer : IDisposable
{
    private static readonly ProtoId<ShaderPrototype> UnshadedShaderId = "unshaded";
    private static readonly ProtoId<ShaderPrototype> PuddleReflectionShaderId = "PuddleReflection";
    private static readonly ProtoId<ShaderPrototype> WindowReflectionShaderId = "WindowReflection";

    private static readonly ProtoId<TagPrototype> WindowTag = "Window";
    private static readonly ProtoId<TagPrototype> DirectionalWindowTag = "DirectionalWindow";

    // Transparent BLACK, not Color.Transparent (which is transparent white).
    // A transparent-white clear bleeds white into the RGB of filtered sprite edges and causes halos.
    private static readonly Color TransparentBlack = new(0f, 0f, 0f, 0f);

    private static readonly ResPath WallStainRsiPath = new("/Textures/Effects/crayondecals.rsi");
    private const float WallStainSplatSpread = 0.5f;
    private const int WallStainMinSplats = 1;
    private const int WallStainMaxSplats = 5;

    // Extra world distance queried around the viewport so sprites just off-screen still reflect.
    private const float QueryExpansionMeters = 4.0f;
    // Surfaces are gathered from a slightly expanded viewport to avoid popping at screen edges.
    private const float SurfaceMarginMeters = 1.2f;
    // Maximum distance between a sprite's bounds and a puddle/window for it to be reflected.
    private const float PuddleProximityMeters = 2.6f;
    private const float WindowProximityMeters = 1.2f;

    // Artistic vertical squash of puddle reflections.
    private const float PuddleReflectYScale = 0.86f;

    // Window reflections fit the whole sprite into the real glass area, then slide it within the
    // remaining slack. Casters therefore follow their own position without ever being cut in half.
    private const float WindowPaneFill = 0.80f;
    // The directional glass strip is only ~7 px deep, so it uses all of that width.
    private const float DirectionalWindowPaneFill = 0.98f;
    // Standard window sprites have a 3 px opaque frame around 26 px of glass (26 / 32).
    private const float WindowGlassInsetRatio = 0.8125f;
    // Directional window sprites are a 7 px glass strip along one edge of the tile.
    private const float DirectionalWindowStripRatio = 7f / 32f;
    private const int MaxWindowCastersPerWindow = 12;

    private const float BucketCellSize = 2f;

    [Dependency] private IClyde _clyde = default!;
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IEntityManager _entMan = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private ILightManager _light = default!;
    [Dependency] private IPrototypeManager _proto = default!;

    private readonly SpriteSystem _sprite;
    private readonly SpriteTreeSystem _spriteTree;
    private readonly EntityLookupSystem _lookup;
    private readonly TagSystem _tag;
    private readonly SharedTransformSystem _xform;

    private readonly EntityQuery<FootprintComponent> _footprintQuery;
    private readonly EntityQuery<MapComponent> _mapQuery;
    private readonly EntityQuery<MetaDataComponent> _metaQuery;
    private readonly EntityQuery<PuddleComponent> _puddleQuery;
    private readonly EntityQuery<TagComponent> _tagQuery;
    private readonly EntityQuery<TransformComponent> _xformQuery;

    private readonly OverlayResourceCache<ViewportCache> _cache = new();

    private readonly List<ComponentTreeEntry<SpriteComponent>> _treeScratch = new(512);
    private readonly List<SurfaceEntry> _puddles = new(128);
    private readonly List<SurfaceEntry> _wallTopWindows = new(256);
    private readonly List<SurfaceEntry> _highWindows = new(64);
    private readonly List<ReflectableEntry> _reflectables = new(512);
    private readonly List<ReflectableEntry> _puddleCasters = new(256);
    private readonly List<FlatCaster> _flatCasters = new(128);
    private readonly List<FlatCaster> _puddleFlatCasters = new(64);
    private readonly List<WindowProjection> _windowProjections = new(256);
    private readonly List<FlatWindowProjection> _windowFlatProjections = new(64);
    private readonly List<WindowCandidate> _windowCandidates = new(64);

    private readonly HashSet<Entity<WallStainComponent>> _wallStainScratch = new();
    private readonly Dictionary<string, (Texture Texture, bool SnapCardinals)> _decalTextureCache = new(32);
    private readonly Dictionary<string, Texture?> _wallStainTextureCache = new(4);

    private readonly Dictionary<Vector2i, List<int>> _puddleGrid = new();
    private readonly Dictionary<Vector2i, List<int>> _casterGrid = new();
    private readonly Dictionary<Vector2i, List<int>> _flatGrid = new();
    private readonly Stack<List<int>> _bucketPool = new();

    private readonly ShaderInstance _unshadedShader;
    private readonly ShaderInstance _puddleCompositeShader;
    private readonly ShaderInstance _wallTopWindowShader;
    private readonly ShaderInstance _highWindowShader;

    public SurfaceReflectionRenderer()
    {
        IoCManager.InjectDependencies(this);

        _sprite = _entMan.System<SpriteSystem>();
        _spriteTree = _entMan.System<SpriteTreeSystem>();
        _lookup = _entMan.System<EntityLookupSystem>();
        _tag = _entMan.System<TagSystem>();
        _xform = _entMan.System<SharedTransformSystem>();

        _footprintQuery = _entMan.GetEntityQuery<FootprintComponent>();
        _mapQuery = _entMan.GetEntityQuery<MapComponent>();
        _metaQuery = _entMan.GetEntityQuery<MetaDataComponent>();
        _puddleQuery = _entMan.GetEntityQuery<PuddleComponent>();
        _tagQuery = _entMan.GetEntityQuery<TagComponent>();
        _xformQuery = _entMan.GetEntityQuery<TransformComponent>();

        _unshadedShader = _proto.Index(UnshadedShaderId).Instance();
        _puddleCompositeShader = _proto.Index(PuddleReflectionShaderId).InstanceUnique();
        _wallTopWindowShader = _proto.Index(WindowReflectionShaderId).InstanceUnique();
        _highWindowShader = _proto.Index(WindowReflectionShaderId).InstanceUnique();
    }

    public void EnsureFramePrepared(in OverlayDrawArgs args)
    {
        var viewport = args.Viewport;
        var eye = viewport.Eye;
        if (eye == null || args.MapId == MapId.Nullspace)
            return;

        var cache = _cache.GetForViewport(viewport, static _ => new ViewportCache());
        var frameTime = _timing.RealTime;
        if (cache.PreparedAt == frameTime)
            return;

        cache.PreparedAt = frameTime;
        cache.HasPuddles = false;
        cache.HasWallTopWindows = false;
        cache.HasHighWindows = false;

        var targetSize = viewport.RenderTarget.Size;
        if (targetSize.X <= 0 || targetSize.Y <= 0)
            return;

        var worldScale = viewport.RenderScale;
        var drawScale = worldScale * eye.Scale;
        var invMatrix = viewport.RenderTarget.GetWorldToLocalMatrix(eye, worldScale);

        GatherSceneData(args.MapId, args.WorldBounds, eye.Rotation);

        if (_puddles.Count == 0 && _wallTopWindows.Count == 0 && _highWindows.Count == 0)
            return;

        if (_puddles.Count > 0)
        {
            EnsurePair(ref cache.PuddleMaskTarget, ref cache.PuddleReflectTarget, targetSize, "reflection-puddle-mask", "reflection-puddle-reflect");
            BuildPuddleCasters();
            RenderPuddleBuffers(in args, cache, eye, drawScale, invMatrix);
            cache.HasPuddles = true;
        }

        if (_wallTopWindows.Count > 0)
        {
            EnsurePair(ref cache.WallTopWindowMaskTarget, ref cache.WallTopWindowReflectTarget, targetSize, "reflection-window-mask", "reflection-window-reflect");
            BuildWindowProjections(_wallTopWindows, eye, invMatrix);
            RenderWindowBuffers(in args, cache.WallTopWindowMaskTarget!, cache.WallTopWindowReflectTarget!, _wallTopWindows, eye, drawScale, invMatrix);
            cache.HasWallTopWindows = true;
        }

        if (_highWindows.Count > 0)
        {
            EnsurePair(ref cache.HighWindowMaskTarget, ref cache.HighWindowReflectTarget, targetSize, "reflection-high-window-mask", "reflection-high-window-reflect");
            BuildWindowProjections(_highWindows, eye, invMatrix);
            RenderWindowBuffers(in args, cache.HighWindowMaskTarget!, cache.HighWindowReflectTarget!, _highWindows, eye, drawScale, invMatrix);
            cache.HasHighWindows = true;
        }
    }

    public void DrawPuddles(in OverlayDrawArgs args)
    {
        EnsureFramePrepared(in args);

        var cache = _cache.GetForViewport(args.Viewport, static _ => new ViewportCache());
        if (!cache.HasPuddles || cache.PuddleReflectTarget == null || cache.PuddleMaskTarget == null)
            return;

        var intensity = Math.Clamp(_cfg.GetCVar(CCVars.PuddleReflectionIntensity), 0f, 1.5f);
        if (intensity <= 0.001f)
            return;

        CompositeReflection(
            in args,
            _puddleCompositeShader,
            cache.PuddleReflectTarget.Texture,
            cache.PuddleMaskTarget.Texture,
            intensity);
    }

    public void DrawWallTopWindows(in OverlayDrawArgs args)
    {
        EnsureFramePrepared(in args);

        var cache = _cache.GetForViewport(args.Viewport, static _ => new ViewportCache());
        if (!cache.HasWallTopWindows || cache.WallTopWindowReflectTarget == null || cache.WallTopWindowMaskTarget == null)
            return;

        var intensity = Math.Clamp(_cfg.GetCVar(CCVars.WindowReflectionIntensity), 0f, 1.5f);
        if (intensity <= 0.001f)
            return;

        CompositeReflection(
            in args,
            _wallTopWindowShader,
            cache.WallTopWindowReflectTarget.Texture,
            cache.WallTopWindowMaskTarget.Texture,
            intensity);
    }

    public void DrawHighWindows(in OverlayDrawArgs args)
    {
        EnsureFramePrepared(in args);

        var cache = _cache.GetForViewport(args.Viewport, static _ => new ViewportCache());
        if (!cache.HasHighWindows || cache.HighWindowReflectTarget == null || cache.HighWindowMaskTarget == null)
            return;

        var intensity = Math.Clamp(_cfg.GetCVar(CCVars.WindowReflectionIntensity), 0f, 1.5f);
        if (intensity <= 0.001f)
            return;

        CompositeReflection(
            in args,
            _highWindowShader,
            cache.HighWindowReflectTarget.Texture,
            cache.HighWindowMaskTarget.Texture,
            intensity);
    }

    private void CompositeReflection(
        in OverlayDrawArgs args,
        ShaderInstance shader,
        Texture reflectTexture,
        Texture maskTexture,
        float intensity)
    {
        var viewport = args.Viewport;
        var eye = viewport.Eye;
        if (eye == null)
            return;

        var worldHandle = args.WorldHandle;
        var worldCenter = eye.Position.Position + eye.Offset;
        var worldSize = ((Vector2) reflectTexture.Size / viewport.RenderScale / EyeManager.PixelsPerMeter) * eye.Zoom;
        var negEyeRot = (float) (-eye.Rotation).Theta;

        var lightingActive = _light.Enabled &&
                             _light.DrawLighting &&
                             eye.DrawLight &&
                             _mapQuery.TryGetComponent(args.MapUid, out var mapComp) &&
                             mapComp.LightingEnabled;

        shader.SetParameter("MASK_TEXTURE", maskTexture);
        shader.SetParameter("LIGHT_TEXTURE", lightingActive ? viewport.LightRenderTarget.Texture : Texture.White);
        shader.SetParameter("intensity", intensity);
        shader.SetParameter("worldCenter", worldCenter);
        shader.SetParameter("worldSize", worldSize);
        shader.SetParameter("eyeCos", MathF.Cos(negEyeRot));
        shader.SetParameter("eyeSin", MathF.Sin(negEyeRot));
        shader.SetParameter("texelSize", new Vector2(1f / reflectTexture.Width, 1f / reflectTexture.Height));

        worldHandle.SetTransform(Matrix3x2.Identity);
        worldHandle.UseShader(shader);
        worldHandle.DrawTextureRect(reflectTexture, args.WorldBounds);
        worldHandle.UseShader(null);
    }

    /// <summary>
    /// Collects every visible sprite near the viewport, classifying reflective surfaces (puddles/windows)
    /// and everything that can be reflected in them (mobs, furniture, structures, items, etc.).
    /// </summary>
    private void GatherSceneData(MapId mapId, Box2Rotated worldBounds, Angle eyeRotation)
    {
        _puddles.Clear();
        _wallTopWindows.Clear();
        _highWindows.Clear();
        _reflectables.Clear();
        _flatCasters.Clear();

        var expandedBounds = worldBounds.Enlarged(QueryExpansionMeters);
        var surfaceBounds = worldBounds.Enlarged(SurfaceMarginMeters).CalcBoundingBox();

        foreach (var (treeOwner, comp) in _spriteTree.GetIntersectingTrees(mapId, expandedBounds))
        {
            if (!_xformQuery.TryGetComponent(treeOwner, out _))
                continue;

            var localQueryBox = _xform.GetInvWorldMatrix(treeOwner).TransformBox(expandedBounds);

            _treeScratch.Clear();
            var treeScratch = _treeScratch;
            comp.Tree.QueryAabb(ref treeScratch,
                static (ref List<ComponentTreeEntry<SpriteComponent>> list, in ComponentTreeEntry<SpriteComponent> value) =>
                {
                    list.Add(value);
                    return true;
                },
                localQueryBox,
                true);

            for (var i = 0; i < _treeScratch.Count; i++)
            {
                var entry = _treeScratch[i];
                var uid = entry.Uid;
                var sprite = entry.Component;
                var xform = entry.Transform;

                if (!sprite.Visible || sprite.ContainerOccluded || sprite.LayerData.Count == 0)
                    continue;

                var (worldPos, worldRot) = _xform.GetWorldPositionRotation(xform, _xformQuery);
                var worldAabb = _sprite
                    .CalculateBounds((uid, sprite), worldPos, worldRot, eyeRotation)
                    .CalcBoundingBox();

                // Footprints also carry PuddleComponent, but they are flat floor traces and must not act as puddles.
                // They are reflected like every other sprite caster.
                var isFootprint = _footprintQuery.HasComponent(uid);
                var isPuddle = _puddleQuery.HasComponent(uid) && !isFootprint;

                if (isPuddle)
                {
                    if (surfaceBounds.Contains(worldPos))
                        _puddles.Add(new SurfaceEntry(uid, sprite, xform, worldPos, worldRot, worldAabb));
                    continue;
                }

                var isWindow = _tagQuery.TryGetComponent(uid, out var tagComp) &&
                               (_tag.HasTag(tagComp, WindowTag) || _tag.HasTag(tagComp, DirectionalWindowTag));
                var mirrorKind = isWindow ? 0 : GetMirrorKind(uid);

                if (isWindow || mirrorKind != 0)
                {
                    if (surfaceBounds.Contains(worldPos))
                    {
                        var surf = new SurfaceEntry(uid, sprite, xform, worldPos, worldRot, worldAabb);
                        if (sprite.DrawDepth <= (int) DrawDepth.WallTops)
                            _wallTopWindows.Add(surf);
                        else
                            _highWindows.Add(surf);
                    }

                    if (isWindow)
                        _reflectables.Add(new ReflectableEntry(uid, sprite, xform, worldPos, worldRot, worldAabb, true));
                    continue;
                }

                if (!IsReflectableSprite(sprite, isFootprint))
                    continue;

                if (surfaceBounds.Contains(worldPos) && HasReflectiveWearableLayer(uid, sprite))
                    _highWindows.Add(new SurfaceEntry(uid, sprite, xform, worldPos, worldRot, worldAabb));

                _reflectables.Add(new ReflectableEntry(uid, sprite, xform, worldPos, worldRot, worldAabb, false));
            }
        }

        GatherBloodDecals(mapId, expandedBounds, eyeRotation);
        GatherWallStains(mapId, expandedBounds);
    }

    /// <summary>
    /// Filters out floor-level sprites, ghosts/UI overlays and invisible sprites.
    /// Everything between puddles and ghosts — mobs, furniture, structures, items, doors, effects — reflects.
    /// Footprint entities are flat floor decals and are explicitly allowed despite their low draw depth.
    /// </summary>
    private static bool IsReflectableSprite(SpriteComponent sprite, bool isFloorDecal)
    {
        if (sprite.Color.A <= 0.01f)
            return false;

        var depth = sprite.DrawDepth;

        // Ghosts, overlays and debug visuals should not appear in reflections.
        if (depth >= (int) DrawDepth.Ghosts)
            return false;

        // Floor-level objects normally live at or below the puddle plane, but footprint traces should reflect.
        if (depth <= (int) DrawDepth.Puddles)
            return isFloorDecal;

        return true;
    }

    /// <summary>
    /// Collects blood splatter / blood footprint decals stored in grid decal chunks. They are rendered by
    /// <c>DecalOverlay</c> rather than sprite entities, so they must be gathered separately for reflections.
    /// </summary>
    private void GatherBloodDecals(MapId mapId, Box2Rotated queryBounds, Angle eyeRotation)
    {
        var gridQueryBounds = queryBounds.Enlarged(1f);
        var query = _entMan.AllEntityQueryEnumerator<DecalGridComponent, TransformComponent>();
        while (query.MoveNext(out var gridUid, out var decalGrid, out var gridXform))
        {
            if (gridXform.MapID != mapId)
                continue;

            var gridAABB = _xform.GetInvWorldMatrix(gridXform).TransformBox(gridQueryBounds);
            var chunkEnumerator = new ChunkIndicesEnumerator(gridAABB, SharedDecalSystem.ChunkSize);

            var gridWorldMatrix = _xform.GetWorldMatrix(gridXform);
            var (_, gridWorldRot) = _xform.GetWorldPositionRotation(gridXform);

            while (chunkEnumerator.MoveNext(out var index))
            {
                if (!decalGrid.ChunkCollection.ChunkCollection.TryGetValue(index.Value, out var chunk))
                    continue;

                foreach (var (_, decal) in chunk.Decals)
                {
                    if (!gridAABB.Contains(decal.Coordinates) || !IsBloodDecal(decal))
                        continue;

                    if (!_decalTextureCache.TryGetValue(decal.Id, out var cache))
                    {
                        if (!_proto.TryIndex<DecalPrototype>(decal.Id, out var decalProto))
                            continue;

                        var texture = _sprite.Frame0(decalProto.Sprite);
                        cache = (texture, decalProto.SnapCardinals);
                        _decalTextureCache[decal.Id] = cache;
                    }

                    var textureSize = new Vector2(cache.Texture.Width, cache.Texture.Height) / EyeManager.PixelsPerMeter;
                    var localCenter = decal.Coordinates + textureSize * 0.5f;
                    var worldPos = Vector2.Transform(localCenter, gridWorldMatrix);

                    // Match DecalOverlay's cardinal snapping so reflected decals line up with the world.
                    var decalAngle = decal.Angle;
                    if (cache.SnapCardinals)
                    {
                        var cardinal = (eyeRotation + gridWorldRot).GetCardinalDir().ToAngle();
                        decalAngle -= cardinal;
                    }

                    var worldRot = gridWorldRot + decalAngle;
                    var worldAabb = new Box2Rotated(
                        Box2.CenteredAround(worldPos, textureSize),
                        worldRot,
                        worldPos).CalcBoundingBox();

                    var modulate = decal.Color ?? Color.White;
                    _flatCasters.Add(new FlatCaster(
                        cache.Texture,
                        worldPos,
                        worldRot,
                        modulate,
                        worldAabb,
                        decal.ZIndex));
                }
            }
        }
    }

    private static bool IsBloodDecal(Decal decal)
    {
        var id = decal.Id;
        return id.Equals("splatter", StringComparison.OrdinalIgnoreCase)
               || id.Equals("footprint", StringComparison.OrdinalIgnoreCase)
               || id.Contains("splatter", StringComparison.OrdinalIgnoreCase)
               || id.Contains("blood", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Collects wall-mounted blood stains. Their entity sprites are invisible (the stain is painted by
    /// <c>WallStainOverlay</c>), so we replicate its deterministic splat layout and render the same textures.
    /// </summary>
    private void GatherWallStains(MapId mapId, Box2Rotated queryBounds)
    {
        _wallStainScratch.Clear();
        _lookup.GetEntitiesIntersecting(mapId, queryBounds, _wallStainScratch);

        foreach (var stainEntity in _wallStainScratch)
        {
            var uid = stainEntity.Owner;
            var stain = stainEntity.Comp;

            if (!_xformQuery.TryGetComponent(uid, out var xform))
                continue;

            if (stain.Color.A <= 0.01f)
                continue;

            var state = string.IsNullOrEmpty(stain.StainState) ? "splatter" : stain.StainState;
            var texture = GetWallStainTexture(state);
            if (texture == null)
                continue;

            var textureSize = new Vector2(texture.Width, texture.Height) / EyeManager.PixelsPerMeter;
            var (_, worldRot, worldMatrix) = _xform.GetWorldPositionRotationMatrix(xform);

            var count = Math.Clamp(
                WallStainMinSplats + (int) MathF.Round(stain.FillLevel * (WallStainMaxSplats - WallStainMinSplats)),
                WallStainMinSplats,
                WallStainMaxSplats);
            var rand = new Random(stain.SplatSeed);

            for (var i = 0; i < count; i++)
            {
                var offset = new Vector2(
                    (float) (rand.NextDouble() - 0.5) * WallStainSplatSpread,
                    (float) (rand.NextDouble() - 0.5) * WallStainSplatSpread);
                var worldPos = Vector2.Transform(offset, worldMatrix);
                var worldAabb = new Box2Rotated(
                    Box2.CenteredAround(worldPos, textureSize),
                    worldRot,
                    worldPos).CalcBoundingBox();

                _flatCasters.Add(new FlatCaster(texture, worldPos, worldRot, stain.Color, worldAabb, 0));
            }
        }
    }

    private Texture? GetWallStainTexture(string state)
    {
        if (_wallStainTextureCache.TryGetValue(state, out var cached))
            return cached;

        Texture? texture = null;
        try
        {
            texture = _sprite.GetFrame(new SpriteSpecifier.Rsi(WallStainRsiPath, state), _timing.RealTime);
        }
        catch (Exception)
        {
            try
            {
                texture = _sprite.GetFrame(new SpriteSpecifier.Rsi(WallStainRsiPath, "splatter"), _timing.RealTime);
            }
            catch (Exception)
            {
                // Ignore missing stain textures.
            }
        }

        _wallStainTextureCache[state] = texture;
        return texture;
    }

    private void BuildPuddleCasters()
    {
        _puddleCasters.Clear();
        _puddleFlatCasters.Clear();
        ReturnBuckets(_puddleGrid);

        for (var i = 0; i < _puddles.Count; i++)
        {
            var cell = ToCell(_puddles[i].WorldPos);
            AddToBucket(_puddleGrid, cell, i);
        }

        const float proximity = PuddleProximityMeters;
        for (var i = 0; i < _reflectables.Count; i++)
        {
            var caster = _reflectables[i];
            if (IsNearPuddle(caster.WorldPos, caster.WorldAabb, proximity))
                _puddleCasters.Add(caster);
        }

        for (var i = 0; i < _flatCasters.Count; i++)
        {
            var caster = _flatCasters[i];
            if (IsNearPuddle(caster.WorldPos, caster.WorldAabb, proximity))
                _puddleFlatCasters.Add(caster);
        }

        _puddleCasters.Sort(static (a, b) =>
        {
            var cmp = a.Sprite.DrawDepth.CompareTo(b.Sprite.DrawDepth);
            if (cmp != 0)
                return cmp;
            cmp = a.Sprite.RenderOrder.CompareTo(b.Sprite.RenderOrder);
            if (cmp != 0)
                return cmp;
            return b.WorldPos.Y.CompareTo(a.WorldPos.Y);
        });

        _puddleFlatCasters.Sort(static (a, b) =>
        {
            var cmp = a.Order.CompareTo(b.Order);
            if (cmp != 0)
                return cmp;
            return b.WorldPos.Y.CompareTo(a.WorldPos.Y);
        });
    }

    private bool IsNearPuddle(Vector2 worldPos, Box2 worldAabb, float proximity)
    {
        var cell = ToCell(worldPos);
        var radius = Math.Max(1, (int) MathF.Ceiling(proximity / BucketCellSize));
        var expanded = worldAabb.Enlarged(proximity);

        for (var dx = -radius; dx <= radius; dx++)
        {
            for (var dy = -radius; dy <= radius; dy++)
            {
                if (!_puddleGrid.TryGetValue(new Vector2i(cell.X + dx, cell.Y + dy), out var list))
                    continue;

                for (var j = 0; j < list.Count; j++)
                {
                    if (expanded.Intersects(_puddles[list[j]].WorldAabb))
                        return true;
                }
            }
        }

        return false;
    }

    private void BuildWindowProjections(List<SurfaceEntry> windows, IEye eye, Matrix3x2 invMatrix)
    {
        _windowProjections.Clear();
        _windowFlatProjections.Clear();
        ReturnBuckets(_casterGrid);
        ReturnBuckets(_flatGrid);

        // Index all non-window casters once so each window only inspects its neighborhood.
        for (var i = 0; i < _reflectables.Count; i++)
        {
            var caster = _reflectables[i];
            if (caster.IsWindow)
                continue;

            var cell = ToCell(caster.WorldPos);
            AddToBucket(_casterGrid, cell, i);
        }

        for (var i = 0; i < _flatCasters.Count; i++)
        {
            var cell = ToCell(_flatCasters[i].WorldPos);
            AddToBucket(_flatGrid, cell, i);
        }

        var searchRadius = Math.Max(1, (int) MathF.Ceiling(WindowProximityMeters / BucketCellSize));

        for (var wi = 0; wi < windows.Count; wi++)
        {
            var window = windows[wi];
            var winCell = ToCell(window.WorldPos);
            var expandedWinAabb = window.WorldAabb.Enlarged(WindowProximityMeters);
            var directional = _tagQuery.TryGetComponent(window.Uid, out var tagComp) &&
                             _tag.HasTag(tagComp, DirectionalWindowTag);
            var frame = BuildWindowFrame(window, directional, invMatrix);

            _windowCandidates.Clear();

            for (var dx = -searchRadius; dx <= searchRadius; dx++)
            {
                for (var dy = -searchRadius; dy <= searchRadius; dy++)
                {
                    if (!_casterGrid.TryGetValue(new Vector2i(winCell.X + dx, winCell.Y + dy), out var list))
                        continue;

                    for (var j = 0; j < list.Count; j++)
                    {
                        var index = list[j];
                        var caster = _reflectables[index];
                        if (caster.Uid == window.Uid || caster.IsWindow || IsExcludedFromWindowReflection(caster.Uid))
                            continue;

                        if (!expandedWinAabb.Intersects(caster.WorldAabb))
                            continue;

                        var distSq = Vector2.DistanceSquared(caster.WorldPos, window.WorldPos);
                        _windowCandidates.Add(new WindowCandidate(index, distSq));
                    }
                }
            }

            if (_windowCandidates.Count > 0)
            {
                _windowCandidates.Sort(static (a, b) => a.DistanceSq.CompareTo(b.DistanceSq));

                var added = 0;
                for (var ci = 0; ci < _windowCandidates.Count && added < MaxWindowCastersPerWindow; ci++)
                {
                    var caster = _reflectables[_windowCandidates[ci].Index];
                    if (AddWindowProjection(window, frame, caster, directional, eye, invMatrix, wi))
                        added++;
                }
            }

        }

        _windowProjections.Sort(static (a, b) =>
        {
            var cmp = a.WindowIndex.CompareTo(b.WindowIndex);
            if (cmp != 0)
                return cmp;
            cmp = a.Caster.Sprite.DrawDepth.CompareTo(b.Caster.Sprite.DrawDepth);
            if (cmp != 0)
                return cmp;
            return a.Caster.Sprite.RenderOrder.CompareTo(b.Caster.Sprite.RenderOrder);
        });

        _windowFlatProjections.Sort(static (a, b) =>
        {
            var cmp = a.WindowIndex.CompareTo(b.WindowIndex);
            if (cmp != 0)
                return cmp;
            return a.Caster.Order.CompareTo(b.Caster.Order);
        });
    }

    private WindowFrame BuildWindowFrame(in SurfaceEntry window, bool directional, Matrix3x2 invMatrix)
    {
        var localBounds = _sprite.GetLocalBounds((window.Uid, window.Sprite));
        if (localBounds.Width <= 0.001f || localBounds.Height <= 0.001f)
            return new WindowFrame(window.WorldPos, Vector2.UnitX, Vector2.UnitY, 0f, 0f, window.WorldPos, 0f, 0f);

        var refRot = directional || IsDiagonalWindow(window.Uid)
            ? window.WorldRot
            : (window.Xform.GridUid is { } gridUid && _xformQuery.TryGetComponent(gridUid, out var gridXform)
                ? _xform.GetWorldRotation(gridXform, _xformQuery)
                : window.WorldRot);
        var localToScreen = Matrix3x2.Multiply(
            Matrix3Helpers.CreateTransform(window.WorldPos, refRot),
            invMatrix);
        var center = Vector2.Transform(localBounds.Center, localToScreen);
        var lateralAxis = Vector2.TransformNormal(Vector2.UnitX, localToScreen);
        var upAxis = Vector2.TransformNormal(Vector2.UnitY, localToScreen);
        var lateralLength = lateralAxis.Length();
        var depthLength = upAxis.Length();

        if (lateralLength <= 0.0001f || depthLength <= 0.0001f)
            return new WindowFrame(window.WorldPos, Vector2.UnitX, Vector2.UnitY, 0f, 0f, window.WorldPos, 0f, 0f);

        var lateralDir = lateralAxis / lateralLength;
        // Local south is the front/bottom side of a window tile.
        var frontDir = -upAxis / depthLength;
        var halfWidth = localBounds.Width * 0.5f * lateralLength;
        var halfDepth = localBounds.Height * 0.5f * depthLength;

        if (!directional)
        {
            // The visible glass is inset by the opaque window frame on every side.
            var paneHalfWidth = halfWidth * WindowGlassInsetRatio;
            var paneHalfDepth = halfDepth * WindowGlassInsetRatio;
            return new WindowFrame(center, lateralDir, frontDir, halfWidth, halfDepth, center, paneHalfWidth, paneHalfDepth);
        }

        // Directional windows are a narrow glass strip along their local front/south edge.
        var stripHalfDepth = halfDepth * DirectionalWindowStripRatio;
        var stripCenter = center + frontDir * (halfDepth - stripHalfDepth);
        return new WindowFrame(center, lateralDir, frontDir, halfWidth, halfDepth, stripCenter, halfWidth, stripHalfDepth);
    }

    /// <summary>
    /// Maps a caster onto the mirrored side of the window glass. Casters in front, behind and to
    /// either side are all accepted and stay attached to their own position; the projection step
    /// then slides the fitted sprite back inside the glass instead of rejecting it.
    /// </summary>
        private bool IsExcludedFromWindowReflection(EntityUid uid)
    {
        if (_tagQuery.TryGetComponent(uid, out var tag) &&
            (_tag.HasTag(tag, WindowTag) || _tag.HasTag(tag, DirectionalWindowTag)))
        {
            return true;
        }

        if (_metaQuery.TryGetComponent(uid, out var meta))
        {
            var id = meta.EntityPrototype?.ID;
            if (!string.IsNullOrEmpty(id) &&
                (id.Contains("Window", StringComparison.OrdinalIgnoreCase) ||
                 id.Contains("Grille", StringComparison.OrdinalIgnoreCase) ||
                 id.StartsWith("Wall", StringComparison.OrdinalIgnoreCase) || id.Contains("Cable", StringComparison.OrdinalIgnoreCase) || id.Contains("Pipe", StringComparison.OrdinalIgnoreCase) || id.Contains("Disposal", StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }

        return false;
    }

    private bool IsDiagonalWindow(EntityUid uid)
    {
        if (_metaQuery.TryGetComponent(uid, out var meta))
        {
            var id = meta.EntityPrototype?.ID;
            if (!string.IsNullOrEmpty(id) && id.Contains("Diagonal", StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private static bool TryGetWindowMirror(
        in WindowFrame frame,
        Vector2 casterScreenPos,
        bool directional,
        out Vector2 mirrorPos,
        out bool flipX,
        out Vector2 normal)
    {
        mirrorPos = default;
        flipX = false;
        normal = default;

        if (frame.PaneHalfWidth <= 0.001f || frame.PaneHalfDepth <= 0.001f)
            return false;

        if (directional)
        {
            var relToPane = casterScreenPos - frame.PaneCenter;
            var paneLateral = Vector2.Dot(relToPane, frame.LateralDir);
            var paneDepth = Vector2.Dot(relToPane, frame.FrontDir);
            var depthOffset = Math.Clamp(paneDepth * 0.05f, -frame.PaneHalfDepth * 0.4f, frame.PaneHalfDepth * 0.4f);
            mirrorPos = frame.PaneCenter + frame.LateralDir * paneLateral - frame.FrontDir * depthOffset;
            normal = paneDepth >= 0f ? new Vector2(0f, -1f) : new Vector2(0f, 1f);
            return true;
        }

        var relative = casterScreenPos - frame.Center;
        var u = Vector2.Dot(relative, frame.LateralDir);
        var v = Vector2.Dot(relative, frame.FrontDir);
        var hw = frame.HalfWidth;
        var hd = frame.HalfDepth;

        // Reflect through the nearest glass plane, picked by the dominant axis of the offset.
        if (MathF.Abs(v) >= MathF.Abs(u))
        {
            if (v >= 0f)
            {
                mirrorPos = frame.Center + frame.LateralDir * u + frame.FrontDir * (2f * hd - v);
                normal = new Vector2(0f, -1f); // grid-local south
            }
            else
            {
                mirrorPos = frame.Center + frame.LateralDir * u + frame.FrontDir * (-2f * hd - v);
                normal = new Vector2(0f, 1f); // grid-local north
            }

            return true;
        }

        if (u >= 0f)
        {
            mirrorPos = frame.Center + frame.LateralDir * (2f * hw - u) + frame.FrontDir * v;
            normal = new Vector2(1f, 0f); // grid-local east
        }
        else
        {
            mirrorPos = frame.Center + frame.LateralDir * (-2f * hw - u) + frame.FrontDir * v;
            normal = new Vector2(-1f, 0f); // grid-local west
        }

        flipX = true;
        return true;
    }

    private static bool TryFitWindowProjection(
        in WindowFrame frame,
        Vector2 mirrorPos,
        bool flipX,
        float paneFill,
        Vector2 casterScreenPos,
        Box2 casterScreenBounds,
        out Vector2 targetScreenPos,
        out float fit)
    {
        targetScreenPos = mirrorPos;
        fit = 1f;
        return casterScreenBounds.Size.X > 0.001f && casterScreenBounds.Size.Y > 0.001f;
    }

    private bool AddWindowProjection(
        in SurfaceEntry window,
        in WindowFrame frame,
        in ReflectableEntry caster,
        bool directional,
        IEye eye,
        Matrix3x2 invMatrix,
        int windowIndex)
    {
        var casterScreenPos = Vector2.Transform(caster.WorldPos, invMatrix);
        var diagonal = !directional && IsDiagonalWindow(window.Uid);
        if (!TryGetWindowMirror(frame, casterScreenPos, directional, out var mirrorPos, out var flipX, out var normal))
            return false;

        if (diagonal)
        {
            var rel = casterScreenPos - frame.Center;
            var u = Vector2.Dot(rel, frame.LateralDir);
            var v = Vector2.Dot(rel, frame.FrontDir);
            const float invSqrt2 = 0.70710677f;
            var dot = (u + v) * invSqrt2;
            var ru = u - 2f * dot * invSqrt2;
            var rv = v - 2f * dot * invSqrt2;
            mirrorPos = frame.Center + frame.LateralDir * ru + frame.FrontDir * rv;
            normal = dot >= 0f ? new Vector2(-invSqrt2, -invSqrt2) : new Vector2(invSqrt2, invSqrt2);
        }

        var casterWorldBounds = _sprite.CalculateBounds((caster.Uid, caster.Sprite), caster.WorldPos, caster.WorldRot, eye.Rotation);
        var casterScreenBounds = invMatrix.TransformBox(casterWorldBounds);
        if (!TryFitWindowProjection(frame, mirrorPos, false, directional ? DirectionalWindowPaneFill : WindowPaneFill, casterScreenPos, casterScreenBounds, out var targetScreenPos, out var fit))
            return false;

        // Everything is computed relative to the grid the window stands on (not the world): the caster's
        // rotation on the grid is reflected across the glass plane in grid space, then mapped back to the screen.
        // Someone facing the glass is shown facing the camera; sides swap east/west. Sprites are never image-mirrored.
        var sideFace = flipX;
        var refRot = directional || IsDiagonalWindow(window.Uid)
            ? window.WorldRot
            : (window.Xform.GridUid is { } gridUid && _xformQuery.TryGetComponent(gridUid, out var gridXform)
                ? _xform.GetWorldRotation(gridXform, _xformQuery)
                : window.WorldRot);
        var relRot = caster.WorldRot - refRot;
        var facing = relRot.ToWorldVec();
        var reflectedFacing = facing - 2f * Vector2.Dot(facing, normal) * normal;
        var reflectedRel = Angle.FromWorldVec(reflectedFacing);

        Direction? reflectedDir = caster.Sprite.EnableDirectionOverride
            ? null
            : (reflectedRel + refRot + eye.Rotation).GetDir();

        var reflectedRot = caster.WorldRot;

        var mk = GetMirrorKind(window.Uid);
        if (mk == 3)
        {
            targetScreenPos = frame.Center + new Vector2(0f, 0.12f * frame.HalfDepth * 2f);
            fit = 0.35f;
        }
        else if (mk == 4)
        {
            targetScreenPos = frame.Center;
            fit = 0.25f;
        }
        else if (mk == 0 && HasReflectiveWearableLayer(window.Uid, window.Sprite))
        {
            targetScreenPos = frame.Center - new Vector2(0f, frame.HalfDepth * 0.35f);
            fit = 0.25f;
        }

        _windowProjections.Add(new WindowProjection(caster, targetScreenPos, fit, false, windowIndex, reflectedDir, reflectedRot));
        return true;
    }

    private bool AddWindowFlatProjection(
        in SurfaceEntry window,
        in WindowFrame frame,
        in FlatCaster caster,
        bool directional,
        IEye eye,
        Matrix3x2 invMatrix,
        int windowIndex)
    {
        var originalCenter = Vector2.Transform(caster.WorldPos, invMatrix);
        if (!TryGetWindowMirror(frame, originalCenter, directional, out var mirrorPos, out var flipX, out _))
            return false;

        var casterScreenBounds = invMatrix.TransformBox(caster.WorldAabb);
        if (!TryFitWindowProjection(frame, mirrorPos, flipX, directional ? DirectionalWindowPaneFill : WindowPaneFill, originalCenter, casterScreenBounds, out var targetScreenPos, out var fit))
            return false;

        _windowFlatProjections.Add(new FlatWindowProjection(caster, targetScreenPos, fit, flipX, windowIndex));
        return true;
    }

    private void RenderPuddleBuffers(
        in OverlayDrawArgs args,
        ViewportCache cache,
        IEye eye,
        Vector2 drawScale,
        Matrix3x2 invMatrix)
    {
        var worldHandle = args.WorldHandle;
        var screenHandle = args.RenderHandle.DrawingHandleScreen;

        worldHandle.RenderInRenderTarget(cache.PuddleMaskTarget!, () =>
        {
            worldHandle.UseShader(_unshadedShader);
            for (var i = 0; i < _puddles.Count; i++)
            {
                var puddle = _puddles[i];
                DrawSpriteUnshaded(worldHandle, invMatrix, puddle.WorldPos, puddle.WorldRot, eye.Rotation, puddle.Sprite);
            }

            worldHandle.SetTransform(Matrix3x2.Identity);
            worldHandle.UseShader(null);
        }, TransparentBlack);

        worldHandle.RenderInRenderTarget(cache.PuddleReflectTarget!, () =>
        {
            if (_puddleFlatCasters.Count > 0)
            {
                worldHandle.UseShader(_unshadedShader);
                for (var i = 0; i < _puddleFlatCasters.Count; i++)
                {
                    var caster = _puddleFlatCasters[i];
                    var originalCenter = Vector2.Transform(caster.WorldPos, invMatrix);
                    var casterScreenBounds = invMatrix.TransformBox(caster.WorldAabb);

                    // Mirror around the visual bottom exactly like sprite casters (blood traces, wall stains).
                    // Screen space is Y-down and Box2 is min/max, so the visual bottom is Box2.Top (max Y), not Box2.Bottom.
                    var bottomRel = casterScreenBounds.Top - originalCenter.Y;
                    var targetCenter = new Vector2(
                        originalCenter.X,
                        casterScreenBounds.Top + bottomRel * PuddleReflectYScale);

                    DrawFlatCaster(
                        worldHandle,
                        caster,
                        originalCenter,
                        targetCenter,
                        new Vector2(1f, -PuddleReflectYScale),
                        invMatrix);
                }

                worldHandle.SetTransform(Matrix3x2.Identity);
                worldHandle.UseShader(null);
            }

            for (var i = 0; i < _puddleCasters.Count; i++)
            {
                var caster = _puddleCasters[i];
                var casterScreenPos = Vector2.Transform(caster.WorldPos, invMatrix);
                var casterWorldBounds = _sprite.CalculateBounds(
                    (caster.Uid, caster.Sprite),
                    caster.WorldPos,
                    caster.WorldRot,
                    eye.Rotation);
                var casterScreenBounds = invMatrix.TransformBox(casterWorldBounds);

                // Mirror around the sprite's visual bottom: the top of the reflection touches the feet.
                // Screen space is Y-down and Box2 is min/max, so the visual bottom is Box2.Top (max Y), not Box2.Bottom.
                var bottomRel = casterScreenBounds.Top - casterScreenPos.Y;
                var reflScreenPos = new Vector2(
                    casterScreenPos.X,
                    casterScreenBounds.Top + bottomRel * PuddleReflectYScale);

                DrawReflectedEntity(screenHandle, caster, reflScreenPos, drawScale, new Vector2(1f, -PuddleReflectYScale), eye);
            }
        }, TransparentBlack);
    }

    private void RenderWindowBuffers(
        in OverlayDrawArgs args,
        IRenderTexture maskTarget,
        IRenderTexture reflectTarget,
        List<SurfaceEntry> windows,
        IEye eye,
        Vector2 drawScale,
        Matrix3x2 invMatrix)
    {
        var worldHandle = args.WorldHandle;
        var screenHandle = args.RenderHandle.DrawingHandleScreen;

        worldHandle.RenderInRenderTarget(maskTarget, () =>
        {
            worldHandle.UseShader(_unshadedShader);
            for (var i = 0; i < windows.Count; i++)
            {
                var win = windows[i];
                var mirrorKind = GetMirrorKind(win.Uid);
                if (mirrorKind == 3)
                {
                    var entityMatrix = Matrix3Helpers.CreateTransform(win.WorldPos, win.WorldRot);
                    var spriteMatrix = Matrix3x2.Multiply(win.Sprite.LocalMatrix, entityMatrix);
                    var m = Matrix3x2.Multiply(spriteMatrix, invMatrix);
                    worldHandle.SetTransform(in m);
                    worldHandle.DrawTextureRect(Texture.White, Box2.CenteredAround(new Vector2(0f, -0.12f), new Vector2(0.22f, 0.22f)), new Color(0.92f, 0.97f, 1f, 0.60f));
                    continue;
                }

                if (mirrorKind is 1 or 2 or 4)
                {
                    DrawSpriteUnshaded(worldHandle, invMatrix, win.WorldPos, win.WorldRot, eye.Rotation, win.Sprite, 0.55f);
                    continue;
                }

                if (!_tagQuery.TryGetComponent(win.Uid, out var wTag) || (!_tag.HasTag(wTag, WindowTag) && !_tag.HasTag(wTag, DirectionalWindowTag)))
                {
                    DrawSpriteUnshaded(worldHandle, invMatrix, win.WorldPos, win.WorldRot, eye.Rotation, win.Sprite, 0.60f, layer => IsReflectiveWearableLayer(layer, HasHeadMirrorEquipped(win.Uid)));
                    continue;
                }

                var isDir = _tagQuery.TryGetComponent(win.Uid, out var tagComp) && _tag.HasTag(tagComp, DirectionalWindowTag);
                if (isDir || IsDiagonalWindow(win.Uid))
                {
                    DrawSpriteUnshaded(worldHandle, invMatrix, win.WorldPos, win.WorldRot, eye.Rotation, win.Sprite);
                }
                else
                {
                    var m = Matrix3x2.Multiply(Matrix3Helpers.CreateTransform(win.WorldPos, win.WorldRot), invMatrix);
                    worldHandle.SetTransform(in m);
                    worldHandle.DrawTextureRect(Texture.White, Box2.CenteredAround(Vector2.Zero, new Vector2(0.96f, 0.96f)), new Color(0.86f, 0.94f, 1f, 0.5f));
                }
            }

            worldHandle.SetTransform(Matrix3x2.Identity);
            worldHandle.UseShader(null);
        }, TransparentBlack);

        var renderHandle = args.RenderHandle;
        var rtSize = reflectTarget.Size;

        worldHandle.RenderInRenderTarget(reflectTarget, () =>
        {
            worldHandle.SetTransform(Matrix3x2.Identity);
            var lastWin = -1;

            if (_windowFlatProjections.Count > 0)
            {
                worldHandle.UseShader(_unshadedShader);
                for (var i = 0; i < _windowFlatProjections.Count; i++)
                {
                    var proj = _windowFlatProjections[i];
                    if (proj.WindowIndex != lastWin)
                    {
                        lastWin = proj.WindowIndex;
                        var winBox = invMatrix.TransformBox(windows[lastWin].WorldAabb);
                        var minY = MathF.Min(winBox.Bottom, winBox.Top);
                        var maxY = MathF.Max(winBox.Bottom, winBox.Top);
                        var scissor = new UIBox2i(
                            Math.Clamp((int) MathF.Floor(winBox.Left), 0, rtSize.X),
                            Math.Clamp((int) MathF.Floor(minY), 0, rtSize.Y),
                            Math.Clamp((int) MathF.Ceiling(winBox.Right), 0, rtSize.X),
                            Math.Clamp((int) MathF.Ceiling(maxY), 0, rtSize.Y));
                    renderHandle.SetScissor(scissor);
                }

                    var caster = proj.Caster;
                    var originalCenter = Vector2.Transform(caster.WorldPos, invMatrix);
                    var scale = new Vector2(proj.FlipX ? -proj.Scale : proj.Scale, proj.Scale);

                    DrawFlatCaster(worldHandle, caster, originalCenter, proj.ScreenPos, scale, invMatrix);
                }

                worldHandle.SetTransform(Matrix3x2.Identity);
                worldHandle.UseShader(null);
            }

            lastWin = -1;
            for (var i = 0; i < _windowProjections.Count; i++)
            {
                var proj = _windowProjections[i];
                if (proj.WindowIndex != lastWin)
                {
                    lastWin = proj.WindowIndex;
                    var winBox = invMatrix.TransformBox(windows[lastWin].WorldAabb);
                    var minY = MathF.Min(winBox.Bottom, winBox.Top);
                    var maxY = MathF.Max(winBox.Bottom, winBox.Top);
                    var scissor = new UIBox2i(
                        Math.Clamp((int) MathF.Floor(winBox.Left), 0, rtSize.X),
                        Math.Clamp((int) MathF.Floor(minY), 0, rtSize.Y),
                        Math.Clamp((int) MathF.Ceiling(winBox.Right), 0, rtSize.X),
                        Math.Clamp((int) MathF.Ceiling(maxY), 0, rtSize.Y));
                    renderHandle.SetScissor(scissor);
                }

                var scale = new Vector2(proj.FlipX ? -proj.Scale : proj.Scale, proj.Scale);
                DrawReflectedEntity(screenHandle, proj.Caster, proj.ScreenPos, drawScale, scale, eye, proj.ReflectedDir, proj.ReflectedRot);
            }

            renderHandle.SetScissor(null);
        }, TransparentBlack);
    }

    /// <summary>
    /// Draws a textured flat caster (decal / wall stain) into the current reflection render target.
    /// All transforms are composed in screen pixels so this stays correct under camera rotation/zoom.
    /// </summary>
    private static void DrawFlatCaster(
        DrawingHandleWorld worldHandle,
        in FlatCaster caster,
        Vector2 originalCenter,
        Vector2 targetCenter,
        Vector2 reflectionScale,
        Matrix3x2 invMatrix)
    {
        var localToScreen = Matrix3x2.Multiply(
            Matrix3Helpers.CreateTransform(caster.WorldPos, caster.WorldRot),
            invMatrix);
        var screenTransform = Matrix3x2.Multiply(
            Matrix3x2.Multiply(
                Matrix3x2.CreateTranslation(-originalCenter),
                Matrix3x2.CreateScale(reflectionScale)),
            Matrix3x2.CreateTranslation(targetCenter));

        worldHandle.SetTransform(Matrix3x2.Multiply(localToScreen, screenTransform));

        var textureSize = new Vector2(caster.Texture.Width, caster.Texture.Height) / EyeManager.PixelsPerMeter;
        var quad = Box2.FromDimensions(textureSize / -2f, textureSize);
        worldHandle.DrawTextureRect(caster.Texture, quad, caster.Color);
    }

    private void DrawReflectedEntity(
        DrawingHandleScreen screenHandle,
        in ReflectableEntry caster,
        Vector2 screenPos,
        Vector2 drawScale,
        Vector2 reflectionScale,
        IEye eye,
        Direction? reflectedDir = null,
        Angle? reflectedRot = null)
    {
        var overrideDir = reflectedDir ??
                          (caster.Sprite.EnableDirectionOverride ? caster.Sprite.DirectionOverride : (Direction?) null);

        screenHandle.DrawEntity(
            caster.Uid,
            screenPos,
            drawScale * reflectionScale,
            (reflectedRot ?? caster.WorldRot) + eye.Rotation,
            Angle.Zero,
            overrideDir,
            caster.Sprite,
            caster.Xform,
            _xform);
    }

    private void DrawSpriteUnshaded(
        DrawingHandleWorld worldHandle,
        in Matrix3x2 invMatrix,
        Vector2 worldPos,
        Angle worldRot,
        Angle eyeRotation,
        SpriteComponent sprite,
        float alphaOverride = 1f,
        Func<SpriteComponent.Layer, bool>? layerFilter = null)
    {
        var angle = (worldRot + eyeRotation).Reduced().FlipPositive();
        var cardinal = Angle.Zero;
        if (sprite is { NoRotation: false, SnapCardinals: true })
            cardinal = angle.RoundToCardinalAngle();

        var entityMatrix = Matrix3Helpers.CreateTransform(worldPos, sprite.NoRotation ? -eyeRotation : worldRot - cardinal);
        var spriteMatrix = Matrix3x2.Multiply(sprite.LocalMatrix, entityMatrix);
        var overrideDir = sprite.EnableDirectionOverride ? sprite.DirectionOverride : (Direction?) null;

        foreach (var iLayer in sprite.AllLayers)
        {
            if (iLayer is not SpriteComponent.Layer layer || !layer.Visible || layer.Blank)
                continue;
            if (layerFilter != null && !layerFilter(layer))
                continue;

            RSI.State? state = null;
            var rsiState = iLayer.RsiState;
            if (layer.ActualRsi != null && rsiState.IsValid)
                layer.ActualRsi.TryGetState(rsiState, out state);

            var dir = state == null
                ? RsiDirection.South
                : layer.EffectiveDirection(state, angle, overrideDir);

            Texture? texture = state != null
                ? state.GetFrame(dir, layer.AnimationFrame)
                : layer.Texture;

            if (texture == null)
                continue;

            layer.GetLayerDrawMatrix(dir, out var layerMatrix);

            var baseMatrix = spriteMatrix;
            if (sprite.GranularLayersRendering)
            {
                baseMatrix = layer.RenderingStrategy switch
                {
                    LayerRenderingStrategy.Default => Matrix3x2.Multiply(sprite.LocalMatrix, Matrix3Helpers.CreateTransform(worldPos, worldRot)),
                    LayerRenderingStrategy.NoRotation => Matrix3x2.Multiply(sprite.LocalMatrix, Matrix3Helpers.CreateTransform(worldPos, -eyeRotation)),
                    LayerRenderingStrategy.SnapToCardinals => Matrix3x2.Multiply(sprite.LocalMatrix, Matrix3Helpers.CreateTransform(worldPos, worldRot - angle.RoundToCardinalAngle())),
                    _ => spriteMatrix
                };
            }

            var transformMatrix = Matrix3x2.Multiply(layerMatrix, baseMatrix);
            var finalMatrix = Matrix3x2.Multiply(transformMatrix, invMatrix);
            worldHandle.SetTransform(in finalMatrix);

            var textureSize = texture.Size / (float) EyeManager.PixelsPerMeter;
            var quad = Box2.FromDimensions(textureSize / -2f, textureSize);
            var drawColor = sprite.Color * layer.Color;
            drawColor.A *= alphaOverride;
            worldHandle.DrawTextureRect(texture, quad, drawColor);
        }
    }

    private int GetMirrorKind(EntityUid uid)
    {
        if (!_metaQuery.TryGetComponent(uid, out var meta) || meta?.EntityPrototype == null)
            return 0;

        var id = meta.EntityPrototype.ID;
        if (id is "Mirror" or "WizardMirror")
            return 1;
        if (id == "MirrorModern")
            return 2;
        if (id == "ClothingHeadMirror")
            return 3;
        if (id.StartsWith("ClothingEyes", StringComparison.Ordinal))
            return 4;

        return 0;
    }

        private bool HasHeadMirrorEquipped(EntityUid uid)
    {
        if (!_entMan.TryGetComponent<Robust.Shared.Containers.ContainerManagerComponent>(uid, out var containers))
            return false;

        foreach (var container in containers.Containers.Values)
        {
            foreach (var ent in container.ContainedEntities)
            {
                if (_metaQuery.TryGetComponent(ent, out var meta) &&
                    meta.EntityPrototype?.ID == "ClothingHeadMirror")
                {
                    return true;
                }
            }
        }

        return false;
    }

    private bool HasReflectiveWearableLayer(EntityUid uid, SpriteComponent sprite)
    {
        var allowHeadMirror = HasHeadMirrorEquipped(uid);
        foreach (var layer in sprite.AllLayers)
        {
            if (layer is SpriteComponent.Layer spriteLayer && IsReflectiveWearableLayer(spriteLayer, allowHeadMirror))
                return true;
        }

        return false;
    }

    private static bool IsReflectiveWearableLayer(SpriteComponent.Layer layer, bool allowHeadMirror)
    {
        if (!layer.Visible)
            return false;

        var stateName = ((ISpriteLayer) layer).RsiState.Name;
        if (string.IsNullOrEmpty(stateName))
            return false;

        if (stateName.StartsWith("equipped-EYES", StringComparison.Ordinal))
            return true;

        return allowHeadMirror && stateName.StartsWith("equipped-HELMET", StringComparison.Ordinal);
    }

    private static Vector2i ToCell(Vector2 pos)
    {
        return new Vector2i(
            (int) MathF.Floor(pos.X / BucketCellSize),
            (int) MathF.Floor(pos.Y / BucketCellSize));
    }

    private void AddToBucket(Dictionary<Vector2i, List<int>> dict, Vector2i key, int value)
    {
        if (!dict.TryGetValue(key, out var list))
        {
            list = _bucketPool.Count > 0 ? _bucketPool.Pop() : new List<int>(4);
            dict[key] = list;
        }

        list.Add(value);
    }

    private void ReturnBuckets(Dictionary<Vector2i, List<int>> dict)
    {
        foreach (var list in dict.Values)
        {
            list.Clear();
            _bucketPool.Push(list);
        }

        dict.Clear();
    }

    private void EnsurePair(
        ref IRenderTexture? maskTarget,
        ref IRenderTexture? reflectTarget,
        Vector2i size,
        string maskName,
        string reflectName)
    {
        var format = new RenderTargetFormatParameters(RenderTargetColorFormat.Rgba8Srgb);

        if (maskTarget?.Texture.Size != size)
        {
            maskTarget?.Dispose();
            maskTarget = _clyde.CreateRenderTarget(size, format, name: maskName);
        }

        if (reflectTarget?.Texture.Size != size)
        {
            reflectTarget?.Dispose();
            reflectTarget = _clyde.CreateRenderTarget(size, format, name: reflectName);
        }
    }

    public void Dispose()
    {
        _cache.Dispose();
    }

    private readonly record struct SurfaceEntry(
        EntityUid Uid,
        SpriteComponent Sprite,
        TransformComponent Xform,
        Vector2 WorldPos,
        Angle WorldRot,
        Box2 WorldAabb);

    private readonly record struct ReflectableEntry(
        EntityUid Uid,
        SpriteComponent Sprite,
        TransformComponent Xform,
        Vector2 WorldPos,
        Angle WorldRot,
        Box2 WorldAabb,
        bool IsWindow);

    private readonly record struct FlatCaster(
        Texture Texture,
        Vector2 WorldPos,
        Angle WorldRot,
        Color Color,
        Box2 WorldAabb,
        int Order);

    private readonly record struct WindowCandidate(int Index, float DistanceSq);

    private readonly record struct WindowFrame(
        Vector2 Center,
        Vector2 LateralDir,
        Vector2 FrontDir,
        float HalfWidth,
        float HalfDepth,
        Vector2 PaneCenter,
        float PaneHalfWidth,
        float PaneHalfDepth);

    private readonly record struct WindowProjection(
        ReflectableEntry Caster,
        Vector2 ScreenPos,
        float Scale,
        bool FlipX,
        int WindowIndex,
        Direction? ReflectedDir,
        Angle ReflectedRot);

    private readonly record struct FlatWindowProjection(
        FlatCaster Caster,
        Vector2 ScreenPos,
        float Scale,
        bool FlipX,
        int WindowIndex);

    private sealed partial class ViewportCache : IDisposable
    {
        public TimeSpan PreparedAt = TimeSpan.MinValue;
        public bool HasPuddles;
        public bool HasWallTopWindows;
        public bool HasHighWindows;

        public IRenderTexture? PuddleMaskTarget;
        public IRenderTexture? PuddleReflectTarget;
        public IRenderTexture? WallTopWindowMaskTarget;
        public IRenderTexture? WallTopWindowReflectTarget;
        public IRenderTexture? HighWindowMaskTarget;
        public IRenderTexture? HighWindowReflectTarget;

    public void Dispose()
        {
            PuddleMaskTarget?.Dispose();
            PuddleReflectTarget?.Dispose();
            WallTopWindowMaskTarget?.Dispose();
            WallTopWindowReflectTarget?.Dispose();
            HighWindowMaskTarget?.Dispose();
            HighWindowReflectTarget?.Dispose();
        }
    }
}
