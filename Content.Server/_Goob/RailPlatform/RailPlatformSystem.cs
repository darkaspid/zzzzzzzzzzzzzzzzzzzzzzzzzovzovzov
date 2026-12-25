using System.Linq;
using System.Numerics;
using Content.Shared._Goob.RailPlatform;
using Content.Shared.Camera;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Goob.RailPlatform;

/// <summary>
/// Двигает грид платформы по рельсам рельсового грида: плавный разгон и торможение, предпросмотр пути
/// (платформа сама тормозит перед концом рельсов, резким поворотом и станцией), аварийный тормоз.
/// </summary>
public sealed partial class GoobRailPlatformSystem : EntitySystem
{
    [Dependency] SharedTransformSystem _xform = default!;
    [Dependency] SharedMapSystem _map = default!;
    [Dependency] SharedAudioSystem _audio = default!;
    [Dependency] SharedCameraRecoilSystem _recoil = default!;
    [Dependency] IGameTiming _timing = default!;
    [Dependency] IRobustRandom _random = default!;
    [Dependency] SharedPointLightSystem _light = default!;
    [Dependency] SharedAppearanceSystem _appearance = default!;

    private static readonly SoundPathSpecifier SndStart = new("/Audio/_Goob/RailPlatform/start.wav");
    private static readonly SoundPathSpecifier SndStop = new("/Audio/_Goob/RailPlatform/stop.wav");
    private static readonly SoundPathSpecifier SndAlarm = new("/Audio/_Goob/RailPlatform/alarm.wav");
    private static readonly SoundPathSpecifier SndHorn = new("/Audio/_Goob/RailPlatform/horn.wav");
    private static readonly SoundPathSpecifier SndVent = new("/Audio/_Goob/RailPlatform/vent.wav");

    private bool _probeAtStop;
    private bool _probeAtTarget;

    // ----------------------------------------------------------------- API для консолей
    public bool TryGetPlatform(EntityUid onGrid, out Entity<GoobRailPlatformComponent> plat)
    {
        var grid = Transform(onGrid).GridUid;
        if (grid != null && TryComp<GoobRailPlatformComponent>(grid, out var c))
        {
            plat = (grid.Value, c);
            return true;
        }

        plat = default;
        return false;
    }

    /// <summary>Ручное управление: отключает автопилот.</summary>
    public void SetDirection(Entity<GoobRailPlatformComponent> plat, int dir)
    {
        plat.Comp.Auto = GoobRailAutopilot.Off;
        Drive(plat, dir);
    }

    private void Drive(Entity<GoobRailPlatformComponent> plat, int dir)
    {
        var p = plat.Comp;
        if (p.Derailed || (dir != 0 && p.Parked))
            return;

        // предупредительный гудок перед тем как тронуться с места
        if (dir != 0 && p.Direction == 0 && MathF.Abs(p.Speed) < 0.05f && EngineAvailable(p))
            Horn(plat);

        p.Emergency = false;
        p.Direction = dir;
        p.AtObstacle = false;
        if (dir != 0 && p.Throttle <= 0)
            p.Throttle = 3;
    }

    public void EmergencyBrake(Entity<GoobRailPlatformComponent> plat)
    {
        plat.Comp.Direction = 0;
        plat.Comp.Emergency = true;
        plat.Comp.Auto = GoobRailAutopilot.Off;
        _audio.PlayPvs(SndAlarm, plat);
    }

    /// <summary>Плавная тяга с пульта: 0..Notches.</summary>
    public void SetThrottle(Entity<GoobRailPlatformComponent> plat, float value)
        => plat.Comp.Throttle = Math.Clamp(value, 0f, GoobRailPlatformComponent.Notches);

    /// <summary>Продувка двигателя: быстро сбивает нагрев, но шумно и с перезарядкой.</summary>
    public void VentEngine(Entity<GoobRailPlatformComponent> plat)
    {
        var p = plat.Comp;
        if (_timing.CurTime < p.NextVent)
            return;

        p.NextVent = _timing.CurTime + TimeSpan.FromSeconds(p.VentCooldown);
        p.VentLeft = p.VentDuration;
        _audio.PlayPvs(SndVent, plat);
    }

