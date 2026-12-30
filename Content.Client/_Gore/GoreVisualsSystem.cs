using System.Numerics;
using Content.Shared._Gore;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Client._Gore;

/// <summary>Original sprite transform of a flying piece, to put it back after landing.</summary>
[RegisterComponent]
public sealed partial class GoreSpriteComponent : Component
{
    public Vector2 Offset;
    public Vector2 Scale;
    public int Bounces;
    public TimeSpan Squashed;
}

public sealed partial class GoreVisualsSystem : EntitySystem
{
    [Dependency] IGameTiming _timing = default!;
    [Dependency] IOverlayManager _overlays = default!;
    [Dependency] IEyeManager _eye = default!;
    [Dependency] IRobustRandom _random = default!;
    [Dependency] SpriteSystem _sprite = default!;
    [Dependency] TransformSystem _transform = default!;

    /// <summary>One SS14 pixel in world tiles (32x32 sprites).</summary>
    public const float Pixel = 1f / 32f;

    /// <summary>Spatial chunk size (in tiles) for fast rendering of permanent landed blood.</summary>
    public const int ChunkTiles = 8;

    /// <summary>Blood dries and darkens over 3 minutes, but is NOT deleted.</summary>
    public const float DryTime = 180f;

    /// <summary>Optional soft safety cap for extreme rounds (0 = completely unlimited).</summary>
    private const int MaxLandedDrops = 0;

    /// <summary>Droplet currently flying through the air.</summary>
    public sealed class AirDrop
    {
        public MapId Map;
        public Vector2 Position;
        public Vector2 Velocity;
        public float Height;
        public float Lift;
        public byte SizePx;
        public Color Color;
    }

    /// <summary>Permanent pixel-art blood mark snapped to the 32x32 grid.</summary>
    public sealed class LandedDrop
    {
        public Vector2 Position;
        public Color Color;
        public TimeSpan LandedAt;
        public byte Shape;
        public byte Flip;
        public bool Vertical;
    }

    private sealed class Spurt
    {
        public GoreSprayEvent Data = default!;
        public EntityUid Follow;
        public int Left;
        public float Wait;
    }

