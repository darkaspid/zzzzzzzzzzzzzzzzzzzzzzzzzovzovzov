// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Shared.Power.Generator;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Client.Power.Generator;

/// <summary>Client-side exhaust smoke, pixel vibration and a dim running light.</summary>
public sealed partial class GeneratorEffectsSystem : EntitySystem
{
    [Dependency] IOverlayManager _overlay = default!;
    [Dependency] IEyeManager _eye = default!;
    [Dependency] IRobustRandom _random = default!;
    [Dependency] IResourceCache _resource = default!;
    [Dependency] IGameTiming _timing = default!;
    [Dependency] SharedTransformSystem _transform = default!;
    [Dependency] SharedAppearanceSystem _appearance = default!;
    [Dependency] SharedAudioSystem _audio = default!;
    [Dependency] SharedPointLightSystem _light = default!;
    [Dependency] SpriteSystem _sprite = default!;

    private const int MaxParticles = 300;
    private const float Range = 24f;
    private const float Pixel = 1f / EyeManager.PixelsPerMeter;

    private readonly List<Particle> _particles = new();
    private GeneratorParticleOverlay _particleOverlay = default!;
    private static readonly SoundSpecifier Backfire = new SoundPathSpecifier("/Audio/Machines/generator-tug-1-empty.ogg");

    public override void Initialize()
    {
        base.Initialize();
        var sheet = _resource.GetResource<TextureResource>("/Textures/Effects/generator_particles/pixel_fx.png").Texture;
        _particleOverlay = new GeneratorParticleOverlay(_particles, sheet, _eye);
        _overlay.AddOverlay(_particleOverlay);
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _overlay.RemoveOverlay(_particleOverlay);
        _particles.Clear();
    }

    public override void FrameUpdate(float frameTime)
    {
        var eye = _eye.CurrentEye;
        var rot = -eye.Rotation; // screen-space offset -> world-space
        var up = rot.RotateVec(Vector2.UnitY);
        var side = rot.RotateVec(Vector2.UnitX);

        for (var i = _particles.Count - 1; i >= 0; i--)
        {
            var p = _particles[i];
            p.Age += frameTime;
            if (p.Age >= p.Life)
            {
                _particles.RemoveAt(i);
                continue;
            }

            p.Velocity += p.Accel * frameTime;
            p.Position += p.Velocity * frameTime;

            // Rice husks settle on the floor.
            if (p.Floor is { } floor && Vector2.Dot(p.Position, up) < floor)
            {
                p.Position += up * (floor - Vector2.Dot(p.Position, up));
                p.Velocity -= up * Vector2.Dot(p.Velocity, up) * 1.45f;
                p.Velocity *= 0.65f;
            }

            _particles[i] = p;
        }

        var query = EntityQueryEnumerator<GeneratorEffectsComponent, SpriteComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var fx, out var sprite, out var xform))
        {
            if (xform.MapID != eye.Position.MapId)
                continue;

            var pos = _transform.GetWorldPosition(xform);
            if ((pos - eye.Position.Position).LengthSquared() > Range * Range)
                continue;

            _appearance.TryGetData(uid, GeneratorVisuals.Running, out bool running);
            _appearance.TryGetData(uid, GeneratorVisuals.Load, out float load);

            if (!running)
            {
                if (fx.WasRunning)
                {
                    _sprite.SetOffset((uid, sprite), Vector2.Zero);
                    _light.SetEnabled(uid, false);
                }

                fx.WasRunning = false;
                continue;
            }

            var intensity = 0.55f + 0.45f * load;
            var exhaust = pos + rot.RotateVec(fx.Exhaust);
            var map = xform.MapID;
            var floorLevel = Vector2.Dot(pos, up) - 0.45f;

            _light.SetEnabled(uid, true); // no-op if unchanged; restores it after PVS resets

            // A short cough on startup.
            if (!fx.WasRunning)
            {
                for (var i = 0; i < 5; i++)
                {
                    Smoke(map, exhaust, up, side, fx.SmokeColor);
                }

                fx.WasRunning = true;
            }

            for (fx.SmokeAcc += fx.SmokeRate * intensity * frameTime; fx.SmokeAcc >= 1; fx.SmokeAcc--)
            {
                Smoke(map, exhaust, up, side, fx.SmokeColor);
            }

            // Rice husks spill out of the hopper and settle on the floor.
            for (fx.HuskAcc += fx.HuskRate * intensity * frameTime; fx.HuskAcc >= 1; fx.HuskAcc--)
            {
                var velocity = side * _random.NextFloat(-0.7f, 0.5f) + up * _random.NextFloat(0.3f, 1f);
                Add(new Particle(map, ParticleKind.Husk, pos + up * 0.25f - side * 0.23f, velocity, -up * 2.5f,
                    Color.FromHex("#d8c488"), _random.NextFloat(1.2f, 2.2f)) { Floor = floorLevel });
            }

            if (_random.Prob(Math.Min(1f, fx.BackfireRate * frameTime)))
            {
                _audio.PlayEntity(Backfire, Filter.Local(), uid, false, AudioParams.Default.WithVolume(-4).WithPitchScale(0.65f));
                for (var i = 0; i < 3; i++)
                {
                    Smoke(map, exhaust, up, side, Color.FromHex("#3a3a3a"));
                }
            }

            // The body rattles by whole pixels, never by fractions.
            var beat = (int) (_timing.RealTime.TotalSeconds * (10 + fx.Shake * 200)) & 1;
            _sprite.SetOffset((uid, sprite), fx.Shake > 0 ? new Vector2(beat * Pixel, 0) : Vector2.Zero);

            var flicker = fx.Style is GeneratorEffectStyle.Combustion or GeneratorEffectStyle.Biomass
                ? 1f + 0.1f * ((int) (_timing.RealTime.TotalSeconds * 8 + uid.Id) % 3 - 1)
                : 1f;
            _light.SetEnergy(uid, fx.LightEnergy * flicker);
        }
    }

    private void Smoke(MapId map, Vector2 pos, Vector2 up, Vector2 side, Color color)
    {
        var velocity = up * _random.NextFloat(0.3f, 0.45f) + side * _random.NextFloat(-0.15f, 0.02f);
        Add(new Particle(map, ParticleKind.Smoke, pos, velocity, up * 0.02f, color, _random.NextFloat(1.2f, 1.8f)));
    }

    private void Add(Particle particle)
    {
        if (_particles.Count < MaxParticles)
            _particles.Add(particle);
    }
}