    /// <summary>Стояночный тормоз: ставится только на остановившейся платформе и не даёт ей тронуться.</summary>
    public void ToggleParking(Entity<GoobRailPlatformComponent> plat)
    {
        var p = plat.Comp;
        if (!p.Parked && MathF.Abs(p.Speed) > 0.1f)
            return;

        p.Parked = !p.Parked;
        if (p.Parked)
        {
            p.Direction = 0;
            p.Auto = GoobRailAutopilot.Off;
        }

        _audio.PlayPvs(SndStop, plat);
    }

    public void Horn(Entity<GoobRailPlatformComponent> plat)
    {
        var p = plat.Comp;
        if (_timing.CurTime < p.NextHorn)
            return;

        p.NextHorn = _timing.CurTime + TimeSpan.FromSeconds(3);
        _audio.PlayPvs(SndHorn, plat, AudioParams.Default.WithVolume(4f));
    }

    /// <summary>Выкл -> до ближайшей станции -> челнок (ходит между концами пути со стоянкой на станциях).</summary>
    public void CycleAutopilot(Entity<GoobRailPlatformComponent> plat)
    {
        var p = plat.Comp;
        p.Auto = p.Auto switch
        {
            GoobRailAutopilot.Off => GoobRailAutopilot.NextStop,
            GoobRailAutopilot.NextStop => GoobRailAutopilot.Shuttle,
            _ => GoobRailAutopilot.Off,
        };
        p.DwellUntil = TimeSpan.Zero;
        if (p.Auto == GoobRailAutopilot.Off)
            return;

        var dir = p.Direction != 0 ? p.Direction : (p.ShuttleDir == 0 ? 1 : p.ShuttleDir);
        p.ShuttleDir = dir;
        Drive(plat, dir);
    }

    /// <summary>Автоведение к выбранной станции: едет, сама тормозит и встаёт; снимается ручным ходом.</summary>
    public void SelectRoute(Entity<GoobRailPlatformComponent> plat, EntityUid target, string name)
    {
        var p = plat.Comp;
        if (p.Derailed || p.Parked)
            return;

        p.Auto = GoobRailAutopilot.Route;
        p.RouteTarget = target;
        p.RouteName = name;
        p.NextRoutePick = TimeSpan.Zero;
        p.DwellUntil = TimeSpan.Zero;
        p.Emergency = false;
        p.AtObstacle = false;
    }

    /// <summary>Список станций на рельсовом гриде (Uid, имя, дистанция). Сортировка стабильна: по имени, затем по uid.</summary>
    public List<(EntityUid Uid, string Name, float Distance)> GetStationsRaw(Entity<GoobRailPlatformComponent> plat)
    {
        var list = new List<(EntityUid, string, float)>();
        if (plat.Comp.RailGrid is not { } rg || !TryComp<MapGridComponent>(rg, out _))
            return list;

        var center = _xform.GetWorldPosition(plat.Owner);
        var q = EntityQueryEnumerator<GoobRailStopComponent, TransformComponent>();
        while (q.MoveNext(out var sUid, out var stop, out var sxf))
        {
            if (sxf.GridUid != rg)
                continue;

            list.Add((sUid, stop.StationName, (_xform.GetWorldPosition(sxf) - center).Length()));
        }

        list.Sort((a, b) =>
        {
            var c = string.CompareOrdinal(a.Item2, b.Item2);
            return c != 0 ? c : a.Item1.Id.CompareTo(b.Item1.Id);
        });
        if (list.Count > 12)
            list.RemoveRange(12, list.Count - 12);
        return list;
    }

    /// <summary>Список станций для пульта (порядок совпадает с GetStationsRaw).</summary>
    public List<GoobStationEntry> GetStations(Entity<GoobRailPlatformComponent> plat)
        => GetStationsRaw(plat)
            .Select(s => new GoobStationEntry
            {
                Name = s.Name,
                Distance = s.Distance,
                Selected = s.Uid == plat.Comp.RouteTarget,
            })
            .ToList();

