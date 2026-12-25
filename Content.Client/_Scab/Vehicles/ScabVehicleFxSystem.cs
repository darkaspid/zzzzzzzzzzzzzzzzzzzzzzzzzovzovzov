using System.Linq;
using System.Numerics;
using Content.Shared._Scab.Vehicles;
using Robust.Client.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;
using Robust.Shared.Random;

namespace Content.Client._Scab.Vehicles;

/// <summary>
/// Все визуальные эффекты - локальные частицы (не нагружают сеть):
///  * вождение: выхлоп (темнеет при поломке двигателя), пыль из-под колёс при заносе/скорости,
///    искры из разбитых колёс;
///  * повреждения: дым и огонь из-под капота по мере поломки двигателя;
///  * эмиттеры от сервера: попадание (искры), разрушение детали, взрыв, дым и пламя над остовом.
/// </summary>
public sealed partial class ScabVehicleFxSystem : EntitySystem
{
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedAppearanceSystem _appearance = default!;
    [Dependency] private SharedPointLightSystem _light = default!;
    [Dependency] private SpriteSystem _sprite = default!;
    [Dependency] private SharedMapSystem _map = default!;

    private readonly List<(string Proto, Vector2 Pos, MapId Map, Vector2 Vel)> _pending = new();

    // Лимит живых частиц: при перегрузке мелкие эффекты (дым, пыль, искры) пропускаются, вспышки/взрывы - нет.
    private const int MaxParticles = 450;
    private int _particleCount;