    public readonly List<AirDrop> AirDrops = new();
    public readonly Dictionary<(MapId Map, Vector2i Chunk), List<LandedDrop>> GroundChunks = new();
    private int _landedCount;
    private readonly List<Spurt> _spurts = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeNetworkEvent<GoreSprayEvent>(OnSpray);
        SubscribeLocalEvent<GoreSpriteComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<GoreFlightComponent, ComponentRemove>(OnLanded);
        _overlays.AddOverlay(new GoreGroundOverlay(this, EntityManager, _timing));
        _overlays.AddOverlay(new GoreAirOverlay(this));
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _overlays.RemoveOverlay<GoreGroundOverlay>();
        _overlays.RemoveOverlay<GoreAirOverlay>();
        AirDrops.Clear();
        GroundChunks.Clear();
        _landedCount = 0;
        _spurts.Clear();
    }

    private void OnSpray(GoreSprayEvent ev)
    {
        if (ev.Pulses > 0)
        {
            if (GetEntity(ev.Follow) is { Valid: true } follow)
                _spurts.Add(new Spurt { Data = ev, Follow = follow, Left = ev.Pulses });
            return;
        }

        var coords = GetCoordinates(ev.Origin);
        if (coords.IsValid(EntityManager))
            Emit(_transform.ToMapCoordinates(coords), ev.Direction, ev.Color, ev.Count, ev.Force, ev.Height);
    }

    private void Emit(MapCoordinates origin, Vector2 direction, Color color, int count, float force, float height)
    {
        var hasDir = direction.LengthSquared() > 0.001f;
        var normDir = hasDir ? Vector2.Normalize(direction) : Vector2.Zero;

        for (var i = 0; i < count; i++)
        {
            // Three-tier distribution: heavy close-range globs, medium arc drops, and fine spray mist.
            var roll = _random.NextFloat();
            float scatterMag;
            float biasMag;
            byte sizePx;

            if (roll < 0.22f)
            {
                // Heavy close-range core splatters
                scatterMag = _random.NextFloat(0.03f, 0.25f);
                biasMag = _random.NextFloat(0.05f, 0.35f);
                sizePx = 3;
            }
            else if (roll < 0.55f)
            {
                // Medium droplets
                scatterMag = _random.NextFloat(0.08f, 0.42f);
                biasMag = _random.NextFloat(0.15f, 0.65f);
                sizePx = 2;
            }
            else
            {
                // Fine fast mist
                scatterMag = _random.NextFloat(0.18f, 0.72f);
                biasMag = _random.NextFloat(0.25f, 1.05f);
                sizePx = 1;
            }

            var scatter = _random.NextAngle().ToVec() * scatterMag;
            var bias = hasDir ? normDir * biasMag : Vector2.Zero;

            // Darken core globs slightly more so splatters have natural depth.
            var maxShade = sizePx >= 3 ? 0.78f : 0.96f;
            var shade = _random.NextFloat(0.50f, maxShade);
            var dropColor = new Color(
                Math.Clamp(color.R * shade, 0f, 1f),
                Math.Clamp(color.G * shade, 0f, 1f),
                Math.Clamp(color.B * shade, 0f, 1f),
                1f);

            AirDrops.Add(new AirDrop
            {
                Map = origin.MapId,
                Position = origin.Position,
                Velocity = (scatter + bias) * force,
                Height = height,
                Lift = _random.NextFloat(0.12f, 0.65f) * force,
                SizePx = sizePx,
                Color = dropColor,
            });
        }
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (!_timing.IsFirstTimePredicted)
            return;

        for (var i = _spurts.Count - 1; i >= 0; i--)
        {
            var spurt = _spurts[i];
            spurt.Wait -= frameTime;
            if (spurt.Wait > 0f)
                continue;

            if (spurt.Left-- <= 0 || TerminatingOrDeleted(spurt.Follow))
            {
                _spurts.RemoveAt(i);
                continue;
            }

            // Heartbeat: every spurt is weaker and comes a little later than the previous one.
            var strength = (spurt.Left + 2f) / (spurt.Data.Pulses + 2f);
            spurt.Wait = 0.40f + (1f - strength) * 0.5f + _random.NextFloat(-0.06f, 0.08f);
            Emit(_transform.GetMapCoordinates(spurt.Follow), spurt.Data.Direction, spurt.Data.Color,
                (int) (spurt.Data.Count * strength) + 3, spurt.Data.Force * strength, spurt.Data.Height * strength);
        }
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        var now = _timing.CurTime;

        for (var i = AirDrops.Count - 1; i >= 0; i--)
        {
            var drop = AirDrops[i];
            drop.Position += drop.Velocity * frameTime;
            drop.Velocity *= MathF.Exp(-1.6f * frameTime); // air drag
            drop.Lift -= GoreFlightComponent.Gravity * frameTime;
            drop.Height += drop.Lift * frameTime;

            if (drop.Height > 0f)
                continue;

            AddLandedDrop(drop, now);
            AirDrops.RemoveAt(i);
        }

        var added = new List<EntityUid>();
        var query = EntityQueryEnumerator<GoreFlightComponent, SpriteComponent>();
        while (query.MoveNext(out var uid, out _, out _))
            added.Add(uid);

        foreach (var uid in added)
            Animate(uid);
    }

    private void AddLandedDrop(AirDrop drop, TimeSpan now)
    {
        if (MaxLandedDrops > 0 && _landedCount >= MaxLandedDrops)
            return;

        // Snap strictly to the 32x32 pixel grid so decals look native to pixel art.
        var snapped = new Vector2(
            MathF.Floor(drop.Position.X / Pixel) * Pixel,
            MathF.Floor(drop.Position.Y / Pixel) * Pixel);

        var speed = drop.Velocity.Length();
        var vertical = MathF.Abs(drop.Velocity.Y) > MathF.Abs(drop.Velocity.X);

        byte shape;
        if (drop.SizePx >= 3)
            shape = (byte) _random.Next(5, 7); // chunky 3x3 / 4x3 irregular splatter pool
        else if (speed > 2.8f && _random.Prob(0.55f))
            shape = 4; // elongated directional streak
        else if (drop.SizePx == 2)
            shape = (byte) _random.Next(1, 4); // 2x2 blob, L-shape, or small cross cluster
        else
            shape = (byte) (_random.Prob(0.25f) ? 1 : 0); // mostly 1x1 crisp specks

        var landed = new LandedDrop
        {
            Position = snapped,
            Color = drop.Color,
            LandedAt = now,
            Shape = shape,
            Flip = (byte) _random.Next(0, 4),
            Vertical = vertical,
        };

        var chunkKey = (drop.Map, GetChunk(snapped));
        if (!GroundChunks.TryGetValue(chunkKey, out var list))
        {
            list = new List<LandedDrop>(32);
            GroundChunks[chunkKey] = list;
        }

        list.Add(landed);
        _landedCount++;
    }

    public static Vector2i GetChunk(Vector2 worldPos)
    {
        return new Vector2i(
            (int) MathF.Floor(worldPos.X / ChunkTiles),
            (int) MathF.Floor(worldPos.Y / ChunkTiles));
    }

    private void Animate(EntityUid uid)
    {
        var flight = Comp<GoreFlightComponent>(uid);
        var sprite = Comp<SpriteComponent>(uid);

        if (!TryComp<GoreSpriteComponent>(uid, out var visual))
        {
            visual = AddComp<GoreSpriteComponent>(uid);
            visual.Offset = sprite.Offset;
            visual.Scale = sprite.Scale;
        }

        if (visual.Bounces != flight.Bounces)
        {
            visual.Bounces = flight.Bounces;
            visual.Squashed = _timing.RealTime;
        }

        var height = flight.HeightAt(_timing.CurTime);
        // The offset is in the sprite's own rotating frame, "up" has to stay up on the screen.
        var up = (-_transform.GetWorldRotation(uid) - _eye.CurrentEye.Rotation).RotateVec(new Vector2(0f, height * 0.7f));
        _sprite.SetOffset((uid, sprite), visual.Offset + up);

        var squash = MathF.Max(0f, 1f - (float) (_timing.RealTime - visual.Squashed).TotalSeconds / 0.14f);
        var near = 1f + height * 0.14f;
        _sprite.SetScale((uid, sprite), visual.Scale * new Vector2(near + squash * 0.2f, near - squash * 0.2f));
    }

    private void OnLanded(Entity<GoreFlightComponent> ent, ref ComponentRemove args)
    {
        if (!TerminatingOrDeleted(ent))
            RemComp<GoreSpriteComponent>(ent);
    }

    private void OnShutdown(Entity<GoreSpriteComponent> ent, ref ComponentShutdown args)
    {
        if (TerminatingOrDeleted(ent) || !TryComp<SpriteComponent>(ent, out var sprite))
            return;

        _sprite.SetOffset((ent.Owner, sprite), ent.Comp.Offset);
        _sprite.SetScale((ent.Owner, sprite), ent.Comp.Scale);
    }
}

