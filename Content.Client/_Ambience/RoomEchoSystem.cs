using System.Numerics;
using Content.Shared._Ambience;
using Content.Shared.Physics;
using Robust.Client.Audio;
using Robust.Client.Player;
using Robust.Shared.Audio.Components;
using Robust.Shared.Audio.Effects;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Configuration;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Systems;

namespace Content.Client._Ambience;

/// <summary>
/// Measures 2D room geometry, elongation, wall/floor materials, and directional asymmetry around the listener
/// to drive a physically grounded, spatially panned EAX reverb.
/// </summary>
public sealed partial class RoomEchoSystem : EntitySystem
{
    [Dependency] private readonly IConfigurationManager _config = default!;
    [Dependency] private readonly IPlayerManager _player = default!;
    [Dependency] private readonly ITileDefinitionManager _tiles = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedMapSystem _map = default!;
    [Dependency] private readonly SharedPhysicsSystem _physics = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;

    private const int Rays = 24;
    private const float Range = 18f;
    private const float ActiveInterval = 0.16f;
    private const float IdleInterval = 0.80f;
    private const float MoveThresholdSq = 0.04f; // 0.2 tiles

    /// <summary>One tile in metres, station ceiling height, and speed of sound in air.</summary>
    private const float Metres = 1.5f;
    private const float Height = 3.0f;
    private const float SoundSpeed = 343f;

    // Precomputed ray unit vectors (verifiable IL, zero per-tick trig).
    private static readonly Vector2[] RayDirs = BuildRayDirs();
    private static readonly Vector2[] FloorSampleOffsets =
    {
        Vector2.Zero,
        new(1.5f, 0f),
        new(-1.5f, 0f),
        new(0f, 1.5f),
        new(0f, -1.5f)
    };

    private static readonly Room OpenSpace = new(
        Decay: 0.18f,
        Enclosure: 0.0f,
        MeanDistance: 16f,
        NearDistance: 12f,
        Absorption: 0.92f,
        Elongation: 0f,
        PanX: 0f,
        PanY: 0f);

    private readonly Dictionary<int, float> _tileAbsorptionCache = new(64);

    private EntityUid? _effect;
    private EntityUid? _slot;

    private bool _enabled;
    private float _strength = 1f;
    private float _measureAccumulator;
    private MapCoordinates _lastMeasuredPos;
    private bool _hasMeasuredPos;

    private Room _target = OpenSpace;
    private Room _current = OpenSpace;
    private Room _applied;
    private float _appliedStrength = -1f;

    private readonly record struct Room(
        float Decay,
        float Enclosure,
        float MeanDistance,
        float NearDistance,
        float Absorption,
        float Elongation,
        float PanX,
        float PanY);

    private static Vector2[] BuildRayDirs()
    {
        var dirs = new Vector2[Rays];
        for (var i = 0; i < Rays; i++)
        {
            var angle = MathF.Tau * i / Rays;
            dirs[i] = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
        }
        return dirs;
    }

    public override void Initialize()
    {
        base.Initialize();

        _enabled = _config.GetCVar(AmbienceCVars.Echo);
        _strength = Math.Clamp(_config.GetCVar(AmbienceCVars.EchoStrength), 0f, 1.5f);

        _config.OnValueChanged(AmbienceCVars.Echo, OnEchoEnabledChanged, false);
        _config.OnValueChanged(AmbienceCVars.EchoStrength, OnStrengthChanged, false);
    }

    public override void Shutdown()
    {
        base.Shutdown();

        _config.UnsubValueChanged(AmbienceCVars.Echo, OnEchoEnabledChanged);
        _config.UnsubValueChanged(AmbienceCVars.EchoStrength, OnStrengthChanged);

        DetachAllAudio();
        QueueDel(_effect);
        QueueDel(_slot);
        _effect = null;
        _slot = null;
    }

    private void OnStrengthChanged(float val)
    {
        _strength = Math.Clamp(val, 0f, 1.5f);
    }

    private void OnEchoEnabledChanged(bool enabled)
    {
        _enabled = enabled;
        if (!enabled)
        {
            DetachAllAudio();
            _hasMeasuredPos = false;
        }
        else
        {
            EnsureSlot();
            AttachAllAudio();
        }
    }
    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        if (!_enabled || _slot is not { } slot || TerminatingOrDeleted(slot))
            return;

        var query = AllEntityQuery<AudioComponent>();
        while (query.MoveNext(out var uid, out var audio))
        {
            if (!audio.Global && audio.Auxiliary == null)
                _audio.SetAuxiliary(uid, audio, slot);
        }
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (!_enabled)
            return;

        EnsureSlot();

        _measureAccumulator += frameTime;
        var shouldMeasure = false;