    /// <summary>Выбирает Direction в сторону целевой станции маршрута; нет пути — останавливает и снимает автоведение.</summary>
    private void PickRouteDirection(EntityUid uid, GoobRailPlatformComponent p, EntityUid target)
    {
        if (p.RailGrid is not { } rg || !TryComp<MapGridComponent>(rg, out var grid))
            return;

        var inv = _xform.GetInvWorldMatrix(rg);
        var pos = Vector2.Transform(_xform.ToMapCoordinates(new EntityCoordinates(uid, p.Center)).Position, inv);
        var tile = TileAt(pos, Vector2.Zero);
        if (!TryGetRail(rg, grid, tile, out var rail))
            return;

        var axis = AxisOf(rail);
        var reference = p.Heading;
        if (reference == Vector2.Zero)
            reference = (axis.X < -0.001f || (MathF.Abs(axis.X) <= 0.001f && axis.Y < 0f)) ? -axis : axis;
        if (Vector2.Dot(axis, reference) < 0f)
            axis = -axis;
        p.Heading = axis;
        if (rail.Owner == target && (TileCenter(tile) - pos).Length() < 0.35f)
        {
            p.Direction = 0;
            p.Auto = GoobRailAutopilot.Off;
            p.RouteTarget = null;
            p.RouteName = string.Empty;
            return;
        }

        var fwd = Probe(rg, grid, pos, axis, RouteHorizon, target);
        var fwdOk = _probeAtTarget;
        var back = Probe(rg, grid, pos, -axis, RouteHorizon, target);
        var backOk = _probeAtTarget;
        _probeAtStop = false;
        _probeAtTarget = false;

        // выбираем сторону, где станция реально достижима; при двух путях — ближний
        if (fwdOk && (!backOk || fwd <= back))
            p.Direction = 1;
        else if (backOk)
            p.Direction = -1;
        else
            p.Direction = 0;

        if (p.Direction == 0)
        {
            p.Auto = GoobRailAutopilot.Off;
            p.RouteTarget = null;
            p.RouteName = string.Empty;
            _audio.PlayPvs(SndAlarm, uid);
        }
    }

    /// <summary>Дальний горизонт для поиска пути маршрута (тайлов).</summary>
    private const float RouteHorizon = 1500f;

    private static bool EngineAvailable(GoobRailPlatformComponent p)
        => !p.EngineLocked && p.Fuel > 0f && !p.Parked;

    private bool TryStation(EntityUid uid, GoobRailPlatformComponent p, out string name)
    {
        name = string.Empty;
        if (p.RailGrid is not { } rg || !TryComp<MapGridComponent>(rg, out var grid))
            return false;

        var pos = Vector2.Transform(_xform.ToMapCoordinates(new EntityCoordinates(uid, p.Center)).Position, _xform.GetInvWorldMatrix(rg));
        var tile = TileAt(pos, Vector2.Zero);
        if (!TryGetRail(rg, grid, tile, out var rail) || !TryComp<GoobRailStopComponent>(rail, out var stop))
            return false;
        if ((TileCenter(tile) - pos).Length() > 0.35f)
            return false;

        name = stop.StationName;
        return true;
    }

