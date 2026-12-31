using System.Numerics;
using Content.Shared._Gore;
using Content.Shared.Physics;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Client._Gore;

public struct BlastSpark
{
    public Vector2 Pos;
    public Vector2 Vel;
    public float Age;
    public float Lifetime;
    public float Drag;
    public float WallDist;
    public float Travelled;
    public bool Bounced;
    public bool HotWhite;
}

public struct BlastDebris
{
    public Vector2 Pos;
    public Vector2 Vel;
    public float Age;
    public float Lifetime;
    public float Drag;
    public float WallDist;
    public float Travelled;
    public bool Bounced;
    public bool Large;
    public float Shade;
}

public struct BlastEmber
{
    public Vector2 Pos;
    public Vector2 Vel;
    public float Age;
    public float Lifetime;
    public float Phase;
}

public sealed class ActiveBlastVisual
{
    public Vector2 Position;
    public MapId MapId;
    public float PowerScale;
    public float MaxRadius;
    public float WaveSpeed;
    public float Confinement;
    public float Seed;
    public TimeSpan StartTime;
    public float FlashDuration;
    public float TotalDuration;
    public float ScreenFlashIntensity;
    public float ConcussionIntensity;
    public float ConcussionDelay;
    public EntityUid? LightUid;
    public float InitialLightRadius;
    public float InitialLightEnergy;

    public BlastSpark[] Sparks = Array.Empty<BlastSpark>();
    public BlastDebris[] Debris = Array.Empty<BlastDebris>();
    public BlastEmber[] Embers = Array.Empty<BlastEmber>();
}