    private static bool IsPriority(string proto)
        => proto is "VehicleFxFlash" or "VehicleFxShock" or "VehicleFxFireball"
            or "VehicleFxMuzzle" or "VehicleFxMuzzleBig" or "VehicleFxMuzzleGlow" or "VehicleFxImpactFlash";

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        UpdateVehicles(frameTime);
        UpdateEmitters(frameTime);
        UpdateProjectiles(frameTime);   // дымный след снарядов
        FlushPending();       // спавним ПОСЛЕ циклов, чтобы не менять коллекции во время обхода
        UpdateParticles(frameTime);
    }

    // ------------------------------------------------------------------ утилиты

    private void Queue(string proto, Vector2 pos, MapId map, Vector2 vel)
    {
        // Нет карты (nullspace / карта удалена) - спавнить частицу некуда: у неё не будет родителя.
        if (!_map.MapExists(map))
            return;
        _pending.Add((proto, pos, map, vel));
    }

    private void FlushPending()
    {
        foreach (var (proto, pos, map, vel) in _pending)
        {
            if (!_map.MapExists(map))
                continue;

            if (_particleCount > MaxParticles && !IsPriority(proto))
                continue;

            var uid = Spawn(proto, new MapCoordinates(pos, map), rotation: new Angle(_random.NextFloat(0f, MathF.Tau)));
            if (TryComp<VehicleParticleComponent>(uid, out var p))
            {
                p.Velocity = vel;
                if (p.SpinMax > 0f)
                    p.Spin = _random.NextFloat(-p.SpinMax, p.SpinMax);
            }
            _particleCount++;
        }
        _pending.Clear();
    }

    private static int Take(ref float acc, float rate, float dt, int cap = 4)
    {
        acc += rate * dt;
        var n = (int) acc;
        acc -= n;
        return Math.Min(n, cap);
    }

    private Vector2 RandDir()
    {
        var a = _random.NextFloat(0f, MathF.Tau);
        return new Vector2(MathF.Cos(a), MathF.Sin(a));
    }

    private Vector2 Jitter(float r)
        => new(_random.NextFloat(-r, r), _random.NextFloat(-r, r));

    // ------------------------------------------------------------------ машины

    private void UpdateVehicles(float dt)
    {
        var q = EntityQueryEnumerator<ScabVehicleComponent, ScabVehicleDriveComponent, AppearanceComponent, TransformComponent>();
        while (q.MoveNext(out var uid, out var veh, out var drive, out var app, out var xform))
        {
            if (!_map.MapExists(xform.MapID))
                continue;

            if (!_appearance.TryGetData<float>(uid, VehicleVisuals.EngineHealth, out var engine, app))
                engine = 1f;

            var destroyed = new HashSet<string>();
            if (_appearance.TryGetData<string>(uid, VehicleVisuals.Destroyed, out var d, app))
            {
                foreach (var id in d.Split(',', StringSplitOptions.RemoveEmptyEntries))
                    destroyed.Add(id);
            }

            var rot = _transform.GetWorldRotation(xform);
            var pos = _transform.GetWorldPosition(xform);
            var map = xform.MapID;
            var vel = TryComp<PhysicsComponent>(uid, out var body) ? body.LinearVelocity : Vector2.Zero;
            var speed = vel.Length();
            var forward = rot.RotateVec(Vector2.UnitY);
            var right = rot.RotateVec(Vector2.UnitX);
            var slip = MathF.Abs(Vector2.Dot(vel, right));

            var enginePart = veh.Parts.FirstOrDefault(p => p.Kind == VehiclePartKind.Engine);
            var enginePos = pos + rot.RotateVec(enginePart?.FxOffset ?? new Vector2(0f, 1f));

            // --- выхлоп: пока кто-то за рулём и двигатель жив
            if (drive.Driver != null && engine > 0.01f)
            {
                var rate = 3f + MathF.Min(speed, drive.MaxSpeed) * 0.8f;
                var n = Take(ref drive.FxExhaust, rate, dt);
                var proto = engine < 0.5f ? "VehicleFxSmokeDark" : "VehicleFxSmokeLight";
                for (var i = 0; i < n; i++)
                    Queue(proto, pos + rot.RotateVec(veh.FxExhaust) + Jitter(0.06f), map,
                        -forward * 1.4f + RandDir() * 0.35f + vel * 0.3f);
            }

            // --- пыль из-под колёс при скорости/заносе (только на палубе)
            var wheels = veh.Parts.Where(p => p.Kind == VehiclePartKind.Wheels).ToList();
            var alive = wheels.Where(p => !destroyed.Contains(p.Id)).ToList();
            if (xform.GridUid != null && alive.Count > 0 && (speed > 3.5f || slip > 1.5f))
            {
                var rate = MathF.Min(slip * 2.5f + MathF.Max(speed - 4f, 0f) * 0.7f, 18f);
                var n = Take(ref drive.FxDust, rate, dt);
                for (var i = 0; i < n; i++)
                {
                    var w = alive[_random.Next(alive.Count)];
                    Queue("VehicleFxDust", pos + rot.RotateVec(w.FxOffset) + Jitter(0.1f), map,
                        RandDir() * 0.6f - vel * 0.12f + right * (_random.NextFloat() - 0.5f) * slip * 0.4f);
                }
            }

            // --- дымящие покрышки при сильном заносе
            if (xform.GridUid != null && alive.Count > 0 && slip > 3.5f && _random.Prob(MathF.Min(slip * 3f * dt, 0.9f)))
            {
                var w = alive[_random.Next(alive.Count)];
                Queue("VehicleFxTireSmoke", pos + rot.RotateVec(w.FxOffset) + Jitter(0.1f), map,
                    RandDir() * 0.5f - vel * 0.08f);
            }

            // --- выстрелы выхлопа на скорости
            if (drive.Driver != null && engine > 0.3f && speed > 6f && _random.Prob(0.25f * dt))
            {
                var ex = pos + rot.RotateVec(veh.FxExhaust);
                Queue("VehicleFxFlame", ex, map, -forward * 2.2f + vel * 0.3f);
                Queue("VehicleFxSpark", ex, map, -forward * _random.NextFloat(2f, 5f) + RandDir() * 1.2f + vel * 0.3f);
                Queue("VehicleFxSmokeDark", ex, map, -forward * 0.8f + RandDir() * 0.3f);
            }

            // --- кашляющий двигатель: чёрные клубы урывками
            if (engine < 0.5f && engine > 0.01f && _random.Prob(1.1f * dt))
            {
                for (var i = 0; i < 3; i++)
                    Queue("VehicleFxSmokeHeavy", enginePos + Jitter(0.25f), map, RandDir() * 0.7f + vel * 0.25f);
            }

            // --- искры из разбитых колёс (едем на дисках)
            var broken = wheels.Where(p => destroyed.Contains(p.Id)).ToList();
            if (broken.Count > 0 && speed > 2f)
            {
                var n = Take(ref drive.FxSpark, 14f, dt);
                for (var i = 0; i < n; i++)
                {
                    var w = broken[_random.Next(broken.Count)];
                    Queue("VehicleFxSpark", pos + rot.RotateVec(w.FxOffset), map,
                        -forward * _random.NextFloat(1f, 4f) + RandDir() * 2f + vel * 0.4f);
                }
            }

            // --- дым и огонь из-под капота по мере поломки двигателя
            if (engine < 0.65f)
            {
                var rate = (0.65f - engine) * 16f + (engine <= 0.01f ? 6f : 0f);
                var n = Take(ref drive.FxSmoke, rate, dt);
                var proto = engine < 0.35f ? "VehicleFxSmokeDark" : "VehicleFxSmokeLight";
                for (var i = 0; i < n; i++)
                    Queue(proto, enginePos + Jitter(0.3f), map, RandDir() * 0.5f + vel * 0.25f);

                if (engine < 0.25f)
                {
                    var f = Take(ref drive.FxFlame, 9f, dt);
                    for (var i = 0; i < f; i++)
                        Queue("VehicleFxFlame", enginePos + Jitter(0.25f), map, RandDir() * 0.4f + vel * 0.2f);

                    if (_random.Prob(0.35f * dt * 10f))
                        Queue("VehicleFxEmber", enginePos + Jitter(0.2f), map, RandDir() * 1.2f + forward * -0.8f + vel * 0.3f);
                }
            }
        }
    }

    // ------------------------------------------------------------------ эмиттеры

    private void UpdateEmitters(float dt)
    {
        var q = EntityQueryEnumerator<VehicleEmitterComponent, TransformComponent>();
        while (q.MoveNext(out var uid, out var em, out var xform))
        {
            if (!_map.MapExists(xform.MapID))
                continue;

            var pos = _transform.GetWorldPosition(xform);
            var map = xform.MapID;
            em.Age += dt;

            PointLightComponent? light = null;
            TryComp(uid, out light);

            if (!em.Fired)
            {
                em.Fired = true;
                if (light != null)
                    em.BaseEnergy = light.Energy;
                Burst(em, pos, map);
            }

            if (em.Kind == VehicleEmitterKind.SmokeColumn && em.Age < em.Lifetime)
            {
                var k = 1f - em.Age / MathF.Max(em.Lifetime, 0.01f);
                var n = Take(ref em.Accum, 9f * em.Intensity * k + 1f, dt);
                for (var i = 0; i < n; i++)
                    Queue(k > 0.4f ? "VehicleFxSmokeHeavy" : "VehicleFxSmokeLight",
                        pos + Jitter(0.45f), map, RandDir() * 0.45f);

                if (k > 0.2f && _random.Prob(0.25f))
                    Queue("VehicleFxEmber", pos + Jitter(0.5f), map, RandDir() * 0.9f);

                if (k > 0.45f)
                {
                    var f = Take(ref em.AccumFlame, 6f * em.Intensity * k, dt);
                    for (var i = 0; i < f; i++)
                        Queue("VehicleFxFlame", pos + Jitter(0.4f), map, RandDir() * 0.35f);
                }
            }

            if (light != null)
            {
                var k = MathF.Max(0f, 1f - em.Age / MathF.Max(em.Lifetime, 0.01f));
                var flicker = em.Kind == VehicleEmitterKind.SmokeColumn ? 0.7f + 0.3f * _random.NextFloat() : 1f;
                _light.SetEnergy(uid, em.BaseEnergy * k * k * flicker);
                if (k <= 0f)
                    _light.SetEnabled(uid, false);
            }
        }
    }

    private void Burst(VehicleEmitterComponent em, Vector2 pos, MapId map)
    {
        var s = Math.Max(em.Intensity, 0.1f);

        switch (em.Kind)
        {
            case VehicleEmitterKind.Hit:
                for (var i = 0; i < 6; i++)
                    Queue("VehicleFxSpark", pos, map, RandDir() * _random.NextFloat(2f, 6f));
                for (var i = 0; i < 3; i++)
                    Queue("VehicleFxEmber", pos, map, RandDir() * _random.NextFloat(1f, 3f));
                Queue("VehicleFxSmokeLight", pos, map, RandDir() * 0.4f);
                break;

            case VehicleEmitterKind.Sparks:
                for (var i = 0; i < 8; i++)
                    Queue("VehicleFxSpark", pos, map, RandDir() * _random.NextFloat(2f, 7f));
                Queue("VehicleFxSmokeDark", pos, map, RandDir() * 0.4f);
                break;

            case VehicleEmitterKind.Explosion:
                Queue("VehicleFxFlash", pos, map, Vector2.Zero);
                Queue("VehicleFxShock", pos, map, Vector2.Zero);
                for (var i = 0; i < 12; i++)
                {
                    var a = MathF.Tau * i / 12f;
                    var d = new Vector2(MathF.Cos(a), MathF.Sin(a));
                    Queue("VehicleFxFireball", pos + d * 0.3f, map, d * _random.NextFloat(5f, 7f) * s);
                    Queue("VehicleFxSmokeHeavy", pos + d * 0.3f, map, d * _random.NextFloat(2f, 3.5f) * s);
                }
                for (var i = 0; i < (int) (18 * s); i++)
                    Queue("VehicleFxEmber", pos + Jitter(0.3f), map, RandDir() * _random.NextFloat(2f, 7f));
                for (var i = 0; i < (int) (6 * s); i++)
                    Queue("VehicleFxSmokeHeavy", pos + Jitter(0.5f), map, RandDir() * _random.NextFloat(0.4f, 1.6f));
                for (var i = 0; i < (int) (8 * s); i++)
                    Queue($"VehicleFxGlassShard{_random.Next(1, 4)}", pos + Jitter(0.4f), map, RandDir() * _random.NextFloat(3f, 8f));
                for (var i = 0; i < (int) (10 * s); i++)
                    Queue("VehicleFxFireball", pos + Jitter(0.4f), map, RandDir() * _random.NextFloat(1.5f, 5f));
                for (var i = 0; i < (int) (14 * s); i++)
                    Queue("VehicleFxSmokeDark", pos + Jitter(0.4f), map, RandDir() * _random.NextFloat(0.8f, 2.5f));
                for (var i = 0; i < (int) (30 * s); i++)
                    Queue("VehicleFxSpark", pos, map, RandDir() * _random.NextFloat(4f, 10f));
                for (var i = 0; i < (int) (10 * s); i++)
                    Queue("VehicleFxFlame", pos + Jitter(0.5f), map, RandDir() * _random.NextFloat(1f, 3f));
                break;
        }
    }

    // ------------------------------------------------------------------ частицы

    private void UpdateParticles(float dt)
    {
        var count = 0;
        var q = EntityQueryEnumerator<VehicleParticleComponent, SpriteComponent, TransformComponent>();
        while (q.MoveNext(out var uid, out var p, out var sprite, out var xform))
        {
            // Частица без родителя (карта удалена / nullspace) - двигать нельзя, просто удаляем.
            if (!xform.ParentUid.IsValid())
            {
                QueueDel(uid);
                continue;
            }

            p.Age += dt;
            if (p.Age >= p.Lifetime)
            {
                QueueDel(uid);
                continue;
            }

            count++;
            var t = p.Age / p.Lifetime;
            var ease = 1f - (1f - t) * (1f - t);      // быстрый рост в начале, затем замедление
            var scale = MathHelper.Lerp(p.StartScale, p.EndScale, ease);
            _sprite.SetScale((uid, sprite), new Vector2(scale, scale));
            _sprite.SetColor((uid, sprite), Color.InterpolateBetween(p.StartColor, p.EndColor, t));

            if (p.Velocity != Vector2.Zero)
            {
                _transform.SetWorldPosition(uid, _transform.GetWorldPosition(xform) + p.Velocity * dt);
                p.Velocity *= MathF.Exp(-p.Drag * dt);
                p.Spin *= MathF.Exp(-p.Drag * 0.5f * dt);
            }

            if (p.Spin != 0f)
                _transform.SetWorldRotation(uid, _transform.GetWorldRotation(xform) + new Angle(p.Spin * dt));
        }

        _particleCount = count;
    }
}