    /// <summary>Двигатель, топливо, груз, станция (заправка и ремонт), автопилот. Работает и на стоянке.</summary>
    private void Systems(EntityUid uid, GoobRailPlatformComponent p, float dt)
    {
        var now = _timing.CurTime;
        var moving = MathF.Abs(p.Speed) > 0.05f;
        var engineOn = EngineAvailable(p);

        // нагрев двигателя: растёт с тягой, падает сам и от продувки; перегрев отключает тягу
        var wear = 1f + (1f - p.Hull / 100f) * 0.8f;
        var heatIn = p.Direction != 0 && engineOn ? p.Throttle * p.HeatPerNotch * wear : 0f;
        var heat = p.EngineHeat + (heatIn - p.EngineCool) * dt;
        if (p.VentLeft > 0f)
        {
            p.VentLeft -= dt;
            heat -= p.VentRate * dt;
        }

        p.EngineHeat = Math.Clamp(heat, 0f, 100f);
        if (!p.EngineLocked && p.EngineHeat >= 100f)
        {
            p.EngineLocked = true;
            _audio.PlayPvs(SndAlarm, uid);
            Shake(uid, 0.15f);
        }
        else if (p.EngineLocked && p.EngineHeat <= p.ResumeHeat)
        {
            p.EngineLocked = false;
        }

        // топливо
        if (p.Direction != 0 && engineOn)
            p.Fuel = MathF.Max(0f, p.Fuel - p.Throttle * p.FuelPerNotch * dt * (1f + (1f - p.Hull / 100f)));
        if (p.Fuel <= 0f && p.Direction != 0 && !moving)
            p.Direction = 0;

        // раз в полсекунды: масса груза и проверка станции
        if (now >= p.NextCheck)
        {
            p.NextCheck = now + TimeSpan.FromSeconds(0.5);

            var mass = 0f;
            var q = EntityQueryEnumerator<PhysicsComponent, TransformComponent>();
            while (q.MoveNext(out var e, out var phys, out var xf))
            {
                if (e != uid && xf.GridUid == uid && !xf.Anchored && phys.BodyType == BodyType.Dynamic)
                    mass += phys.Mass;
            }

            p.CargoMass = mass;
            p.LoadFactor = Math.Clamp(1f + mass / p.MassScale, 1f, 2.5f);
            p.Station = !moving && TryStation(uid, p, out var stationName) ? stationName : string.Empty;

            // автоведение: раз в секунду выбираем сторону пути к целевой станции
            if (p.Auto == GoobRailAutopilot.Route)
            {
                if (p.RouteTarget is not { } rt || !Exists(rt) || !HasComp<GoobRailStopComponent>(rt))
                {
                    p.Auto = GoobRailAutopilot.Off;
                    p.RouteTarget = null;
                    p.RouteName = string.Empty;
                }
                else if (now >= p.NextRoutePick)
                {
                    p.NextRoutePick = now + TimeSpan.FromSeconds(1f);
                    PickRouteDirection(uid, p, rt);
                }
            }
        }

        // на станции: заправка и ремонт корпуса
        if (p.Station != string.Empty && !moving)
        {
            p.Fuel = MathF.Min(p.FuelMax, p.Fuel + p.RefuelRate * dt);
            p.Hull = MathF.Min(100f, p.Hull + p.RepairRate * dt);
        }

        // автопилот-челнок: отстоял на станции (с запасом топлива) - едем дальше
        if (p.Auto == GoobRailAutopilot.Shuttle && p.Direction == 0 && !moving
            && p.DwellUntil != TimeSpan.Zero && now >= p.DwellUntil && engineOn
            && (p.Station != string.Empty ? p.Fuel >= 0.3f * p.FuelMax : p.Fuel > 0f))
        {
            p.DwellUntil = TimeSpan.Zero;
            Drive((uid, p), p.ShuttleDir);
        }
    }

    public void ToggleLights(Entity<GoobRailPlatformComponent> plat)
    {
        plat.Comp.Lights = !plat.Comp.Lights;
        var q = EntityQueryEnumerator<GoobRailSearchlightComponent, TransformComponent>();
        while (q.MoveNext(out var uid, out _, out var xf))
        {
            if (xf.GridUid != plat.Owner)
                continue;

            _light.SetEnabled(uid, plat.Comp.Lights);
            _appearance.SetData(uid, GoobRailLampVisuals.On, plat.Comp.Lights);
        }

        _audio.PlayPvs(SndStop, plat);
    }

    private void SetBeacons(EntityUid grid, bool on)
    {
        var q = EntityQueryEnumerator<GoobRailBeaconComponent, TransformComponent>();
        while (q.MoveNext(out var uid, out _, out var xf))
        {
            if (xf.GridUid != grid)
                continue;

            _light.SetEnabled(uid, on);
            _appearance.SetData(uid, GoobRailLampVisuals.On, on);
        }
    }

