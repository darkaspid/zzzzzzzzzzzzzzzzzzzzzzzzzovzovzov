using System.Numerics;
using Content.Shared._Ambience;
using Content.Shared.Examine;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.Configuration;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._Ambience;

/// <summary>
/// Tracks lighting, spatial enclosure, eye dark-adaptation, and psychological dread around the local player,
/// driving an always-on filmic & horror post-processing shader overlay.
/// </summary>
public sealed partial class HorrorAtmosphereSystem : EntitySystem
{
    [Dependency] private readonly IConfigurationManager _config = default!;
    [Dependency] private readonly IOverlayManager _overlays = default!;
    [Dependency] private readonly IPlayerManager _player = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IPrototypeManager _prototypes = default!;
    [Dependency] private readonly ExamineSystemShared _examine = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly SharedMapSystem _mapSystem = default!;

    private const float CheckInterval = 0.12f;
    private const float MaxLightSearchRadius = 15f;
    private const float EnclosureCheckDist = 2.6f;

    private static readonly Vector2[] CardinalDirs =
    {
        new(1f, 0f),
        new(-1f, 0f),
        new(0f, 1f),
        new(0f, -1f)
    };

    private float _accumulator;
    private bool _enabled;
    private float _strength = 1f;

    private readonly HashSet<Entity<PointLightComponent>> _lightBuffer = new(48);

    /// <summary>0 = brightly lit room, 1 = pitch-black corridor.</summary>
    public float Darkness { get; private set; }

    /// <summary>0 = calm, 1 = prolonged darkness & claustrophobia panic.</summary>
    public float Dread { get; private set; }

    /// <summary>0 = eyes adapted to bright light, 1 = eyes adapted to darkness (scotopic vision).</summary>
    public float DarkAdaptation { get; private set; }

    /// <summary>0..1 temporary highlight dazzle when stepping from deep darkness into bright light.</summary>
    public float FlashGlare { get; private set; }

    /// <summary>0 = open area, 1 = tight enclosed tunnel.</summary>
    public float Claustrophobia { get; private set; }

    /// <summary>Dominant nearby light tint.</summary>
    public Color AmbientLightTint { get; private set; } = Color.White;

    /// <summary>Current simulated heart phase (0..1 double-beat pulse).</summary>
    public float HeartbeatPulse { get; private set; }

    public bool IsEnabled => _enabled && _strength > 0.01f;
    public float Strength => _strength;

    private float _targetDarkness;
    private float _targetClaustrophobia;
    private Color _targetTint = Color.White;
    private float _heartPhase;

    public override void Initialize()
    {
        base.Initialize();

        _config.OnValueChanged(AmbienceCVars.Horror, OnEnabledChanged, true);
        _config.OnValueChanged(AmbienceCVars.HorrorStrength, OnStrengthChanged, true);

        _overlays.AddOverlay(new HorrorAtmosphereOverlay(this, _timing, _prototypes));
    }

    public override void Shutdown()
    {
        base.Shutdown();

        _config.UnsubValueChanged(AmbienceCVars.Horror, OnEnabledChanged);
        _config.UnsubValueChanged(AmbienceCVars.HorrorStrength, OnStrengthChanged);

        _overlays.RemoveOverlay<HorrorAtmosphereOverlay>();
    }

    private void OnEnabledChanged(bool val) => _enabled = val;
    private void OnStrengthChanged(float val) => _strength = Math.Clamp(val, 0f, 2f);

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        if (!_enabled)
        {
            ResetState();
            return;
        }

        _accumulator += frameTime;
        if (_accumulator >= CheckInterval)
        {
            _accumulator = 0f;
            MeasureEnvironment();
        }

        // 1. Frame-rate independent darkness smoothing.
        var prevDarkness = Darkness;
        var darkSpeed = _targetDarkness > Darkness ? 2.6f : 5.0f;
        Darkness = ExpLerp(Darkness, _targetDarkness, darkSpeed, frameTime);

        // 2. Natural dazzle/bloom surge when stepping from long darkness into bright light.
        var lightJump = prevDarkness - Darkness;
        if (lightJump > 0.02f && DarkAdaptation > 0.40f)
        {
            FlashGlare = Math.Clamp(FlashGlare + lightJump * DarkAdaptation * 2.4f, 0f, 1.0f);
        }
        FlashGlare = ExpLerp(FlashGlare, 0f, 1.9f, frameTime);

