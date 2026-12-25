using System.Linq;
using System.Numerics;
using Content.Shared._Goob.RailPlatform;
using Content.Shared.Doors.Components;
using Content.Shared.Doors.Systems;
using Content.Shared.Popups;
using Robust.Server.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Timing;

namespace Content.Server._Goob.RailPlatform;

/// <summary>Единая система консолей платформы: управление ходом, вооружение, сканер ресурсов.</summary>
public sealed partial class GoobRailConsoleSystem : EntitySystem
{
    [Dependency] UserInterfaceSystem _ui = default!;
    [Dependency] GoobRailPlatformSystem _platform = default!;
    [Dependency] GoobRailTurretSystem _turret = default!;
    [Dependency] SharedDoorSystem _door = default!;
    [Dependency] IComponentFactory _factory = default!;
    [Dependency] SharedTransformSystem _xform = default!;
    [Dependency] SharedPopupSystem _popup = default!;
    [Dependency] IGameTiming _timing = default!;

    private float _acc;

    public override void Initialize()
    {
        SubscribeLocalEvent<GoobRailConsoleComponent, BoundUIOpenedEvent>(OnOpened);
        SubscribeLocalEvent<GoobRailConsoleComponent, GoobRailActionMsg>(OnAction);
        SubscribeLocalEvent<GoobRailConsoleComponent, BoundUIClosedEvent>(OnClosed);
    }

    private void OnOpened(EntityUid uid, GoobRailConsoleComponent comp, BoundUIOpenedEvent args)
        => Refresh(uid, comp);

    // оператор ушёл от консоли вооружения: турель замолкает (иначе строчила бы вхолостую до перегрева)
    private void OnClosed(EntityUid uid, GoobRailConsoleComponent comp, BoundUIClosedEvent args)
    {
        if (comp.Mode != GoobRailMode.Weapon || _ui.IsUiOpen(uid, GoobRailUiKey.Key))
            return;

        if (_turret.TryFindTurret(uid, out var t))
            _turret.CeaseFire(t);
    }

    public override void Update(float frameTime)
    {
        _acc += frameTime;
        if (_acc < 0.2f)
            return;

        _acc = 0f;
        var q = EntityQueryEnumerator<GoobRailConsoleComponent>();
        while (q.MoveNext(out var uid, out var comp))
        {
            if (_ui.IsUiOpen(uid, GoobRailUiKey.Key))
                Refresh(uid, comp);
        }
    }

    private void Refresh(EntityUid uid, GoobRailConsoleComponent c)
    {
        var s = new GoobRailConsoleState { Mode = c.Mode };

        switch (c.Mode)
        {
            case GoobRailMode.Drive:
                if (_platform.TryGetPlatform(uid, out var p))
                {
                    s.Linked = true;
                    s.Speed = p.Comp.Speed;
                    s.MaxSpeed = p.Comp.MaxSpeed;
                    s.Ahead = p.Comp.Ahead;
                    s.Lights = p.Comp.Lights;
                    s.Throttle = p.Comp.Throttle;
                    s.Notches = GoobRailPlatformComponent.Notches;
                    s.Stations = _platform.GetStations(p);
                    s.Doors = DoorInfos(p.Owner).Select(d => new GoobDoorEntry { Label = d.Label, State = d.State }).ToList();
                    s.EngineHeat = p.Comp.EngineHeat;
                    s.EngineLocked = p.Comp.EngineLocked;
                    s.EngineVentCd = MathF.Max(0f, (float) (p.Comp.NextVent - _timing.CurTime).TotalSeconds);
                    s.Fuel = p.Comp.Fuel;
                    s.FuelMax = p.Comp.FuelMax;
                    s.Hull = p.Comp.Hull;
                    s.Parked = p.Comp.Parked;
                    s.Auto = p.Comp.Auto;
                    s.Station = p.Comp.Station;
                    s.LoadFactor = p.Comp.LoadFactor;
                    s.CargoMass = p.Comp.CargoMass;
                    s.EffMax = p.Comp.EffectiveMaxSpeed;
                    s.Status = _platform.StatusOf(p.Comp);
                }
                break;

            case GoobRailMode.Weapon:
                if (_turret.TryFindTurret(uid, out var t))
                {
                    s.Linked = true;
                    s.Aim = t.Comp.Aim;
                    s.Current = t.Comp.Current;
                    s.Heat = t.Comp.Heat;
                    s.Focus = Math.Clamp(t.Comp.Focus / t.Comp.FocusTime * 100f, 0f, 100f);
                    s.Ammo = t.Comp.Ammo;
                    s.MagazineSize = t.Comp.MagazineSize;
                    s.Reserve = (int) t.Comp.Reserve;
                    s.ReloadLeft = MathF.Max(0f, t.Comp.ReloadLeft);
                    s.Overheated = t.Comp.Overheated;
                    s.Firing = t.Comp.Firing || t.Comp.BurstLeft > 0;
                    s.Sweep = t.Comp.Sweep;
                    s.BurstSize = t.Comp.BurstSize;
                    s.VentCd = _turret.VentCooldownLeft(t);
                }
                break;

            case GoobRailMode.Resource:
                s.Linked = true;
                s.Range = c.Range;
                s.Scan = c.Results;
                s.CooldownLeft = MathF.Max(0f, (float) (c.NextScan - _timing.CurTime).TotalSeconds);
                break;
        }

        _ui.SetUiState(uid, GoobRailUiKey.Key, s);
    }