public sealed class RealisticExplosionsClientSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IOverlayManager _overlayMan = default!;
    [Dependency] private readonly IPlayerManager _player = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly SharedMapSystem _map = default!;
    [Dependency] private readonly SharedPhysicsSystem _physics = default!;
    [Dependency] private readonly SharedPointLightSystem _pointLight = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;

    public readonly List<ActiveBlastVisual> ActiveBlasts = new();

    private RealisticBlastWorldOverlay _worldOverlay = default!;
    private RealisticBlastPostProcessOverlay _postOverlay = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeNetworkEvent<RealisticBlastVisualEvent>(OnBlastVisual);

        _worldOverlay = new RealisticBlastWorldOverlay(this, _timing, _proto);
        _postOverlay = new RealisticBlastPostProcessOverlay(this, _timing, _proto);

        _overlayMan.AddOverlay(_worldOverlay);
        _overlayMan.AddOverlay(_postOverlay);
    }

    public override void Shutdown()
    {
        base.Shutdown();

        _overlayMan.RemoveOverlay(_worldOverlay);
        _overlayMan.RemoveOverlay(_postOverlay);

        foreach (var blast in ActiveBlasts)
        {
            if (blast.LightUid is { } lightUid && !TerminatingOrDeleted(lightUid))
                Del(lightUid);
        }

        ActiveBlasts.Clear();
    }

    private void OnBlastVisual(RealisticBlastVisualEvent ev)
    {
        if (ev.MapId == MapId.Nullspace || !_map.MapExists(ev.MapId))
            return;

        var now = _timing.CurTime;
        var flashDuration = Math.Clamp(0.45f + ev.PowerScale * 0.14f, 0.45f, 1.35f);
        var totalDuration = Math.Clamp(3.2f + ev.PowerScale * 0.45f, 3.4f, 5.8f);

        // Вторичный динамический свет с тенями (усиливает кинематографичный пик вспышки)
        var lightUid = Spawn(null, new MapCoordinates(ev.Position, ev.MapId));
        var light = EnsureComp<PointLightComponent>(lightUid);
        var initRadius = Math.Clamp(ev.Radius * 1.55f, 10.0f, 85f);
        var initEnergy = Math.Clamp(5.0f + ev.PowerScale * 2.2f, 6.0f, 18f);

        _pointLight.SetColor(lightUid, new Color(1.0f, 0.97f, 0.88f), light);
        _pointLight.SetCastShadows(lightUid, true, light);
        _pointLight.SetRadius(lightUid, initRadius, light);
        _pointLight.SetEnergy(lightUid, initEnergy, light);
        _pointLight.SetEnabled(lightUid, true, light);

        var (screenFlash, concussion, concussionDelay) = ComputePlayerExposure(ev);

        ActiveBlasts.Add(new ActiveBlastVisual
        {
            Position = ev.Position,
            MapId = ev.MapId,
            PowerScale = ev.PowerScale,
            MaxRadius = ev.Radius,
            WaveSpeed = ev.WaveSpeed,
            Confinement = ev.Confinement,
            Seed = _random.NextFloat(1f, 99f),
            StartTime = now,
            FlashDuration = flashDuration,
            TotalDuration = totalDuration,
            ScreenFlashIntensity = screenFlash,
            ConcussionIntensity = concussion,
            ConcussionDelay = concussionDelay,
            LightUid = lightUid,
            InitialLightRadius = initRadius,
            InitialLightEnergy = initEnergy,
            Sparks = CreateSparks(ev),
            Debris = CreateDebris(ev),
            Embers = CreateEmbers(ev)
        });
    }

    private BlastSpark[] CreateSparks(RealisticBlastVisualEvent ev)
    {
        var count = Math.Clamp((int) (55 + ev.PowerScale * 22f), 60, 150);
        var sparks = new BlastSpark[count];
        var maxRayDist = Math.Clamp(ev.Radius * 0.85f, 6f, 24f);

        for (var i = 0; i < count; i++)
        {
            var angle = _random.NextFloat(0f, MathF.Tau);
            var dir = Vector2.Normalize(new Vector2(MathF.Cos(angle), MathF.Sin(angle)));
            var speed = _random.NextFloat(11f, 34f) * (0.75f + MathF.Min(ev.PowerScale, 6f) * 0.22f);

            var wallDist = maxRayDist;
            if (i < 80)
            {
                var ray = new CollisionRay(ev.Position, dir, (int) CollisionGroup.Impassable);
                foreach (var hit in _physics.IntersectRay(ev.MapId, ray, maxRayDist, null, returnOnFirstHit: true))
                {
                    wallDist = MathF.Max(0.22f, hit.Distance - 0.06f);
                    break;
                }
            }

            sparks[i] = new BlastSpark
            {
                Pos = ev.Position + dir * _random.NextFloat(0.05f, 0.45f),
                Vel = dir * speed,
                Age = 0f,
                Lifetime = _random.NextFloat(0.28f, 1.05f),
                Drag = _random.NextFloat(2.8f, 5.8f),
                WallDist = wallDist,
                Travelled = 0f,
                Bounced = false,
                HotWhite = _random.Prob(0.50f)
            };
        }

        return sparks;
    }

    private BlastDebris[] CreateDebris(RealisticBlastVisualEvent ev)
    {
        var count = Math.Clamp((int) (28 + ev.PowerScale * 10f), 30, 75);
        var debris = new BlastDebris[count];
        var maxRayDist = Math.Clamp(ev.Radius * 0.75f, 5f, 18f);

        for (var i = 0; i < count; i++)
        {
            var angle = _random.NextFloat(0f, MathF.Tau);
            var dir = Vector2.Normalize(new Vector2(MathF.Cos(angle), MathF.Sin(angle)));
            var speed = _random.NextFloat(5.0f, 20f) * (0.72f + MathF.Min(ev.PowerScale, 6f) * 0.18f);

            var wallDist = maxRayDist;
            if (i < 42)
            {
                var ray = new CollisionRay(ev.Position, dir, (int) CollisionGroup.Impassable);
                foreach (var hit in _physics.IntersectRay(ev.MapId, ray, maxRayDist, null, returnOnFirstHit: true))
                {
                    wallDist = MathF.Max(0.2f, hit.Distance - 0.08f);
                    break;
                }
            }

            debris[i] = new BlastDebris
            {
                Pos = ev.Position + dir * _random.NextFloat(0.08f, 0.55f),
                Vel = dir * speed,
                Age = 0f,
                Lifetime = _random.NextFloat(2.0f, 4.4f),
                Drag = _random.NextFloat(4.0f, 7.5f),
                WallDist = wallDist,
                Travelled = 0f,
                Bounced = false,
                Large = _random.Prob(0.35f),
                Shade = _random.NextFloat(0.06f, 0.22f)
            };
        }

        return debris;
    }

    private BlastEmber[] CreateEmbers(RealisticBlastVisualEvent ev)
    {
        var count = Math.Clamp((int) (24 + ev.PowerScale * 8f), 26, 60);
        var embers = new BlastEmber[count];

        for (var i = 0; i < count; i++)
        {
            var angle = _random.NextFloat(0f, MathF.Tau);
            var dir = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
            embers[i] = new BlastEmber
            {
                Pos = ev.Position + dir * _random.NextFloat(0.15f, 1.2f),
                Vel = dir * _random.NextFloat(1.0f, 4.8f) * (0.7f + MathF.Min(ev.PowerScale, 6f) * 0.16f),
                Age = 0f,
                Lifetime = _random.NextFloat(1.8f, 4.2f),
                Phase = _random.NextFloat(0f, MathF.Tau)
            };
        }

        return embers;
    }

    private (float ScreenFlash, float Concussion, float ConcussionDelay) ComputePlayerExposure(RealisticBlastVisualEvent ev)
    {
        if (_player.LocalEntity is not { } localEnt || TerminatingOrDeleted(localEnt))
            return (0f, 0f, 0f);

        var playerMap = _transform.GetMapCoordinates(localEnt);
        if (playerMap.MapId != ev.MapId)
            return (0f, 0f, 0f);

        var delta = playerMap.Position - ev.Position;
        var dist = delta.Length();

        // Огромная дальность оптической вспышки (для ядерки до 150 тайлов!)
        var maxFlashDist = Math.Clamp(ev.Radius * 2.2f, 14f, 150f);
        if (dist >= maxFlashDist)
            return (0f, 0f, 0f);

        var opticalFactor = 1f;
        var waveFactor = 1f;

        if (dist > 0.75f)
        {
            var dir = Vector2.Normalize(delta);
            var ray = new CollisionRay(ev.Position, dir, (int) CollisionGroup.Impassable);
            var wallHits = 0;
            foreach (var hit in _physics.IntersectRay(ev.MapId, ray, dist - 0.1f, localEnt, returnOnFirstHit: false))
            {
                if (TryComp<OccluderComponent>(hit.HitEntity, out var occ) && occ.Enabled)
                {
                    wallHits++;
                    opticalFactor *= wallHits == 1 ? 0.52f : 0.68f;
                    waveFactor *= 0.65f;
                    if (wallHits >= 4)
                        break;
                }
                else
                {
                    opticalFactor *= 0.92f;
                    waveFactor *= 0.88f;
                }
            }
        }

        // Для ядерных/гигантских взрывов свет отражается от коридоров и бьёт даже сквозь стены
        if (ev.PowerScale >= 5.0f)
            opticalFactor = MathF.Max(opticalFactor, 0.34f);

        var flashFalloff = MathF.Pow(1f - dist / maxFlashDist, 1.35f);
        var flash = Math.Clamp(flashFalloff * opticalFactor * (0.65f + MathF.Min(ev.PowerScale, 8f) * 0.16f), 0f, 0.96f);

        var waveMaxDist = Math.Clamp(ev.Radius * 1.45f, 10f, 110f);
        var waveFalloff = Math.Clamp(1f - dist / waveMaxDist, 0f, 1f);
        var concussion = Math.Clamp(waveFalloff * waveFalloff * waveFactor * (0.48f + MathF.Min(ev.PowerScale, 8f) * 0.16f + ev.Confinement * 0.18f), 0f, 1.0f);
        var delay = dist < 1.5f ? 0f : Math.Clamp((dist - 1.1f) / MathF.Max(ev.WaveSpeed, 1f), 0f, 1.25f);

        return (flash, concussion, delay);
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        if (ActiveBlasts.Count == 0)
            return;

        var now = _timing.CurTime;
        var dt = MathF.Min(frameTime, 0.05f);

        for (var i = ActiveBlasts.Count - 1; i >= 0; i--)
        {
            var blast = ActiveBlasts[i];
            var elapsed = (float) (now - blast.StartTime).TotalSeconds;

            UpdateParticles(blast, dt);
            UpdateLight(blast, elapsed);

            if (elapsed >= blast.TotalDuration)
            {
                if (blast.LightUid is { } uid && !TerminatingOrDeleted(uid))
                    Del(uid);

                ActiveBlasts.RemoveAt(i);
            }
        }
    }

    private void UpdateParticles(ActiveBlastVisual blast, float dt)
    {
        for (var s = 0; s < blast.Sparks.Length; s++)
        {
            ref var sp = ref blast.Sparks[s];
            if (sp.Age >= sp.Lifetime)
                continue;

            sp.Age += dt;
            var step = sp.Vel * dt;
            var stepLen = step.Length();

            if (!sp.Bounced && sp.Travelled + stepLen >= sp.WallDist)
            {
                sp.Bounced = true;
                var speed = sp.Vel.Length() * 0.40f;
                var bounceAngle = MathF.Atan2(-sp.Vel.Y, -sp.Vel.X) + _random.NextFloat(-0.9f, 0.9f);
                sp.Vel = new Vector2(MathF.Cos(bounceAngle), MathF.Sin(bounceAngle)) * speed;
            }
            else
            {
                sp.Pos += step;
                sp.Travelled += stepLen;
            }

            sp.Vel *= MathF.Exp(-sp.Drag * dt);
        }

        for (var d = 0; d < blast.Debris.Length; d++)
        {
            ref var db = ref blast.Debris[d];
            if (db.Age >= db.Lifetime)
                continue;

            db.Age += dt;
            if (db.Vel.LengthSquared() > 0.01f)
            {
                var step = db.Vel * dt;
                var stepLen = step.Length();
                if (!db.Bounced && db.Travelled + stepLen >= db.WallDist)
                {
                    db.Bounced = true;
                    var speed = db.Vel.Length() * 0.25f;
                    var bounceAngle = MathF.Atan2(-db.Vel.Y, -db.Vel.X) + _random.NextFloat(-1.1f, 1.1f);
                    db.Vel = new Vector2(MathF.Cos(bounceAngle), MathF.Sin(bounceAngle)) * speed;
                }
                else
                {
                    db.Pos += step;
                    db.Travelled += stepLen;
                }

                db.Vel *= MathF.Exp(-db.Drag * dt);
            }
        }

        for (var e = 0; e < blast.Embers.Length; e++)
        {
            ref var em = ref blast.Embers[e];
            if (em.Age >= em.Lifetime)
                continue;

            em.Age += dt;
            var swirl = new Vector2(
                MathF.Sin(em.Age * 5.0f + em.Phase),
                MathF.Cos(em.Age * 4.1f + em.Phase)) * 0.22f;

            em.Pos += (em.Vel + swirl) * dt;
            em.Vel *= MathF.Exp(-2.0f * dt);
        }
    }

    private void UpdateLight(ActiveBlastVisual blast, float elapsed)
    {
        if (blast.LightUid is not { } lightUid)
            return;

        if (TerminatingOrDeleted(lightUid))
        {
            blast.LightUid = null;
            return;
        }

        var lightLife = Math.Clamp(1.0f + MathF.Min(blast.PowerScale, 8f) * 0.26f, 1.1f, 3.0f);
        if (elapsed >= lightLife)
        {
            Del(lightUid);
            blast.LightUid = null;
            return;
        }

        if (!TryComp<PointLightComponent>(lightUid, out var light))
            return;

        var t = Math.Clamp(elapsed / lightLife, 0f, 1f);
        var flicker = t > 0.14f
            ? 0.80f + 0.20f * MathF.Sin(elapsed * 49f) * MathF.Cos(elapsed * 31f)
            : 1f;

        var energyCurve = t < 0.16f
            ? MathF.Pow(1f - t / 0.16f, 0.6f) * 0.55f + 0.45f
            : MathF.Pow(1f - (t - 0.16f) / 0.84f, 1.85f) * 0.45f;

        _pointLight.SetEnergy(lightUid, MathF.Max(0.05f, blast.InitialLightEnergy * energyCurve * flicker), light);
        _pointLight.SetRadius(lightUid, MathF.Max(2.5f, blast.InitialLightRadius * (0.30f + 0.70f * MathF.Pow(1f - t, 0.78f))), light);

        var color = t < 0.24f
            ? Color.InterpolateBetween(new Color(1.0f, 0.97f, 0.88f), new Color(1.0f, 0.58f, 0.16f), t / 0.24f)
            : Color.InterpolateBetween(new Color(1.0f, 0.58f, 0.16f), new Color(0.90f, 0.18f, 0.03f), (t - 0.24f) / 0.76f);

        _pointLight.SetColor(lightUid, color, light);
    }
}