/// <summary>Pixel-art shadows of flying pieces and permanent pixel-snapped blood splatters.</summary>
public sealed class GoreGroundOverlay : Overlay
{
    private readonly GoreVisualsSystem _system;
    private readonly IEntityManager _entities;
    private readonly IGameTiming _timing;

    public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowEntities;

    public GoreGroundOverlay(GoreVisualsSystem system, IEntityManager entities, IGameTiming timing)
    {
        _system = system;
        _entities = entities;
        _timing = timing;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        var handle = args.WorldHandle;
        handle.SetTransform(Matrix3x2.Identity);

        var bounds = args.WorldBounds.CalcBoundingBox();
        var minChunk = GoreVisualsSystem.GetChunk(bounds.BottomLeft);
        var maxChunk = GoreVisualsSystem.GetChunk(bounds.TopRight);
        var now = _timing.CurTime;

        for (var cx = minChunk.X; cx <= maxChunk.X; cx++)
        {
            for (var cy = minChunk.Y; cy <= maxChunk.Y; cy++)
            {
                if (!_system.GroundChunks.TryGetValue((args.MapId, new Vector2i(cx, cy)), out var list))
                    continue;

                for (var i = 0; i < list.Count; i++)
                {
                    var drop = list[i];
                    if (!bounds.Contains(drop.Position))
                        continue;

                    // Dried blood darkens subtly over time, never fades out or disappears.
                    var age = (float) (now - drop.LandedAt).TotalSeconds;
                    var dry = Math.Clamp(age / GoreVisualsSystem.DryTime, 0f, 1f);
                    var darken = 1f - dry * 0.32f;
                    var color = new Color(
                        drop.Color.R * darken,
                        drop.Color.G * (darken * (1f - dry * 0.1f)),
                        drop.Color.B * (darken * (1f - dry * 0.1f)),
                        0.93f);

                    DrawSplatter(handle, drop, color);
                }
            }
        }

        // Pixel-art stepped shadow under flying limbs instead of a smooth vector circle.
        var transform = _entities.System<TransformSystem>();
        var query = _entities.EntityQueryEnumerator<GoreFlightComponent, TransformComponent>();
        while (query.MoveNext(out _, out var flight, out var xform))
        {
            if (xform.MapID != args.MapId)
                continue;

            var height = flight.HeightAt(now);
            var pos = transform.GetWorldPosition(xform);
            var p = GoreVisualsSystem.Pixel;
            var alpha = 0.4f / (1f + height * 0.9f);
            var shadow = Color.Black.WithAlpha(alpha);
            var halfW = MathF.Max(2f, MathF.Round(6f / (1f + height * 0.5f))) * p;
            var halfH = MathF.Max(1f, MathF.Round(3f / (1f + height * 0.5f))) * p;

            var sx = MathF.Floor(pos.X / p) * p;
            var sy = MathF.Floor(pos.Y / p) * p;
            handle.DrawRect(new Box2(sx - halfW, sy - halfH + p, sx + halfW, sy + halfH - p), shadow);
            handle.DrawRect(new Box2(sx - halfW + p, sy - halfH, sx + halfW - p, sy + halfH), shadow);
        }
    }

