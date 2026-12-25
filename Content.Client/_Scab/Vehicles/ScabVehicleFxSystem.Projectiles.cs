using System.Numerics;
using Content.Shared._Scab.Vehicles;
using Robust.Shared.Maths;
using Robust.Shared.Random;

namespace Content.Client._Scab.Vehicles;

/// <summary>
/// Эффекты снарядов (клиентские частицы): дульная вспышка + отдача + гильзы при появлении снаряда,
/// дымный/искристый след у тяжёлых, вспышка и осколки при попадании.
/// </summary>
public sealed partial class ScabVehicleFxSystem
{
    [Dependency] private ScabVehicleAnimSystem _anim = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ScabVehicleBulletComponent, ComponentStartup>(OnBulletStartup);
        SubscribeLocalEvent<ScabVehicleBulletComponent, ComponentShutdown>(OnBulletShutdown);
    }

    private void OnBulletStartup(Entity<ScabVehicleBulletComponent> ent, ref ComponentStartup args)
    {
        var xform = Transform(ent);
        var map = xform.MapID;
        if (!_map.MapExists(map))
            return;

        var pos = _transform.GetWorldPosition(xform);
        var dir = _transform.GetWorldRotation(xform).RotateVec(Vector2.UnitY);
        var side = new Vector2(dir.Y, -dir.X);

        ent.Comp.LastPos = pos;
        ent.Comp.HasLast = true;
        ent.Comp.TrailAccum = 0f;

        var kick = 0.5f;
        switch (ent.Comp.Kind)
        {
            case VehicleBulletKind.Tracer:
                Queue("VehicleFxMuzzle", pos + dir * 0.15f, map, Vector2.Zero);
                Queue("VehicleFxMuzzleGlow", pos, map, Vector2.Zero);
                if (_random.Prob(0.6f))
                    Queue("VehicleFxSpark", pos + dir * 0.2f, map, dir * _random.NextFloat(3f, 7f) + RandDir() * 1.2f);
                if (_random.Prob(0.5f))
                    Queue("VehicleFxCasing", pos, map, side * _random.NextFloat(1.5f, 3f) - dir * 0.6f + RandDir() * 0.3f);
                break;

            case VehicleBulletKind.Heavy:
                kick = 0.9f;
                Queue("VehicleFxMuzzleBig", pos + dir * 0.25f, map, Vector2.Zero);
                Queue("VehicleFxMuzzleGlow", pos, map, Vector2.Zero);
                for (var i = 0; i < 2; i++)
                    Queue("VehicleFxSpark", pos + dir * 0.3f, map, dir * _random.NextFloat(4f, 9f) + RandDir() * 1.6f);
                Queue("VehicleFxSmokeLight", pos + dir * 0.4f, map, dir * 1.2f + RandDir() * 0.3f);
                if (_random.Prob(0.7f))
                    Queue("VehicleFxCasing", pos, map, side * _random.NextFloat(1.8f, 3.4f) - dir * 0.6f + RandDir() * 0.3f);
                break;

            default:
                kick = 2.5f;
                Queue("VehicleFxFlash", pos + dir * 0.4f, map, Vector2.Zero);
                Queue("VehicleFxMuzzleBig", pos + dir * 0.6f, map, Vector2.Zero);
                Queue("VehicleFxFireball", pos + dir * 0.7f, map, dir * 3.5f);
                for (var i = 0; i < 6; i++)
                    Queue("VehicleFxSpark", pos + dir * 0.5f, map, dir * _random.NextFloat(3f, 10f) + RandDir() * 2.2f);
                for (var i = 0; i < 3; i++)
                    Queue("VehicleFxSmokeHeavy", pos + dir * 0.6f, map, dir * _random.NextFloat(1f, 2.5f) + RandDir() * 0.5f);
                break;
        }

        if (ent.Comp.Vehicle.IsValid())
            _anim.Kick(ent.Comp.Vehicle, dir, kick);
    }

    private void UpdateProjectiles(float dt)
    {
        var q = EntityQueryEnumerator<ScabVehicleBulletComponent, TransformComponent>();
        while (q.MoveNext(out var uid, out var b, out var xform))
        {
            if (!_map.MapExists(xform.MapID))
                continue;

            var pos = _transform.GetWorldPosition(xform);
            if (!b.HasLast)
            {
                b.LastPos = pos;
                b.HasLast = true;
                continue;
            }

            var delta = pos - b.LastPos;
            var dist = delta.Length();
            if (dist < 0.001f)
                continue;

            var dir = delta / dist;
            b.LastPos = pos;

            // Обычные трассеры рисуются самим спрайтом (длинный светящийся хвост) - частицы только у тяжёлых
            var step = b.Kind switch
            {
                VehicleBulletKind.Shell => 0.8f,
                VehicleBulletKind.Heavy => 1.6f,
                _ => 0f,
            };
            if (step <= 0f)
                continue;

            b.TrailAccum += dist;
            var guard = 0;
            while (b.TrailAccum >= step && guard++ < 6)
            {
                b.TrailAccum -= step;
                var p = pos - dir * b.TrailAccum;
                if (b.Kind == VehicleBulletKind.Shell)
                {
                    Queue("VehicleFxSmokeLight", p, xform.MapID, RandDir() * 0.3f);
                    if (_random.Prob(0.5f))
                        Queue("VehicleFxFlame", p, xform.MapID, -dir * 0.5f + RandDir() * 0.3f);
                    if (_random.Prob(0.3f))
                        Queue("VehicleFxEmber", p, xform.MapID, RandDir() * 1.0f);
                }
                else
                {
                    Queue("VehicleFxSpark", p, xform.MapID, RandDir() * 0.8f);
                }
            }
        }
    }

    private void OnBulletShutdown(Entity<ScabVehicleBulletComponent> ent, ref ComponentShutdown args)
    {
        if (!ent.Comp.HasLast)
            return;

        var xform = Transform(ent);
        var map = xform.MapID;
        if (!_map.MapExists(map))   // ушёл из PVS (nullspace) - не попадание
            return;

        var pos = _transform.GetWorldPosition(xform);
        var delta = pos - ent.Comp.LastPos;
        var dir = delta.LengthSquared() > 0.0001f
            ? Vector2.Normalize(delta)
            : _transform.GetWorldRotation(xform).RotateVec(Vector2.UnitY);

        // коллайдер вытянут вперёд - сдвигаем эффект к реальной точке контакта
        pos += dir * 0.3f;

        switch (ent.Comp.Kind)
        {
            case VehicleBulletKind.Tracer:
                Queue("VehicleFxImpactFlash", pos, map, Vector2.Zero);
                for (var i = 0; i < 4; i++)
                    Queue("VehicleFxSpark", pos, map, -dir * _random.NextFloat(1f, 4f) + RandDir() * 2.5f);
                Queue("VehicleFxSmokeLight", pos, map, RandDir() * 0.3f);
                break;

            case VehicleBulletKind.Heavy:
                Queue("VehicleFxImpactFlash", pos, map, Vector2.Zero);
                for (var i = 0; i < 7; i++)
                    Queue("VehicleFxSpark", pos, map, -dir * _random.NextFloat(1.5f, 5f) + RandDir() * 3f);
                for (var i = 0; i < 2; i++)
                    Queue("VehicleFxEmber", pos, map, RandDir() * _random.NextFloat(1f, 3f));
                Queue("VehicleFxSmokeDark", pos, map, RandDir() * 0.4f);
                break;

            default:
                Queue("VehicleFxFlash", pos, map, Vector2.Zero);
                Queue("VehicleFxShock", pos, map, Vector2.Zero);
                for (var i = 0; i < 5; i++)
                {
                    var d = RandDir();
                    Queue("VehicleFxFireball", pos + d * 0.2f, map, d * _random.NextFloat(2f, 5f));
                }
                for (var i = 0; i < 12; i++)
                    Queue("VehicleFxSpark", pos, map, RandDir() * _random.NextFloat(4f, 10f) - dir * 1.5f);
                for (var i = 0; i < 4; i++)
                    Queue("VehicleFxSmokeHeavy", pos + Jitter(0.3f), map, RandDir() * _random.NextFloat(0.5f, 1.6f));
                break;
        }
    }
}