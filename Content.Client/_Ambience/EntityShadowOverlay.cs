using System.Numerics;
using Content.Client.Graphics;
using Content.Shared._Ambience;
using Content.Shared.Examine;
using Content.Shared.Physics;
using Content.Shared.Stealth.Components;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Configuration;
using Robust.Shared.Containers;
using Robust.Shared.Enums;
using Robust.Shared.Graphics.RSI;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Timing;
using DrawDepth = Content.Shared.DrawDepth.DrawDepth;

namespace Content.Client._Ambience;

/// <summary>
/// Physically grounded per-lamp silhouette shadows with ambient light washout,
/// distance-based penumbra softness, smooth flashlight cones, directional contact AO, and wall clipping.
/// </summary>
public sealed partial class EntityShadowOverlay : Overlay
{
    [Dependency] private readonly IClyde _clyde = default!;
    [Dependency] private readonly IConfigurationManager _config = default!;
    [Dependency] private readonly IEntityManager _entities = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowEntities;

    // 3D heights in tiles for perspective projection: L = dist * objH / (lampH - objH).
    private const float LampHeight = 2.65f;
    private const float MobHeight = 1.05f;
    private const float PropHeight = 0.55f;
    private const float LyingHeight = 0.22f;
    private const float MaxShadowLength = 1.65f;
    private const float MaxLightSearchMargin = 14f;
    private const int MaxLightsPerCaster = 5;

    // Pass 0: contact AO, Pass 1: crisp/close penumbra, Pass 2: medium penumbra, Pass 3: soft/far penumbra.
    private static readonly float[] Blurs = { 1.35f, 0.65f, 1.45f, 2.55f };

    // Subtle cool-dark shadow tint looks much richer than flat pure black.
    private static readonly Color ShadowTint = new(0.015f, 0.020f, 0.038f, 1f);

    private readonly ExamineSystemShared _examine;
    private readonly EntityLookupSystem _lookup;
    private readonly SharedTransformSystem _transform;
    private readonly SharedContainerSystem _containers;
    private readonly SharedPhysicsSystem _physics;
    private readonly SharedMapSystem _mapSystem;

    private readonly HashSet<Entity<SpriteComponent>> _casters = new(128);
    private readonly HashSet<Entity<PointLightComponent>> _lightEntities = new(64);
    private readonly List<LightData> _lights = new(64);
    private readonly List<BestLight> _bestLights = new(MaxLightsPerCaster);
    private readonly List<Cast>[] _passes = { new(128), new(128), new(128), new(128) };
    private readonly Dictionary<(EntityUid, EntityUid), (bool Visible, TimeSpan Until)> _visibility = new(512);
    private readonly Dictionary<(EntityUid, int), (float Dist, TimeSpan Until)> _wallClips = new(512);
    private readonly OverlayResourceCache<Resources> _resources = new();

    private bool _enabled;
    private float _strength = 1f;

    private readonly record struct LightData(
        EntityUid Uid,
        Vector2 Position,
        float Radius,
        float Energy,
        Vector2? ConeForward);

    private readonly record struct BestLight(
        float Weight,
        Vector2 Position,
        float Radius,
        float ConeFactor);

    private readonly record struct Cast(
        Entity<SpriteComponent> Entity,
        Vector2 Position,
        Angle Rotation,
        Vector2 Direction,
        float Length,
        float Alpha,
        bool IsMob,
        bool Lying);

    public EntityShadowOverlay(ExamineSystemShared examine)
    {
        IoCManager.InjectDependencies(this);
        _examine = examine;
        _lookup = _entities.System<EntityLookupSystem>();
        _transform = _entities.System<SharedTransformSystem>();
        _containers = _entities.System<SharedContainerSystem>();
        _physics = _entities.System<SharedPhysicsSystem>();
        _mapSystem = _entities.System<SharedMapSystem>();

        _config.OnValueChanged(AmbienceCVars.Shadows, OnEnabledChanged, true);
        _config.OnValueChanged(AmbienceCVars.ShadowStrength, OnStrengthChanged, true);
    }