        // 3. Eye dark-adaptation (slow to adapt to dark ~15s, fast to lose in light ~2s).
        var adaptSpeed = Darkness > DarkAdaptation ? 0.10f : 0.85f;
        DarkAdaptation = ExpLerp(DarkAdaptation, Darkness, adaptSpeed, frameTime);

        // 4. Claustrophobia smoothing.
        Claustrophobia = ExpLerp(Claustrophobia, _targetClaustrophobia, 2.0f, frameTime);

        // 5. Psychological dread builds up in genuinely dark areas.
        var dreadTarget = Darkness > 0.48f
            ? Math.Clamp((Darkness - 0.42f) * 1.60f + Claustrophobia * 0.22f, 0f, 1f)
            : 0f;
        var dreadSpeed = dreadTarget > Dread ? 0.16f : 0.65f;
        Dread = ExpLerp(Dread, dreadTarget, dreadSpeed, frameTime);

        // 6. Smooth ambient tint.
        AmbientLightTint = Color.InterpolateBetween(
            AmbientLightTint,
            _targetTint,
            1f - MathF.Exp(-3.5f * frameTime));

        // 7. Realistic cardiac cycle ("lub-dub"), BPM scales from 62 to 145.
        var bpm = MathHelper.Lerp(62f, 145f, Math.Clamp(Dread * 0.85f + Darkness * 0.15f, 0f, 1f));
        _heartPhase = (_heartPhase + frameTime * (bpm / 60f)) % 1f;
        HeartbeatPulse = EvaluateHeartbeat(_heartPhase);
    }

    private void ResetState()
    {
        Darkness = 0f;
        Dread = 0f;
        DarkAdaptation = 0f;
        FlashGlare = 0f;
        Claustrophobia = 0f;
        HeartbeatPulse = 0f;
    }

    private void MeasureEnvironment()
    {
        if (_player.LocalEntity is not { } local || TerminatingOrDeleted(local))
        {
            _targetDarkness = 0f;
            _targetClaustrophobia = 0f;
            return;
        }

        var xform = Transform(local);
        var mapId = xform.MapID;
        if (mapId == MapId.Nullspace)
        {
            _targetDarkness = 0f;
            _targetClaustrophobia = 0f;
            return;
        }

        var playerPos = _transform.GetWorldPosition(xform);
        var playerCoords = new MapCoordinates(playerPos, mapId);

        var totalLuminance = 0f;
        var weightedR = 0f;
        var weightedG = 0f;
        var weightedB = 0f;

        if (_mapSystem.TryGetMap(mapId, out var mapUid) &&
            TryComp<MapLightComponent>(mapUid, out var mapLight))
        {
            var amb = mapLight.AmbientLightColor;
            var ambLum = GetPerceivedLuminance(amb) * 2.0f;
            totalLuminance += ambLum;
            weightedR += amb.R * ambLum;
            weightedG += amb.G * ambLum;
            weightedB += amb.B * ambLum;
        }

        _lightBuffer.Clear();
        _lookup.GetEntitiesInRange(playerCoords, MaxLightSearchRadius, _lightBuffer, LookupFlags.Uncontained);

        foreach (var (uid, light) in _lightBuffer)
        {
            if (!light.Enabled || light.ContainerOccluded || light.Radius < 1.1f || light.Energy <= 0.01f)
                continue;

            var lightXform = Transform(uid);
            if (lightXform.MapID != mapId)
                continue;

            var lightPos = _transform.GetWorldPosition(lightXform);
            var delta = playerPos - lightPos;
            var dist = delta.Length();
            if (dist >= light.Radius)
                continue;

            // Offset raycast start toward the player so wall-mounted lights aren't occluded by their own wall.
            if (uid != local && dist > 0.75f)
            {
                var dir = delta / dist;
                var rayStart = lightPos + dir * MathF.Min(0.65f, dist * 0.45f);
                if (!_examine.InRangeUnOccluded(
                        new MapCoordinates(rayStart, mapId),
                        playerCoords,
                        light.Radius + 0.5f,
                        null))
                    continue;
            }

            var falloff = Math.Clamp(1f - dist / light.Radius, 0f, 1f);
            var attenuation = MathF.Pow(falloff, 1.35f);

            var lum = GetPerceivedLuminance(light.Color);
            var contribution = light.Energy * attenuation * Math.Clamp(lum * 1.1f, 0.35f, 1.25f);

            totalLuminance += contribution;
            weightedR += light.Color.R * contribution;
            weightedG += light.Color.G * contribution;
            weightedB += light.Color.B * contribution;

            if (totalLuminance >= 2.2f)
                break;
        }

        var normalized = Math.Clamp(totalLuminance / 1.45f, 0f, 1f);
        _targetDarkness = MathF.Pow(1f - normalized, 1.15f);

        if (totalLuminance > 0.05f)
        {
            _targetTint = new Color(
                Math.Clamp(weightedR / totalLuminance, 0f, 1f),
                Math.Clamp(weightedG / totalLuminance, 0f, 1f),
                Math.Clamp(weightedB / totalLuminance, 0f, 1f),
                1f);
        }
        else
        {
            _targetTint = new Color(0.10f, 0.14f, 0.22f, 1f);
        }

        _targetClaustrophobia = MeasureEnclosure(playerCoords);
    }

    private float MeasureEnclosure(MapCoordinates origin)
    {
        var blocked = 0;

        for (var i = 0; i < CardinalDirs.Length; i++)
        {
            var target = new MapCoordinates(origin.Position + CardinalDirs[i] * EnclosureCheckDist, origin.MapId);
            if (!_examine.InRangeUnOccluded(origin, target, EnclosureCheckDist + 0.2f, null))
                blocked++;
        }

        return blocked / 4f;
    }

    private static float GetPerceivedLuminance(Color c)
    {
        return 0.299f * c.R + 0.587f * c.G + 0.114f * c.B;
    }

    private static float ExpLerp(float current, float target, float speed, float dt)
    {
        return MathHelper.Lerp(current, target, 1f - MathF.Exp(-speed * dt));
    }

    private static float EvaluateHeartbeat(float phase)
    {
        var d1 = (phase - 0.10f) / 0.055f;
        var lub = MathF.Exp(-d1 * d1);

        var d2 = (phase - 0.26f) / 0.065f;
        var dub = 0.62f * MathF.Exp(-d2 * d2);

        return Math.Clamp(lub + dub, 0f, 1f);
    }
}