        if (_player.LocalEntity is { } listener && !TerminatingOrDeleted(listener))
        {
            var pos = _transform.GetMapCoordinates(listener);
            var moved = !_hasMeasuredPos
                        || pos.MapId != _lastMeasuredPos.MapId
                        || Vector2.DistanceSquared(pos.Position, _lastMeasuredPos.Position) >= MoveThresholdSq;

            if ((moved && _measureAccumulator >= ActiveInterval) || _measureAccumulator >= IdleInterval)
            {
                shouldMeasure = true;
                _lastMeasuredPos = pos;
                _hasMeasuredPos = true;
            }
        }
        else if (_measureAccumulator >= IdleInterval)
        {
            shouldMeasure = true;
            _hasMeasuredPos = false;
        }

        if (shouldMeasure)
        {
            _measureAccumulator = 0f;
            _target = _player.LocalEntity is { } ent && Measure(ent) is { } measured
                ? measured
                : OpenSpace;
        }

        // Frame-rate independent exponential smoothing for seamless room transitions.
        var t = 1f - MathF.Exp(-4.5f * frameTime);
        _current = new Room(
            MathHelper.Lerp(_current.Decay, _target.Decay, t),
            MathHelper.Lerp(_current.Enclosure, _target.Enclosure, t),
            MathHelper.Lerp(_current.MeanDistance, _target.MeanDistance, t),
            MathHelper.Lerp(_current.NearDistance, _target.NearDistance, t),
            MathHelper.Lerp(_current.Absorption, _target.Absorption, t),
            MathHelper.Lerp(_current.Elongation, _target.Elongation, t),
            MathHelper.Lerp(_current.PanX, _target.PanX, t),
            MathHelper.Lerp(_current.PanY, _target.PanY, t));