    private static void DrawSplatter(DrawingHandleWorld handle, GoreVisualsSystem.LandedDrop drop, Color color)
    {
        const float p = GoreVisualsSystem.Pixel;
        var x = drop.Position.X;
        var y = drop.Position.Y;

        switch (drop.Shape)
        {
            case 0: // 1x1 crisp pixel speck
                handle.DrawRect(new Box2(x, y, x + p, y + p), color);
                break;

            case 1: // 2x2 compact droplet
                handle.DrawRect(new Box2(x, y, x + p * 2, y + p * 2), color);
                break;

            case 2: // 3-pixel irregular L-splatter
            {
                var dx = (drop.Flip & 1) == 0 ? p : -p;
                var dy = (drop.Flip & 2) == 0 ? p : -p;
                handle.DrawRect(new Box2(x, y, x + p, y + p), color);
                handle.DrawRect(new Box2(x + dx, y, x + dx + p, y + p), color);
                handle.DrawRect(new Box2(x, y + dy, x + p, y + dy + p), color);
                break;
            }

            case 3: // 2x2 core + offset satellite pixel
            {
                handle.DrawRect(new Box2(x, y, x + p * 2, y + p * 2), color);
                var sx = (drop.Flip & 1) == 0 ? x + p * 2 : x - p;
                var sy = (drop.Flip & 2) == 0 ? y + p : y;
                handle.DrawRect(new Box2(sx, sy, sx + p, sy + p), color);
                break;
            }

            case 4: // elongated 3x1 directional streak
            {
                if (drop.Vertical)
                    handle.DrawRect(new Box2(x, y - p, x + p, y + p * 2), color);
                else
                    handle.DrawRect(new Box2(x - p, y, x + p * 2, y + p), color);
                break;
            }

            case 5: // chunky 3x3 cross-like splatter blob
            {
                handle.DrawRect(new Box2(x - p, y, x + p * 2, y + p), color);
                handle.DrawRect(new Box2(x, y - p, x + p, y + p * 2), color);
                var sx = (drop.Flip & 1) == 0 ? x + p : x - p;
                var sy = (drop.Flip & 2) == 0 ? y + p : y - p;
                handle.DrawRect(new Box2(sx, sy, sx + p, sy + p), color);
                break;
            }

            default: // chunky irregular 4x3 pool glob
            {
                var w = drop.Vertical ? p * 3 : p * 4;
                var h = drop.Vertical ? p * 4 : p * 3;
                handle.DrawRect(new Box2(x - p, y, x - p + w, y + h - p), color);
                handle.DrawRect(new Box2(x, y - p, x + w - p * 2, y + h), color);
                break;
            }
        }
    }
}

/// <summary>Pixel-art droplets still in the air, above everything.</summary>
public sealed class GoreAirOverlay : Overlay
{
    private readonly GoreVisualsSystem _system;

    public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowFOV;

    public GoreAirOverlay(GoreVisualsSystem system)
    {
        _system = system;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        var handle = args.WorldHandle;
        handle.SetTransform(Matrix3x2.Identity);
        var up = (-(args.Viewport.Eye?.Rotation ?? Angle.Zero)).RotateVec(Vector2.UnitY);
        const float p = GoreVisualsSystem.Pixel;

        for (var i = 0; i < _system.AirDrops.Count; i++)
        {
            var drop = _system.AirDrops[i];
            if (drop.Map != args.MapId)
                continue;

            var pos = drop.Position + up * drop.Height * 0.7f;
            var px = MathF.Floor(pos.X / p) * p;
            var py = MathF.Floor(pos.Y / p) * p;
            var size = Math.Min(drop.SizePx, (byte) 2) * p;

            // Main pixel drop
            handle.DrawRect(new Box2(px, py, px + size, py + size), drop.Color);

            // Fast droplets get a crisp 1-pixel trailing speck
            var vel = drop.Velocity + up * drop.Lift * 0.7f;
            if (vel.LengthSquared() > 4f)
            {
                var tail = pos - Vector2.Normalize(vel) * p * 1.5f;
                var tx = MathF.Floor(tail.X / p) * p;
                var ty = MathF.Floor(tail.Y / p) * p;
                handle.DrawRect(new Box2(tx, ty, tx + p, ty + p), drop.Color.WithAlpha(0.75f));
            }
        }
    }
}