public sealed class HorrorAtmosphereOverlay : Overlay
{
    private readonly HorrorAtmosphereSystem _system;
    private readonly IGameTiming _timing;
    private readonly ShaderInstance? _shader;

    public override OverlaySpace Space => OverlaySpace.WorldSpace;
    public override bool RequestScreenTexture => true;

    public HorrorAtmosphereOverlay(
        HorrorAtmosphereSystem system,
        IGameTiming timing,
        IPrototypeManager prototypes)
    {
        _system = system;
        _timing = timing;

        if (prototypes.TryIndex<ShaderPrototype>("HorrorAtmosphere", out var proto))
        {
            _shader = proto.InstanceUnique();
        }
    }

    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        // Always active when enabled: provides filmic grading & bloom in lit rooms,
        // and smoothly transitions into deep scotopic horror atmosphere in the dark.
        return _system.IsEnabled && _shader != null;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (_shader == null || ScreenTexture == null)
            return;

        var t = (float) _timing.RealTime.TotalSeconds;
        var dread = _system.Dread;
        var sway = dread > 0.25f ? dread * 0.006f * Math.Clamp(_system.Strength, 0.5f, 1.5f) : 0f;
        var centerOffset = new Vector2(MathF.Sin(t * 1.3f) * sway, MathF.Cos(t * 0.9f) * sway);

        var tint = _system.AmbientLightTint;

        _shader.SetParameter("SCREEN_TEXTURE", ScreenTexture);
        _shader.SetParameter("darkness", _system.Darkness);
        _shader.SetParameter("dread", dread);
        _shader.SetParameter("adaptation", _system.DarkAdaptation);
        _shader.SetParameter("claustrophobia", _system.Claustrophobia);
        _shader.SetParameter("pulse", _system.HeartbeatPulse);
        _shader.SetParameter("glare", _system.FlashGlare);
        _shader.SetParameter("strength", _system.Strength);
        _shader.SetParameter("centerOffset", centerOffset);
        _shader.SetParameter("ambientTint", new Vector3(tint.R, tint.G, tint.B));

        var handle = args.WorldHandle;
        handle.SetTransform(Matrix3x2.Identity);
        handle.UseShader(_shader);
        handle.DrawRect(args.WorldBounds, Color.White);
        handle.UseShader(null);
    }
}