    private void OnEnabledChanged(bool value) => _enabled = value;
    private void OnStrengthChanged(float value) => _strength = Math.Clamp(value, 0f, 2f);

    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        return _enabled && _strength > 0.01f && args.Viewport.Eye is { DrawLight: true };
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        var viewport = args.Viewport;
        if (viewport.Eye is not { } eye)
            return;

        Collect(args.MapId, args.WorldBounds);

        var res = _resources.GetForViewport(viewport, static _ => new Resources());
        if (res.Target?.Size != viewport.Size)
        {
            res.Target?.Dispose();
            res.Blur?.Dispose();
            var format = new RenderTargetFormatParameters(RenderTargetColorFormat.Rgba8Srgb);
            res.Target = _clyde.CreateRenderTarget(viewport.Size, format, name: "entity-shadows");
            res.Blur = _clyde.CreateRenderTarget(viewport.Size, format, name: "entity-shadows-blur");
        }

        var handle = args.WorldHandle;
        var bounds = args.WorldBounds;
        var blitColor = ShadowTint.WithAlpha(Math.Clamp(_strength, 0f, 1.85f));

        for (var pass = 0; pass < _passes.Length; pass++)
        {
            if (_passes[pass].Count == 0)
                continue;

            var index = pass;
            var target = res.Target!;
            handle.RenderInRenderTarget(
                target,
                () =>
                {
                    var toTarget = target.GetWorldToLocalMatrix(eye, viewport.RenderScale);
                    var list = _passes[index];
                    for (var i = 0; i < list.Count; i++)
                    {
                        var cast = list[i];
                        if (index == 0)
                            DrawContact(handle, toTarget, cast, eye.Rotation);
                        else
                            DrawSilhouette(handle, toTarget, cast, eye.Rotation);
                    }
                },
                Color.Transparent);

            _clyde.BlurRenderTarget(viewport, target, res.Blur!, eye, Blurs[index]);

            handle.SetTransform(Matrix3x2.Identity);
            handle.DrawTextureRect(target.Texture, bounds, blitColor);
        }
    }

    private void Collect(MapId map, Box2Rotated bounds)
    {
        var area = bounds.CalcBoundingBox().Enlarged(2f);
        var now = _timing.RealTime;

        for (var i = 0; i < _passes.Length; i++)
            _passes[i].Clear();

        if (_visibility.Count > 8192)
            _visibility.Clear();
        if (_wallClips.Count > 8192)
            _wallClips.Clear();

        // Read map ambient luminance so shadows wash out realistically in daylight/bright maps.
        var mapAmbient = 0.04f;
        if (_mapSystem.TryGetMap(map, out var mapUid) &&
            _entities.TryGetComponent(mapUid, out MapLightComponent? mapLight))
        {
            var c = mapLight.AmbientLightColor;
            mapAmbient = MathF.Max(0.04f, (0.299f * c.R + 0.587f * c.G + 0.114f * c.B) * 1.4f);
        }

        // Spatial lookup for nearby lights (includes anchored wall lamps via LookupFlags.Uncontained).
        _lights.Clear();
        _lightEntities.Clear();
        _lookup.GetEntitiesIntersecting(map, area.Enlarged(MaxLightSearchMargin), _lightEntities, LookupFlags.Uncontained);

        foreach (var (uid, light) in _lightEntities)
        {
            if (!light.Enabled || !light.CastShadows || light.ContainerOccluded || light.Radius < 1.4f || light.Energy <= 0.05f)
                continue;

            var xform = _entities.GetComponent<TransformComponent>(uid);
            if (xform.MapID != map)
                continue;

            var position = _transform.GetWorldPosition(xform);
            if (!area.Enlarged(light.Radius).Contains(position))
                continue;

            var perceivedEnergy = light.Energy * Math.Clamp(
                0.299f * light.Color.R + 0.587f * light.Color.G + 0.114f * light.Color.B,
                0.35f,
                1.2f);

            Vector2? cone = light.MaskAutoRotate ? _transform.GetWorldRotation(xform).ToWorldVec() : null;
            _lights.Add(new LightData(uid, position, light.Radius, perceivedEnergy, cone));
        }

        _casters.Clear();
        _lookup.GetEntitiesIntersecting(map, area, _casters);

        foreach (var ent in _casters)
        {
            var sprite = ent.Comp;
            if (!sprite.Visible || sprite.Color.A < 0.6f || sprite.ContainerOccluded
                || sprite.DrawDepth < (int) DrawDepth.SmallMobs
                || sprite.DrawDepth is (int) DrawDepth.Walls or (int) DrawDepth.WallTops
                    or (int) DrawDepth.WallMountedItems or (int) DrawDepth.Doors
                || _containers.IsEntityInContainer(ent)
                || _entities.TryGetComponent(ent, out OccluderComponent? occluder) && occluder.Enabled
                || _entities.TryGetComponent(ent, out PointLightComponent? lamp) && lamp.Enabled
                || _entities.TryGetComponent(ent, out StealthComponent? stealth) && stealth.Enabled)
                continue;

            var isMob = sprite.DrawDepth is (int) DrawDepth.Mobs or (int) DrawDepth.SmallMobs;
            var lying = isMob && IsLying(sprite);
            var (position, rotation) = _transform.GetWorldPositionRotation(ent);

            // Staggered cache jitter (0..80ms) prevents frame spikes when many caches expire together.
            var jitter = TimeSpan.FromMilliseconds((ent.Owner.Id * 37) & 63);

            _bestLights.Clear();
            var totalLightEnergy = mapAmbient;
            var dominantDir = Vector2.Zero;
            var dominantWeight = 0f;

            for (var li = 0; li < _lights.Count; li++)
            {
                var light = _lights[li];
                var delta = position - light.Position;
                var distance = delta.Length();
                if (distance >= light.Radius || distance < 0.12f || light.Uid == ent.Owner)
                    continue;

                var dir = delta / distance;
                var coneFactor = 1f;
                if (light.ConeForward is { } forward)
                {
                    var dot = Vector2.Dot(forward, dir);
                    if (dot < 0.52f)
                        continue;

                    // Smooth angular penumbra for flashlight cones.
                    coneFactor = SmoothStep(0.52f, 0.82f, dot);
                }

                var falloff = 1f - distance / light.Radius;
                var weight = light.Energy * falloff * falloff * coneFactor;
                if (weight <= 0.03f)
                    continue;

                var key = (ent.Owner, light.Uid);
                if (!_visibility.TryGetValue(key, out var cached) || cached.Until < now)
                {
                    // Offset start toward caster so wall-mounted lights aren't blocked by their own wall.
                    var rayStart = light.Position + dir * MathF.Min(0.65f, distance * 0.45f);
                    var visible = _examine.InRangeUnOccluded(
                        new MapCoordinates(rayStart, map),
                        new MapCoordinates(position, map),
                        light.Radius + 0.5f,
                        null);
                    cached = (visible, now + TimeSpan.FromMilliseconds(220) + jitter);
                    _visibility[key] = cached;
                }

                if (!cached.Visible)
                    continue;

                totalLightEnergy += weight;
                if (weight > dominantWeight)
                {
                    dominantWeight = weight;
                    dominantDir = dir;
                }

                if (_bestLights.Count == MaxLightsPerCaster && weight <= _bestLights[^1].Weight)
                    continue;

                var insertAt = _bestLights.Count;
                for (var i = 0; i < _bestLights.Count; i++)
                {
                    if (weight > _bestLights[i].Weight)
                    {
                        insertAt = i;
                        break;
                    }
                }

                if (insertAt < MaxLightsPerCaster)
                {
                    _bestLights.Insert(insertAt, new BestLight(weight, light.Position, light.Radius, coneFactor));
                    if (_bestLights.Count > MaxLightsPerCaster)
                        _bestLights.RemoveAt(MaxLightsPerCaster);
                }
            }

            // Contact AO shadow: grounded under light, subtly offset away from dominant light.
            var contactAlpha = Math.Clamp(0.16f + MathF.Min(totalLightEnergy, 1.2f) * 0.14f, 0.14f, 0.34f);
            _passes[0].Add(new Cast(ent, position, rotation, dominantDir, 0f, contactAlpha, isMob, lying));

            if (_bestLights.Count == 0)
                continue;

            var objH = lying ? LyingHeight : isMob ? MobHeight : PropHeight;
            var maxLen = lying ? 0.42f : MaxShadowLength;
            var heightFactor = objH / MathF.Max(LampHeight - objH, 0.35f);

            for (var bi = 0; bi < _bestLights.Count; bi++)
            {
                var light = _bestLights[bi];
                var delta = position - light.Position;
                var dist = delta.Length();
                if (dist < 0.001f)
                    continue;

                var dir = delta / dist;
                var projectedLen = Math.Clamp(dist * heightFactor, 0.18f, maxLen);

                // Clip shadow against solid occluding walls along dir (cached per 22.5-degree sector).
                var sector = (int) MathF.Round(MathF.Atan2(dir.Y, dir.X) / (MathF.PI / 8f));
                var clipKey = (ent.Owner, sector);
                if (!_wallClips.TryGetValue(clipKey, out var clip) || clip.Until < now)
                {
                    var maxDist = MaxShadowLength;
                    var ray = new CollisionRay(position, dir, (int) CollisionGroup.Impassable);
                    foreach (var hit in _physics.IntersectRay(map, ray, MaxShadowLength, ent.Owner))
                    {
                        if (_entities.TryGetComponent(hit.HitEntity, out OccluderComponent? occ) && occ.Enabled)
                        {
                            maxDist = hit.Distance;
                            break;
                        }
                    }

                    clip = (maxDist, now + TimeSpan.FromMilliseconds(200) + jitter);
                    _wallClips[clipKey] = clip;
                }

                var finalLen = MathF.Min(projectedLen, MathF.Max(clip.Dist, 0.14f));

                // Physical light washout: multiple lights soften each other's shadows; single lamp casts deep shadow.
                var distFade = SmoothStep(1.0f, 0.72f, dist / light.Radius);
                var contrast = light.Weight / (totalLightEnergy + 0.18f);
                var alpha = Math.Clamp(contrast * 0.56f * distFade, 0.025f, 0.44f);
                if (alpha < 0.03f)
                    continue;

                // Penumbra softness bucket: closer/shorter shadows are crisper; far/stretched shadows are softer.
                var softness = projectedLen * 0.50f + (dist / light.Radius) * 0.55f;
                var passIndex = softness < 0.52f ? 1 : softness < 0.92f ? 2 : 3;

                _passes[passIndex].Add(new Cast(ent, position, rotation, dir, finalLen, alpha, isMob, lying));
            }
        }
    }

    private static bool IsLying(SpriteComponent sprite)
    {
        return MathF.Abs(MathF.Sin((float) sprite.Rotation.Theta)) > 0.7f;
    }

    private static float SmoothStep(float edge0, float edge1, float x)
    {
        var t = Math.Clamp((x - edge0) / (edge1 - edge0), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    private void DrawContact(DrawingHandleWorld handle, Matrix3x2 toTarget, Cast cast, Angle eyeRotation)
    {
        var spriteScale = cast.Entity.Comp.Scale;
        var scaleAvg = Math.Clamp((MathF.Abs(spriteScale.X) + MathF.Abs(spriteScale.Y)) * 0.5f, 0.5f, 2.0f);

        var up = (-eyeRotation).RotateVec(Vector2.UnitY);
        var scaleX = (cast.Lying ? 0.40f : cast.IsMob ? 0.27f : 0.23f) * scaleAvg;
        var scaleY = (cast.Lying ? 0.17f : cast.IsMob ? 0.11f : 0.10f) * scaleAvg;
        var offsetY = (cast.Lying ? 0.10f : cast.IsMob ? 0.41f : 0.15f) * scaleAvg;

        // Subtle directional AO shift away from the strongest light source.
        var aoShift = cast.Direction * 0.04f;

        var shape = Matrix3x2.CreateScale(scaleX, scaleY)
            * Matrix3x2.CreateRotation((float) (-eyeRotation).Theta)
            * Matrix3x2.CreateTranslation(cast.Position - up * offsetY + aoShift);

        handle.SetTransform(shape * toTarget);
        handle.DrawCircle(Vector2.Zero, 1f, Color.White.WithAlpha(cast.Alpha));
    }

    private void DrawSilhouette(DrawingHandleWorld handle, Matrix3x2 toTarget, Cast cast, Angle eyeRotation)
    {
        var sprite = cast.Entity.Comp;
        var screenAngle = (cast.Rotation + eyeRotation).Reduced().FlipPositive();
        var cardinal = screenAngle.GetCardinalDir().ToAngle();

        var footY = cast.Lying ? -0.14f : cast.IsMob ? -0.43f : -0.14f;
        var up = (-eyeRotation).RotateVec(Vector2.UnitY);
        var anchor = cast.Position + up * footY;

        // Feet-pivot projection:
        // 1) Shift sprite up so soles sit at (0,0)
        // 2) Stretch/squash shadow length along local +Y
        // 3) Rotate local +Y to align with cast.Direction
        // 4) Place soles at world anchor
        var dirAngle = MathF.Atan2(cast.Direction.Y, cast.Direction.X) - MathF.PI / 2f;
        var shadowMatrix = Matrix3x2.CreateTranslation(0f, -footY)
            * Matrix3x2.CreateScale(1f, cast.Length)
            * Matrix3x2.CreateRotation(dirAngle)
            * Matrix3x2.CreateTranslation(anchor);

        var spriteMatrix = Matrix3x2.CreateScale(sprite.Scale)
            * Matrix3x2.CreateRotation((float) sprite.Rotation.Theta)
            * Matrix3x2.CreateTranslation(sprite.Offset);

        var drawColor = Color.White.WithAlpha(cast.Alpha);

        foreach (var iLayer in sprite.AllLayers)
        {
            if (iLayer is not SpriteComponent.Layer layer || !layer.Visible || layer.Blank
                || layer.Color.A < 0.5f || layer.CopyToShaderParameters != null)
                continue;

            var texture = layer.Texture;
            var turn = 0f;

            if (layer.State.IsValid && layer.ActualRsi is { } rsi && rsi.TryGetState(layer.State, out var state))
            {
                var direction = RsiDirection.South;
                if (state.RsiDirections != RsiDirectionType.Dir1)
                {
                    direction = screenAngle.GetCardinalDir() switch
                    {
                        Direction.North => RsiDirection.North,
                        Direction.East => RsiDirection.East,
                        Direction.West => RsiDirection.West,
                        _ => RsiDirection.South,
                    };
                }

                var frames = state.GetFrames(direction);
                texture = frames[Math.Clamp(layer.AnimationFrame, 0, frames.Length - 1)];

                if (!sprite.NoRotation)
                {
                    turn = (float) (state.RsiDirections == RsiDirectionType.Dir1
                        ? screenAngle.Theta
                        : (screenAngle - cardinal).Theta);
                }
            }
            else if (!sprite.NoRotation)
            {
                turn = (float) screenAngle.Theta;
            }

            if (texture == null)
                continue;

            var local = Matrix3x2.CreateScale(layer.Scale)
                * Matrix3x2.CreateRotation((float) layer.Rotation.Theta)
                * Matrix3x2.CreateTranslation(layer.Offset)
                * spriteMatrix
                * Matrix3x2.CreateRotation(turn);

            handle.SetTransform(local * shadowMatrix * toTarget);
            var half = (Vector2) texture.Size / EyeManager.PixelsPerMeter / 2f;
            handle.DrawTextureRectRegion(texture, new Box2(-half, half), drawColor);
        }
    }

    protected override void DisposeBehavior()
    {
        _config.UnsubValueChanged(AmbienceCVars.Shadows, OnEnabledChanged);
        _config.UnsubValueChanged(AmbienceCVars.ShadowStrength, OnStrengthChanged);
        _resources.Dispose();
        base.DisposeBehavior();
    }

    private sealed class Resources : IDisposable
    {
        public IRenderTexture? Target;
        public IRenderTexture? Blur;

        public void Dispose()
        {
            Target?.Dispose();
            Blur?.Dispose();
        }
    }
}