        Apply(_current);
    }

    private void EnsureSlot()
    {
        var recreated = false;

        if (_effect is not { } effect || TerminatingOrDeleted(effect))
        {
            _effect = _audio.CreateEffect().Entity;
            recreated = true;
        }

        if (_slot is not { } slot || TerminatingOrDeleted(slot))
        {
            _slot = _audio.CreateAuxiliary().Entity;
            recreated = true;
        }

        if (recreated)
        {
            _applied = default;
            _appliedStrength = -1f;
            AttachAllAudio();
        }
    }

    private void AttachAllAudio()
    {
        if (_slot is not { } slot || TerminatingOrDeleted(slot))
            return;

        var query = AllEntityQuery<AudioComponent>();
        while (query.MoveNext(out var uid, out var audio))
        {
            if (!audio.Global && audio.Auxiliary == null)
                _audio.SetAuxiliary(uid, audio, slot);
        }
    }

    private void DetachAllAudio()
    {
        if (_slot is not { } slot)
            return;

        var query = AllEntityQuery<AudioComponent>();
        while (query.MoveNext(out var uid, out var audio))
        {
            if (audio.Auxiliary == slot)
                _audio.SetAuxiliary(uid, audio, null);
        }
    }

    private Room? Measure(EntityUid listener)
    {
        var position = _transform.GetMapCoordinates(listener);
        if (position.MapId == MapId.Nullspace)
            return null;

        var hits = 0;
        var sumDist = 0f;
        var sumSq = 0f;
        var sumInvDist = 0f;
        var wallAbsorptionSum = 0f;

        // Track directional asymmetry (for 3D reflection pan) and axis lengths (for corridor detection).
        var panVec = Vector2.Zero;
        var axisX = 0f;
        var axisY = 0f;
        var axisXCount = 0;
        var axisYCount = 0;

        for (var i = 0; i < Rays; i++)
        {
            var dir = RayDirs[i];
            var ray = new CollisionRay(position.Position, dir, (int) CollisionGroup.Impassable);
            var distance = Range;
            var absorption = 0.95f;

            foreach (var hit in _physics.IntersectRay(position.MapId, ray, Range, listener))
            {
                distance = MathF.Max(hit.Distance, 0.25f);
                // Solid occluding walls reflect strongly (metal/concrete); glass/grilles absorb/transmit more.
                absorption = TryComp<OccluderComponent>(hit.HitEntity, out var occluder) && occluder.Enabled
                    ? 0.055f
                    : 0.16f;
                hits++;

                // Closer walls pull early reflection pan slightly toward them.
                var weight = 1f - Math.Clamp(distance / Range, 0f, 1f);
                panVec += dir * weight;
                break;
            }

            sumDist += distance;
            sumSq += distance * distance;
            sumInvDist += 1f / distance;
            wallAbsorptionSum += absorption;

            if (MathF.Abs(dir.X) >= 0.707f)
            {
                axisX += distance;
                axisXCount++;
            }
            else
            {
                axisY += distance;
                axisYCount++;
            }
        }

        var enclosure = (float) hits / Rays;
        var meanDist = (sumDist / Rays) * Metres;
        var nearDist = (Rays / MathF.Max(sumInvDist, 0.01f)) * Metres;

        var floorAbs = SampleFloorAbsorption(listener, out var inSpace);

        // True open vacuum / space: nearly dry with minimal metallic hull reflection if next to a station wall.
        if (inSpace && enclosure < 0.75f)
        {
            var hullLeak = Math.Clamp(enclosure * 0.45f, 0f, 0.35f);
            return new Room(
                Decay: 0.16f + hullLeak * 0.4f,
                Enclosure: hullLeak,
                MeanDistance: meanDist,
                NearDistance: nearDist,
                Absorption: 0.92f - hullLeak * 0.25f,
                Elongation: 0f,
                PanX: Math.Clamp(panVec.X / 8f, -0.4f, 0.4f),
                PanY: Math.Clamp(panVec.Y / 8f, -0.4f, 0.4f));
        }

        // Corridor elongation: ratio between long axis and narrow axis (0 = square/round, 1 = long narrow tunnel).
        var meanX = axisXCount > 0 ? axisX / axisXCount : meanDist;
        var meanY = axisYCount > 0 ? axisY / axisYCount : meanDist;
        var longAxis = MathF.Max(meanX, meanY);
        var shortAxis = MathF.Max(MathF.Min(meanX, meanY), 0.5f);
        var aspect = longAxis / shortAxis;
        var elongation = Math.Clamp((aspect - 1.35f) / 2.2f, 0f, 1f) * enclosure;

        // Eyring-Norris reverberation equation: accurate for both live metal rooms and damped carpeted/outdoor areas.
        var area = MathF.PI * (sumSq / Rays) * Metres * Metres;
        var perimeter = MathF.Tau * meanDist;
        var wallArea = perimeter * Height;
        var ceilingAbs = enclosure > 0.55f ? 0.10f : 0.95f;
        var totalSurface = wallArea + 2f * area;
        var meanAlpha = (wallArea * (wallAbsorptionSum / Rays) + area * floorAbs + area * ceilingAbs)
                        / MathF.Max(totalSurface, 0.1f);
        meanAlpha = Math.Clamp(meanAlpha, 0.02f, 0.96f);

        var volume = area * Height;
        var eyringDecay = 0.161f * volume / (-totalSurface * MathF.Log(1f - meanAlpha));

        var panScale = 1f / (Rays * 0.35f);
        var panX = Math.Clamp(panVec.X * panScale, -0.55f, 0.55f);
        var panY = Math.Clamp(panVec.Y * panScale, -0.55f, 0.55f);

        return new Room(
            Decay: Math.Clamp(eyringDecay, 0.15f, 4.8f),
            Enclosure: enclosure,
            MeanDistance: meanDist,
            NearDistance: nearDist,
            Absorption: meanAlpha,
            Elongation: elongation,
            PanX: panX,
            PanY: panY);
    }

    private float SampleFloorAbsorption(EntityUid listener, out bool inSpace)
    {
        inSpace = true;
        var xform = Transform(listener);
        if (xform.GridUid is not { } gridUid || !TryComp<MapGridComponent>(gridUid, out var grid))
            return 0.95f;

        var totalAbs = 0f;
        var validTiles = 0;

        for (var i = 0; i < FloorSampleOffsets.Length; i++)
        {
            var coords = xform.Coordinates.Offset(FloorSampleOffsets[i]);
            if (!_map.TryGetTileRef(gridUid, grid, coords, out var tile) || tile.Tile.IsEmpty)
                continue;

            // Center tile determines if the listener is actually standing on a grid vs floating in space.
            if (i == 0)
                inSpace = false;

            var weight = i == 0 ? 2f : 1f;
            totalAbs += GetTileAbsorption(tile.Tile.TypeId) * weight;
            validTiles += (int) weight;
        }

        if (validTiles == 0)
            return 0.95f;

        return totalAbs / validTiles;
    }

    private float GetTileAbsorption(int typeId)
    {
        if (_tileAbsorptionCache.TryGetValue(typeId, out var cached))
            return cached;

        var id = _tiles[typeId].ID;
        var abs = ClassifyMaterialAbsorption(id);
        _tileAbsorptionCache[typeId] = abs;
        return abs;
    }

    private static float ClassifyMaterialAbsorption(string id)
    {
        bool Has(string part) => id.Contains(part, StringComparison.OrdinalIgnoreCase);

        if (Has("carpet") || Has("rug") || Has("astro"))
            return 0.44f;
        if (Has("grass") || Has("dirt") || Has("sand") || Has("snow") || Has("mud"))
            return 0.62f;
        if (Has("wood") || Has("laminate") || Has("bamboo"))
            return 0.16f;
        if (Has("stone") || Has("rock") || Has("asteroid") || Has("concrete") || Has("basalt"))
            return 0.08f;
        if (Has("glass") || Has("window"))
            return 0.05f;

        // Default station steel / plating / tiling: highly reflective.
        return 0.035f;
    }

    private void Apply(Room room)
    {
        if (_effect is not { } effect || TerminatingOrDeleted(effect)
            || _slot is not { } slot || TerminatingOrDeleted(slot))
            return;

        if (MathF.Abs(_strength - _appliedStrength) < 0.01f
            && MathF.Abs(room.Decay - _applied.Decay) < 0.05f
            && MathF.Abs(room.Enclosure - _applied.Enclosure) < 0.03f
            && MathF.Abs(room.MeanDistance - _applied.MeanDistance) < 0.30f
            && MathF.Abs(room.NearDistance - _applied.NearDistance) < 0.25f
            && MathF.Abs(room.Elongation - _applied.Elongation) < 0.05f
            && MathF.Abs(room.PanX - _applied.PanX) < 0.06f
            && MathF.Abs(room.PanY - _applied.PanY) < 0.06f)
            return;

        _applied = room;
        _appliedStrength = _strength;

        var size = Math.Clamp(room.MeanDistance / 16f, 0f, 1f);
        var wet = Math.Clamp((0.12f + 0.82f * room.Enclosure) * _strength, 0f, 1.0f);
        var brightness = Math.Clamp(1f - room.Absorption * 1.15f, 0.22f, 1.0f);

        var decay = Math.Clamp(
            (0.28f + room.Decay * 0.92f + size * 0.85f) * Math.Clamp(_strength, 0.35f, 1.4f),
            0.15f,
            4.5f);

        // Early reflections come from nearest walls; late reverb builds from overall room size.
        var earlyDelay = Math.Clamp(room.NearDistance * 2f / SoundSpeed, 0.005f, 0.14f);
        var lateDelay = Math.Clamp(0.012f + room.MeanDistance * 2.2f / SoundSpeed, 0.012f, 0.095f);

        // Elongated metallic corridors produce subtle slapback flutter echo.
        var echoTime = Math.Clamp(room.NearDistance * 2.5f / SoundSpeed + 0.075f, 0.075f, 0.25f);
        var echoDepth = Math.Clamp(room.Elongation * brightness * 0.28f * _strength, 0f, 0.35f);

        // Subtle metallic resonance modulation in large enclosed station bays.
        var modDepth = Math.Clamp(size * room.Enclosure * 0.10f * _strength, 0f, 0.14f);

        // Distant reflections in large spaces lose high frequencies to air absorption.
        var airAbsHf = Math.Clamp(0.996f - size * 0.045f, 0.90f, 0.998f);

        var earlyPan = new Vector3(room.PanX, 0f, -room.PanY);
        var latePan = new Vector3(-room.PanX * 0.5f, 0f, room.PanY * 0.5f);

        var reverb = new ReverbProperties(
            density: Math.Clamp(0.75f + (1f - room.Elongation) * 0.25f, 0.5f, 1.0f),
            diffusion: Math.Clamp(0.88f - room.Elongation * 0.22f + size * 0.08f, 0.55f, 1.0f),
            gain: Math.Clamp(0.58f * wet, 0f, 0.78f),
            gainHF: Math.Clamp(0.78f * brightness, 0.15f, 0.95f),
            gainLF: Math.Clamp(0.82f + size * 0.14f, 0.5f, 0.98f),
            decayTime: decay,
            decayHFRatio: Math.Clamp(0.42f + brightness * 0.48f, 0.25f, 1.15f),
            decayLFRatio: Math.Clamp(0.85f + size * 0.20f, 0.6f, 1.2f),
            reflectionsGain: Math.Clamp((0.55f + room.Elongation * 0.35f) * wet, 0f, 1.4f),
            reflectionsDelay: earlyDelay,
            reflectionsPan: earlyPan,
            lateReverbGain: Math.Clamp((1.35f + size * 0.45f) * wet, 0f, 2.4f),
            lateReverbDelay: lateDelay,
            lateReverbPan: latePan,
            echoTime: echoTime,
            echoDepth: echoDepth,
            modulationTime: 0.32f,
            modulationDepth: modDepth,
            airAbsorptionGainHF: airAbsHf,
            hfReference: 4800f,
            lfReference: 250f,
            roomRolloffFactor: 0f,
            decayHFLimit: 1);

        _audio.SetEffectPreset(effect, Comp<AudioEffectComponent>(effect), reverb);
        _audio.SetEffect(slot, Comp<AudioAuxiliaryComponent>(slot), effect);
    }
}