    public string StatusOf(GoobRailPlatformComponent p)
    {
        if (p.Derailed) return "СХОД С РЕЛЬС: НЕУПРАВЛЯЕМА";
        if (p.Emergency && MathF.Abs(p.Speed) > 0.05f) return "АВАРИЙНОЕ ТОРМОЖЕНИЕ";
        if (p.EndWarning) return "ВНИМАНИЕ: КОНЕЦ ПУТИ, ТОРМОЗИТЕ";
        if (p.Parked) return "На стоянке (стояночный тормоз)";
        if (p.EngineLocked) return "ПЕРЕГРЕВ ДВИГАТЕЛЯ: тяга отключена";
        if (p.Fuel <= 0f && p.Direction != 0) return "Нет топлива: накат";
        if (p.Auto == GoobRailAutopilot.Route)
            return $"Автоведение: {(p.RouteName != string.Empty ? p.RouteName : "?")}";
        if (p.Auto == GoobRailAutopilot.Shuttle && p.DwellUntil != TimeSpan.Zero) return "Автопилот: стоянка на станции";
        if (MathF.Abs(p.Speed) < 0.05f)
            return p.AtObstacle ? "Остановлена: конец пути / станция" : "Остановлена";
        if (p.Direction == 0) return "Торможение";
        return p.Speed >= 0f ? "Движение вперёд" : "Движение назад";
    }

    public void Shake(EntityUid grid, float power)
    {
        var q = EntityQueryEnumerator<CameraRecoilComponent, TransformComponent>();
        while (q.MoveNext(out var uid, out _, out var xf))
        {
            if (xf.GridUid != grid)
                continue;

            _recoil.KickCamera(uid, _random.NextAngle().ToVec() * power);
        }
    }