internal enum ParticleKind : byte
{
    Smoke,
    Husk,
}

internal record struct Particle(
    MapId Map, ParticleKind Kind, Vector2 Position, Vector2 Velocity, Vector2 Accel, Color Color, float Life)
{
    public float Age;
    public float? Floor;
}

/// <summary>Exhaust and biomass debris are drawn from a small sprite sheet, snapped to the pixel grid.</summary>
internal sealed class GeneratorParticleOverlay(
    List<Particle> particles,
    Texture sheet,
    IEyeManager eye) : Overlay
{
    private const float Pixel = 1f / EyeManager.PixelsPerMeter;

    public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowFOV;

    protected override void Draw(in OverlayDrawArgs args)
    {
        var handle = args.WorldHandle;
        var eyeRotation = eye.CurrentEye.Rotation;
        foreach (var p in particles)
        {
            if (p.Map != args.MapId)
                continue;

            var age = Math.Clamp(p.Age / p.Life, 0f, 0.999f);
            switch (p.Kind)
            {
                case ParticleKind.Smoke:
                    // Opacity drops in steps, the shape changes by frames: no soft gradients.
                    var alpha = age < 0.5f ? 0.75f : age < 0.75f ? 0.5f : 0.25f;
                    Stamp(handle, p.Position, p.Position, eyeRotation, new Vector2i((int) (age * 4) * 12, 0), 12, 12,
                        p.Color.WithAlpha(alpha));
                    break;
                case ParticleKind.Husk:
                    Dot(handle, p.Position, eyeRotation, 2, p.Color);
                    break;
            }
        }
    }

    /// <summary>Rounds a position to the pixel grid of the screen, relative to an anchor.</summary>
    private static Vector2 Snap(Vector2 position, Vector2 anchor, Angle eyeRotation)
    {
        var offset = eyeRotation.RotateVec(position - anchor);
        offset = new Vector2(MathF.Round(offset.X / Pixel), MathF.Round(offset.Y / Pixel)) * Pixel;
        return anchor + (-eyeRotation).RotateVec(offset);
    }

    private void Stamp(DrawingHandleWorld handle, Vector2 position, Vector2 anchor, Angle eyeRotation,
        Vector2i source, int width, int height, Color color)
    {
        var center = Snap(position, anchor, eyeRotation);
        var box = Box2.CenteredAround(center, new Vector2(width, height) * Pixel);
        handle.DrawTextureRectRegion(sheet, new Box2Rotated(box, -eyeRotation, center), color,
            UIBox2.FromDimensions(source, new Vector2(width, height)));
    }

    private static void Dot(DrawingHandleWorld handle, Vector2 position, Angle eyeRotation, int width, Color color)
    {
        var box = Box2.CenteredAround(position, new Vector2(width, 1) * Pixel);
        handle.DrawRect(new Box2Rotated(box, -eyeRotation, position), color);
    }
}