    private void OnAction(EntityUid uid, GoobRailConsoleComponent comp, GoobRailActionMsg msg)
    {
        var user = msg.Actor;

        switch (comp.Mode)
        {
            case GoobRailMode.Drive:
                if (!_platform.TryGetPlatform(uid, out var p))
                    return;
                switch (msg.Action)
                {
                    case GoobRailAction.Forward: _platform.SetDirection(p, 1); break;
                    case GoobRailAction.Reverse: _platform.SetDirection(p, -1); break;
                    case GoobRailAction.Stop: _platform.SetDirection(p, 0); break;
                    case GoobRailAction.Emergency: _platform.EmergencyBrake(p); break;
                    case GoobRailAction.LightsToggle: _platform.ToggleLights(p); break;
                    case GoobRailAction.ThrottleSet: _platform.SetThrottle(p, msg.Value); break;
                    case GoobRailAction.DoorToggle: ToggleDoor(p, (int) msg.Value, user); break;
                    case GoobRailAction.RouteSelect: SelectRoute(p, (int) msg.Value, user); break;
                    case GoobRailAction.VentEngine: _platform.VentEngine(p); break;
                    case GoobRailAction.ParkToggle: _platform.ToggleParking(p); break;
                    case GoobRailAction.Horn: _platform.Horn(p); break;
                    case GoobRailAction.AutoCycle: _platform.CycleAutopilot(p); break;
                }
                break;

            case GoobRailMode.Weapon:
                if (!_turret.TryFindTurret(uid, out var t))
                    return;
                switch (msg.Action)
                {
                    case GoobRailAction.AimDelta: _turret.AimDelta(t, msg.Value); break;
                    case GoobRailAction.AimCenter: _turret.AimCenter(t); break;
                    case GoobRailAction.FireToggle: _turret.ToggleFire(t, user); break;
                    case GoobRailAction.Burst: _turret.Burst(t, user); break;
                    case GoobRailAction.SweepToggle: _turret.ToggleSweep(t); break;
                    case GoobRailAction.BurstCycle: _turret.CycleBurst(t); break;
                    case GoobRailAction.VentTurret: _turret.Vent(t); break;
                    case GoobRailAction.Reload: _turret.Reload(t); break;
                }
                break;

            case GoobRailMode.Resource:
                if (msg.Action == GoobRailAction.Scan)
                    Scan((uid, comp), user);
                else if (msg.Action == GoobRailAction.RangeCycle)
                    comp.Range = comp.Range < 300f ? 400f : comp.Range < 600f ? 800f : 200f;
                break;
        }

        Refresh(uid, comp);
    }

    /// <summary>Двери платформы с метками «Корма/Нос · левый/средний/правый» — порядок совпадает с кнопками пульта.</summary>
    private List<(EntityUid Uid, string Label, byte State)> DoorInfos(EntityUid platform)
    {
        var list = new List<(EntityUid, Vector2, DoorState)>();
        var inv = _xform.GetInvWorldMatrix(platform);
        var q = EntityQueryEnumerator<DoorComponent, TransformComponent>();
        while (q.MoveNext(out var e, out var door, out var xf))
        {
            if (xf.GridUid != platform)
                continue;

            list.Add((e, Vector2.Transform(_xform.GetWorldPosition(xf), inv), door.State));
        }

        // корма (север, y>4) первой, внутри стороны — слева направо
        list.Sort((a, b) => a.Item2.Y != b.Item2.Y
            ? b.Item2.Y.CompareTo(a.Item2.Y)
            : a.Item2.X.CompareTo(b.Item2.X));

        var result = new List<(EntityUid, string, byte)>();
        var counters = new Dictionary<string, int>();
        foreach (var (e, local, state) in list)
        {
            // бортовые двери по краям, внутренние (переборки, носовой шлюз) — отдельно
            var side = local.Y < 1.5f ? "Южный борт" : local.Y > 7.5f ? "Северный борт" : "Внутренний";
            counters.TryGetValue(side, out var n);
            counters[side] = n + 1;
            var st = state switch
            {
                DoorState.Open => (byte) 1,
                DoorState.Opening or DoorState.Closing => (byte) 2,
                _ => (byte) 0,
            };
            result.Add((e, $"{side} {n + 1}", st));
        }

        return result;
    }