    // ----------------------------------------------------------------- обновление
    public override void Update(float frameTime)
    {
        frameTime = MathF.Min(frameTime, 0.1f);
        var query = EntityQueryEnumerator<GoobRailPlatformComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var plat, out var xform))
        {
            Systems(uid, plat, frameTime);

            var active = plat.Direction != 0 || MathF.Abs(plat.Speed) > 0.001f || plat.Derailed;

            if (!active)
            {
                if (plat.WasMoving)
                {
                    plat.WasMoving = false;
                    SetBeacons(uid, false);
                    _audio.PlayPvs(SndStop, uid);
                    Shake(uid, 0.14f);
                }

                continue;
            }

            if (!plat.WasMoving)
            {
                plat.WasMoving = true;
                SetBeacons(uid, true);
                _audio.PlayPvs(SndStart, uid);
                Shake(uid, 0.1f);
            }

            Step(uid, plat, xform, frameTime);

            if (MathF.Abs(plat.Speed) > 0.6f && _timing.CurTime >= plat.NextRumble)
            {
                plat.NextRumble = _timing.CurTime + TimeSpan.FromSeconds(0.35);
                Shake(uid, MathF.Min(1.5f, 0.018f * MathF.Abs(plat.Speed)));
            }
        }
    }

    /// <summary>Съезд с рельс: под автопилотом платформа встаёт, вручную - срывается в свободный полёт.</summary>
    private void LeaveRails(EntityUid uid, GoobRailPlatformComponent plat, Vector2 moveDir)
    {
        if (plat.Auto != GoobRailAutopilot.Off)
        {
            Halt(plat, true);
            return;
        }

        plat.Derailed = true;
        plat.EndWarning = false;
        plat.Hull = MathF.Max(0f, plat.Hull - 15f);
        plat.Vel = moveDir * MathF.Max(MathF.Abs(plat.Speed), 1f);
        plat.AngVel = 0.6f;
        plat.Direction = 0;
        plat.Emergency = false;
        plat.Ahead = float.PositiveInfinity;
        Shake(uid, 0.4f);
        _audio.PlayPvs(SndAlarm, uid);
    }

    /// <summary>Свободный полёт: скорость и вращение растут без торможения (предел только против переполнения float).</summary>
    private void Fly(EntityUid uid, GoobRailPlatformComponent p, float dt)
    {
        var len = p.Vel.Length();
        var dir = len > 0.001f ? p.Vel / len : (p.Heading == Vector2.Zero ? Vector2.UnitX : p.Heading);
        var sp = MathF.Min(len * (1f + 0.9f * dt) + 3f * dt, 20000f);
        p.Vel = dir * sp;
        p.Speed = sp;
        p.AngVel = MathF.Min(p.AngVel * (1f + 0.3f * dt) + 1.5f * dt, 40f);

        var rot = _xform.GetWorldRotation(uid) + new Angle(p.AngVel * dt);
        var cw = _xform.ToMapCoordinates(new EntityCoordinates(uid, p.Center)).Position + p.Vel * dt;
        _xform.SetWorldRotation(uid, rot);
        _xform.SetWorldPosition(uid, cw - rot.RotateVec(p.Center));
    }

    private void Halt(GoobRailPlatformComponent plat, bool obstacle)
    {
        plat.Speed = 0f;
        plat.EndWarning = false;
        plat.Direction = 0;
        plat.Emergency = false;
        plat.AtObstacle = obstacle;

        if (plat.Auto == GoobRailAutopilot.Shuttle)
        {
            // на станции продолжаем в ту же сторону, в тупике разворачиваемся
            if (!plat.AheadIsStop && plat.AtObstacle)
                plat.ShuttleDir = -plat.ShuttleDir;
            plat.DwellUntil = _timing.CurTime + TimeSpan.FromSeconds(plat.Dwell);
        }
        else if (plat.Auto == GoobRailAutopilot.NextStop)
        {
            plat.Auto = GoobRailAutopilot.Off;
        }
        else if (plat.Auto == GoobRailAutopilot.Route)
        {
            // доехали до целевой станции — маршрут завершён
            plat.Auto = GoobRailAutopilot.Off;
            plat.RouteTarget = null;
        }
    }

    private void Step(EntityUid uid, GoobRailPlatformComponent plat, TransformComponent xform, float dt)
    {
        if (plat.Derailed)
        {
            Fly(uid, plat, dt);
            return;
        }

        // платформа — соседний грид на карте, едет по рельсам railGrid: весь путь считаем
        // в локальных координатах рельсового грида, а позицию сетки ставим в мировых
        if (plat.RailGrid is not { } railGridUid || !TryComp<MapGridComponent>(railGridUid, out var railGrid))
        {
            Halt(plat, false);
            return;
        }

        var invRail = _xform.GetInvWorldMatrix(railGridUid);
        var railMatrix = _xform.GetWorldMatrix(railGridUid);
        var pos = Vector2.Transform(_xform.ToMapCoordinates(new EntityCoordinates(uid, plat.Center)).Position, invRail);
        var tile = TileAt(pos, Vector2.Zero);

        if (!TryGetRail(railGridUid, railGrid, tile, out var rail))
        {
            Halt(plat, true);
            return;
        }

        var axis = AxisOf(rail);
        if (plat.Heading == Vector2.Zero)
            plat.Heading = (axis.X < -0.001f || (MathF.Abs(axis.X) <= 0.001f && axis.Y < 0f)) ? -axis : axis;
        if (Vector2.Dot(axis, plat.Heading) < 0f)
            axis = -axis;
        plat.Heading = axis;

        // ---- целевая скорость с учётом препятствий впереди
        var engine = EngineAvailable(plat);
        var thrust = engine ? plat.Throttle / (float) GoobRailPlatformComponent.Notches : 0f;
        var target = plat.Direction * plat.EffectiveMaxSpeed * thrust;
        var svcBrake = plat.BrakeDecel / plat.LoadFactor;
        var limSpeed = float.PositiveInfinity;
        var sign = MathF.Abs(plat.Speed) > 0.001f ? MathF.Sign(plat.Speed) : plat.Direction;
        var brake = plat.Emergency ? plat.EmergencyDecel / MathF.Sqrt(plat.LoadFactor) : svcBrake;

        plat.Ahead = float.PositiveInfinity;
        plat.AheadIsStop = false;
        if (sign != 0)
        {
            var horizon = plat.Speed * plat.Speed / (2f * svcBrake) + 12f;
            var onlyStop = plat.Auto == GoobRailAutopilot.Route ? plat.RouteTarget : null;
            var dist = Probe(railGridUid, railGrid, pos, axis * sign, horizon, onlyStop);
            plat.Ahead = dist;
            plat.AheadIsStop = _probeAtStop;
            // конец рельс сам не тормозит: тормозят только станции и автопилот
            if (dist < float.PositiveInfinity && (plat.AheadIsStop || plat.Auto != GoobRailAutopilot.Off))
            {
                var lim = MathF.Sqrt(2f * svcBrake * MathF.Max(0f, dist - 0.02f));
                limSpeed = lim;
                if (sign * target > 0f)
                    target = sign * MathF.Min(MathF.Abs(target), lim);

                if (dist < 0.04f && MathF.Abs(plat.Speed) < 0.5f)
                {
                    Halt(plat, true);
                    return;
                }
            }
        }

        // ручной ход: заранее предупреждаем, что рельсы кончаются
        plat.EndWarning = plat.Auto == GoobRailAutopilot.Off && !plat.AheadIsStop && MathF.Abs(plat.Speed) > 0.5f
            && plat.Ahead < plat.Speed * plat.Speed / (2f * svcBrake) + 8f;
        if (plat.EndWarning && _timing.CurTime >= plat.NextEndWarning)
        {
            plat.NextEndWarning = _timing.CurTime + TimeSpan.FromSeconds(1.5);
            _audio.PlayPvs(SndAlarm, uid);
        }

        var braking = MathF.Abs(target) < MathF.Abs(plat.Speed) || target * plat.Speed < 0f;
        var rate = braking ? brake : plat.Accel / plat.LoadFactor;
        // двигатель отключён (перегрев/нет топлива): накат, но у препятствия всё равно тормозим
        if (!engine && plat.Direction != 0 && !plat.Emergency && MathF.Abs(plat.Speed) <= limSpeed)
            rate = plat.CoastDecel;
        plat.Speed = MoveToward(plat.Speed, target, rate * dt);

        if (plat.Direction == 0 && MathF.Abs(plat.Speed) < 0.02f)
        {
            Halt(plat, plat.AtObstacle);
            return;
        }

        var moveDir = plat.Speed >= 0f ? axis : -axis;
        var newPos = pos + axis * (plat.Speed * dt);

        // плавное притяжение к оси рельса (переходы диагональ <-> прямая)
        var center = TileCenter(tile);
        var rel = newPos - center;
        var lateral = rel - axis * Vector2.Dot(rel, axis);
        newPos -= lateral * MathF.Min(1f, 8f * dt);

        var newTile = TileAt(newPos, moveDir);
        if (newTile != tile)
        {
            if (!TryGetRail(railGridUid, railGrid, newTile, out var next))
            {
                Log.Warning($"GoobRail DEBUG derail(no-rail): grid={railGridUid} pos={pos} tile={tile} newTile={newTile} axis={axis} speed={plat.Speed} dir={plat.Direction} center={plat.Center}");
                LeaveRails(uid, plat, moveDir);
                return;
            }

            var nAxis = AxisOf(next);
            if (Vector2.Dot(nAxis, axis) < 0f)
                nAxis = -nAxis;
            if (Vector2.Dot(nAxis, axis) < 0.6f)
            {
                Log.Warning($"GoobRail DEBUG derail(bad-axis): grid={railGridUid} pos={pos} tile={tile} newTile={newTile} axis={axis} nAxis={nAxis} dot={Vector2.Dot(nAxis, axis)} next={next.Owner} proto={MetaData(next.Owner)?.EntityName} speed={plat.Speed}");
                LeaveRails(uid, plat, moveDir);
                return;
            }

            plat.Heading = nAxis;
        }

        // платформа повторяет ориентацию рельсового грида (иначе на повёрнутом гриде «нос» смотрит не туда)
        var newWorld = Vector2.Transform(newPos, railMatrix);
        var railRot = _xform.GetWorldRotation(railGridUid);
        if (MathF.Abs((float) Angle.ShortestDistance(_xform.GetWorldRotation(uid), railRot)) > 0.001f)
            _xform.SetWorldRotation(uid, railRot);
        _xform.SetWorldPosition(uid, newWorld - railRot.RotateVec(plat.Center));
    }

    /// <summary>
    /// Расстояние до ближайшей точки обязательной остановки (конец рельсов / резкий поворот / станция) или бесконечность.
    /// onlyStop != null — режим маршрута: тормозим только перед целевой станцией, промежуточные станции проезжаем.
    /// </summary>
    private float Probe(EntityUid gridUid, MapGridComponent grid, Vector2 pos, Vector2 dir, float horizon, EntityUid? onlyStop = null)
    {
        _probeAtStop = false;
        _probeAtTarget = false;
        var routeMode = onlyStop != null;
        bool IsStop(Entity<GoobRailComponent> r)
            => HasComp<GoobRailStopComponent>(r) && (!routeMode || r.Owner == onlyStop);

        var d = Vector2.Normalize(dir);
        var tile = TileAt(pos, d);
        if (!TryGetRail(gridUid, grid, tile, out var rail))
            return 0f;

        var axis = AxisOf(rail);
        if (Vector2.Dot(axis, d) < 0f)
            axis = -axis;

        if (IsStop(rail))
        {
            var ahead = Vector2.Dot(TileCenter(tile) - pos, axis);
            if (ahead > 0.06f)
            {
                _probeAtStop = true;
                _probeAtTarget = routeMode;
                return ahead;
            }
        }

        var p = pos;
        var trav = 0f;
        while (trav < horizon)
        {
            var np = p + axis * 0.5f;
            var nt = TileAt(np, axis);
            if (nt != tile)
            {
                var endDist = MathF.Max(0f, trav + Vector2.Dot(TileCenter(tile) - p, axis));
                if (!TryGetRail(gridUid, grid, nt, out var next))
                    return endDist;

                var nAxis = AxisOf(next);
                if (Vector2.Dot(nAxis, axis) < 0f)
                    nAxis = -nAxis;
                if (Vector2.Dot(nAxis, axis) < 0.6f)
                    return endDist;

                if (IsStop(next))
                {
                    var sd = trav + Vector2.Dot(TileCenter(nt) - p, axis);
                    if (sd > 0.06f)
                    {
                        _probeAtStop = true;
                        _probeAtTarget = routeMode;
                        return sd;
                    }
                }

                tile = nt;
                axis = nAxis;
            }

            p = np;
            trav += 0.5f;
        }

        return float.PositiveInfinity;
    }

    private static float MoveToward(float cur, float target, float delta)
    {
        if (MathF.Abs(target - cur) <= delta)
            return target;
        return cur + MathF.Sign(target - cur) * delta;
    }

    private static Vector2 TileCenter(Vector2i t) => new(t.X + 0.5f, t.Y + 0.5f);

    private static Vector2i TileAt(Vector2 pos, Vector2 dir)
    {
        var p = dir == Vector2.Zero ? pos : pos + Vector2.Normalize(dir) * 0.05f;
        return new Vector2i((int) MathF.Floor(p.X), (int) MathF.Floor(p.Y));
    }

    private Vector2 AxisOf(Entity<GoobRailComponent> rail)
    {
        var a = Transform(rail).LocalRotation + Angle.FromDegrees(rail.Comp.AxisDegrees);
        return new Vector2(MathF.Cos((float) a.Theta), MathF.Sin((float) a.Theta));
    }

    private bool TryGetRail(EntityUid gridUid, MapGridComponent grid, Vector2i tile, out Entity<GoobRailComponent> rail)
    {
        var en = _map.GetAnchoredEntitiesEnumerator(gridUid, grid, tile);
        while (en.MoveNext(out var e))
        {
            if (TryComp<GoobRailComponent>(e.Value, out var comp))
            {
                rail = (e.Value, comp);
                return true;
            }
        }

        rail = default;
        return false;
    }
}