    private void ToggleDoor(Entity<GoobRailPlatformComponent> plat, int index, EntityUid user)
    {
        var doors = DoorInfos(plat.Owner);
        if (index < 0 || index >= doors.Count)
            return;

        // бортовые двери на ходу заблокированы
        if (MathF.Abs(plat.Comp.Speed) > 0.1f && !doors[index].Label.StartsWith("Внутренний"))
        {
            _popup.PopupEntity("Бортовые двери заблокированы на ходу.", plat, user);
            return;
        }

        // user: null — пульт открывает двери без проверки доступа
        if (!_door.TryToggleDoor(doors[index].Uid, user: null))
            _popup.PopupEntity("Дверь не отвечает.", plat, user);
    }

    private void SelectRoute(Entity<GoobRailPlatformComponent> plat, int index, EntityUid user)
    {
        if (index < 0)
        {
            plat.Comp.Auto = GoobRailAutopilot.Off;
            plat.Comp.RouteTarget = null;
            plat.Comp.RouteName = string.Empty;
            return;
        }

        var stations = _platform.GetStationsRaw(plat);
        if (index >= stations.Count)
            return;

        _platform.SelectRoute(plat, stations[index].Uid, stations[index].Name);
        _popup.PopupEntity($"Автоведение: {stations[index].Name}.", plat, user);
    }

    private void Scan(Entity<GoobRailConsoleComponent> ent, EntityUid user)
    {
        var comp = ent.Comp;
        if (_timing.CurTime < comp.NextScan)
        {
            _popup.PopupEntity("Сканер перезаряжается.", ent, user);
            return;
        }

        comp.NextScan = _timing.CurTime + TimeSpan.FromSeconds(comp.Cooldown * comp.Range / 400f);
        comp.Results = new List<GoobScanEntry>();

        if (!_factory.TryGetRegistration(comp.Target, out var reg))
        {
            _popup.PopupEntity($"Неизвестная цель сканирования: {comp.Target}.", ent, user);
            return;
        }

        var origin = _xform.GetMapCoordinates(ent);
        var hits = new List<System.Numerics.Vector2>();
        foreach (var (uid, _) in EntityManager.GetAllComponents(reg.Type))
        {
            var m = _xform.GetMapCoordinates(uid);
            if (m.MapId != origin.MapId)
                continue;

            var d = m.Position - origin.Position;
            if (d.Length() <= comp.Range)
                hits.Add(d);
        }

        hits.Sort((a, b) => a.LengthSquared().CompareTo(b.LengthSquared()));

        // группируем жилы в залежи: центр залежи - центроид её жил, ближайшие залежи первыми
        var centers = new List<(System.Numerics.Vector2 Sum, int Count)>();
        foreach (var h in hits)
        {
            var merged = false;
            for (var i = 0; i < centers.Count; i++)
            {
                var c = centers[i];
                if ((c.Sum / c.Count - h).Length() <= comp.ClusterRadius)
                {
                    centers[i] = (c.Sum + h, c.Count + 1);
                    merged = true;
                    break;
                }
            }

            if (!merged)
                centers.Add((h, 1));
        }

        centers.Sort((a, b) => (a.Sum / a.Count).LengthSquared().CompareTo((b.Sum / b.Count).LengthSquared()));

        for (var i = 0; i < Math.Min(comp.MaxResults, centers.Count); i++)
        {
            var d = centers[i].Sum / centers[i].Count;
            var bearing = (90f - MathHelper.RadiansToDegrees(MathF.Atan2(d.Y, d.X)) + 360f) % 360f;
            comp.Results.Add(new GoobScanEntry(bearing, d.Length(), centers[i].Count));
        }

        _popup.PopupEntity(
            comp.Results.Count == 0
                ? $"Ресурсов в радиусе {comp.Range:0} м не обнаружено."
                : $"Обнаружено залежей: {centers.Count} (жил: {hits.Count}).",
            ent, user);
    }
}