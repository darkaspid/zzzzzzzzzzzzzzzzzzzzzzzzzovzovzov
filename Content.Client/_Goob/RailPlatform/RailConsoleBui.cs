using System.Linq;
using System.Numerics;
using Content.Shared._Goob.RailPlatform;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using Robust.Shared.Timing;

namespace Content.Client._Goob.RailPlatform;

public sealed class GoobRailConsoleBui : BoundUserInterface
{
    private DefaultWindow? _window;
    private BoxContainer? _root;
    private GoobRailMode? _built;
    private readonly Label _l1 = new() { Text = "..." };
    private readonly Label _l2 = new();
    private readonly Label _l3 = new();
    private readonly ProgressBar _barHeat = new() { MinValue = 0, MaxValue = 100, MinHeight = 12 };
    private readonly ProgressBar _barFuel = new() { MinValue = 0, MaxValue = 100, MinHeight = 12 };
    private readonly ProgressBar _barHull = new() { MinValue = 0, MaxValue = 100, MinHeight = 12 };
    private readonly ProgressBar _bar = new() { MinValue = 0, MaxValue = 1, MinHeight = 18 };
    private readonly RailScanDisplay _radar = new();
    private readonly Slider _throttle = new()
    {
        MinValue = 0f,
        MaxValue = GoobRailPlatformComponent.Notches,
        HorizontalExpand = true,
    };
    private BoxContainer? _routeBox;
    private BoxContainer? _doorBox;
    private string _stationsSig = string.Empty;
    private string _doorsSig = string.Empty;

    public GoobRailConsoleBui(EntityUid owner, Enum uiKey) : base(owner, uiKey) { }

    protected override void Open()
    {
        base.Open();
        _window = new DefaultWindow { Title = "Рельсовая платформа", MinWidth = 340 };
        _window.OnClose += Close;
        _root = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 6 };
        _window.Contents.AddChild(_root);
        _throttle.OnValueChanged += _ =>
            SendMessage(new GoobRailActionMsg(GoobRailAction.ThrottleSet, _throttle.Value));
        _window.OpenCentered();
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
            _window?.Dispose();
    }

    private Button Btn(string text, GoobRailAction action, float value = 0f, Color? tint = null)
    {
        var b = new Button { Text = text, HorizontalExpand = true };
        b.OnPressed += _ => SendMessage(new GoobRailActionMsg(action, value));
        b.ModulateSelfOverride = tint is { } t
            ? new Color(t.R * 0.7f + 0.12f, t.G * 0.7f + 0.14f, t.B * 0.7f + 0.08f)
            : new Color(0.72f, 0.78f, 0.58f);
        return b;
    }

    private static string AutoName(GoobRailAutopilot a) => a switch
    {
        GoobRailAutopilot.NextStop => "до станции",
        GoobRailAutopilot.Shuttle => "челнок",
        GoobRailAutopilot.Route => "маршрут",
        _ => "выкл",
    };

    private static BoxContainer Row(params Control[] items)
    {
        var r = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 4, HorizontalExpand = true };
        foreach (var i in items)
            r.AddChild(i);
        return r;
    }

    private void Build(GoobRailMode mode)
    {
        if (_root == null || _window == null)
            return;

        _built = mode;
        _stationsSig = _doorsSig = string.Empty;
        _root.AddChild(_l1);
        _root.AddChild(_l2);

        switch (mode)
        {
            case GoobRailMode.Drive:
                _window.Title = "Управление платформой";
                _root.AddChild(_l3);
                _root.AddChild(_bar);
                _root.AddChild(Row(
                    Btn("◄ Назад", GoobRailAction.Reverse),
                    Btn("■ Стоп", GoobRailAction.Stop),
                    Btn("Вперёд ►", GoobRailAction.Forward)));
                _root.AddChild(_throttle);
                _root.AddChild(_barHeat);
                _root.AddChild(_barFuel);
                _root.AddChild(_barHull);
                _root.AddChild(Row(
                    Btn("Охладить двигатель", GoobRailAction.VentEngine, 0f, new Color(0.6f, 0.85f, 1f)),
                    Btn("Стоянка", GoobRailAction.ParkToggle)));
                _root.AddChild(Row(
                    Btn("Автопилот", GoobRailAction.AutoCycle, 0f, new Color(0.6f, 1f, 0.7f)),
                    Btn("Гудок", GoobRailAction.Horn),
                    Btn("Прожекторы", GoobRailAction.LightsToggle, 0f, new Color(1f, 0.95f, 0.6f))));
                _routeBox = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 4 };
                _doorBox = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 4 };
                _root.AddChild(_routeBox);
                _root.AddChild(_doorBox);
                _root.AddChild(Btn("АВАРИЙНЫЙ ТОРМОЗ", GoobRailAction.Emergency, 0f, new Color(1f, 0.35f, 0.3f)));
                break;

            case GoobRailMode.Weapon:
                _window.Title = "Вооружение платформы";
                _root.AddChild(_bar);
                _root.AddChild(Row(
                    Btn("◄◄ 45°", GoobRailAction.AimDelta, 45f),
                    Btn("◄ 15°", GoobRailAction.AimDelta, 15f),
                    Btn("Центр", GoobRailAction.AimCenter),
                    Btn("15° ►", GoobRailAction.AimDelta, -15f),
                    Btn("45° ►►", GoobRailAction.AimDelta, -45f)));
                _root.AddChild(Row(
                    Btn("Очередь", GoobRailAction.Burst, 0f, new Color(1f, 0.8f, 0.3f)),
                    Btn("Огонь вкл/выкл", GoobRailAction.FireToggle, 0f, new Color(1f, 0.45f, 0.35f))));
                _root.AddChild(Row(
                    Btn("Слежение за целью", GoobRailAction.SweepToggle),
                    Btn("Размер очереди", GoobRailAction.BurstCycle)));
                _root.AddChild(Row(
                    Btn("Перезарядить", GoobRailAction.Reload),
                    Btn("Продуть стволы", GoobRailAction.VentTurret, 0f, new Color(0.6f, 0.85f, 1f))));
                _root.AddChild(new Label { Text = "Нагрев стволов:" });
                _root.AddChild(_barHeat);
                _root.AddChild(new Label { Text = "Магазин:" });
                _root.AddChild(_barFuel);
                break;

            case GoobRailMode.Resource:
                _window.Title = "Сканер ресурсов";
                _root.AddChild(_radar);
                _root.AddChild(Row(
                    Btn("Сканировать", GoobRailAction.Scan, 0f, new Color(0.5f, 1f, 0.6f)),
                    Btn("Дальность", GoobRailAction.RangeCycle)));
                break;
        }
    }

    private void UpdateRouteButtons(List<GoobStationEntry> stations)
    {
        if (_routeBox == null)
            return;

        var sig = string.Join(";", stations.Select(x => $"{x.Name}:{x.Distance:0}:{x.Selected}"));
        if (sig == _stationsSig)
            return;

        _stationsSig = sig;
        ClearChildren(_routeBox);
        if (stations.Count == 0)
            return;

        _routeBox.AddChild(new Label { Text = "Автоведение — станция:" });
        var any = false;
        for (var i = 0; i < stations.Count; i++)
        {
            var st = stations[i];
            var idx = i;
            any |= st.Selected;
            _routeBox.AddChild(Btn(
                st.Selected ? $"■ {st.Name} ({st.Distance:0} м)" : $"→ {st.Name} ({st.Distance:0} м)",
                GoobRailAction.RouteSelect, idx,
                st.Selected ? new Color(0.6f, 1f, 0.7f) : null));
        }

        if (any)
            _routeBox.AddChild(Btn("✕ Снять маршрут", GoobRailAction.RouteSelect, -1f, new Color(1f, 0.6f, 0.5f)));
    }

    private void UpdateDoorButtons(List<GoobDoorEntry> doors)
    {
        if (_doorBox == null)
            return;

        var sig = string.Join(";", doors.Select(x => $"{x.Label}:{x.State}"));
        if (sig == _doorsSig)
            return;

        _doorsSig = sig;
        ClearChildren(_doorBox);
        if (doors.Count == 0)
            return;

        _doorBox.AddChild(new Label { Text = "Двери:" });
        var row = new WrapContainer { SeparationOverride = 4, HorizontalExpand = true };
        for (var i = 0; i < doors.Count; i++)
        {
            var d = doors[i];
            var idx = i;
            var txt = d.State == 1 ? "открыта" : d.State == 2 ? "…" : "закрыта";
            row.AddChild(Btn($"{d.Label}: {txt}", GoobRailAction.DoorToggle, idx));
        }

        _doorBox.AddChild(row);
    }

    private static void ClearChildren(Control parent)
    {
        foreach (var c in parent.Children.ToArray())
        {
            parent.RemoveChild(c);
            c.Dispose();
        }
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        if (state is not GoobRailConsoleState s)
            return;

        if (_built != s.Mode)
            Build(s.Mode);

        if (!s.Linked)
        {
            _l1.Text = "Консоль не связана с оборудованием платформы.";
            return;
        }

        switch (s.Mode)
        {
            case GoobRailMode.Drive:
                _l1.Text = $"Статус: {s.Status}" + (s.Station != string.Empty ? $"\nСтанция: {s.Station} (заправка и ремонт)" : string.Empty);
                var ahead = MathF.Abs(s.Speed) > 0.05f && s.Ahead < 1000f
                    ? $"\nДо остановки (станция / конец пути): {s.Ahead:0.0} м"
                    : string.Empty;
                _l2.Text = $"Скорость: {MathF.Abs(s.Speed):0.0} м/с  (макс. {s.EffMax:0.0}){ahead}\nПрожекторы: {(s.Lights ? "вкл" : "выкл")}    Стоянка: {(s.Parked ? "ВКЛ" : "выкл")}";
                if (!_throttle.Grabbed)
                    _throttle.SetValueWithoutEvent(s.Throttle);
                var th = Math.Clamp((int) MathF.Round(s.Throttle), 0, s.Notches);
                var notches = new string('▮', th) + new string('▯', Math.Max(0, s.Notches - th));
                _l3.Text = $"Тяга: {notches} {s.Throttle:0.0}/{s.Notches}    Автопилот: {AutoName(s.Auto)}\n"
                    + $"Двигатель: {s.EngineHeat:0}%{(s.EngineLocked ? " ПЕРЕГРЕВ" : string.Empty)}    Охлаждение: {(s.EngineVentCd > 0.5f ? $"{s.EngineVentCd:0} с" : "готово")}\n"
                    + $"Топливо: {s.Fuel:0}/{s.FuelMax:0}    Корпус: {s.Hull:0}%\n"
                    + $"Груз: {s.CargoMass:0} кг (инертность x{s.LoadFactor:0.00})";
                _bar.MaxValue = MathF.Max(1f, s.EffMax);
                _bar.Value = MathF.Abs(s.Speed);
                _barHeat.Value = s.EngineHeat;
                _barFuel.MaxValue = MathF.Max(1f, s.FuelMax);
                _barFuel.Value = s.Fuel;
                _barHull.Value = s.Hull;
                UpdateRouteButtons(s.Stations);
                UpdateDoorButtons(s.Doors);
                break;

            case GoobRailMode.Weapon:
                _l1.Text = s.Overheated ? "ПЕРЕГРЕВ: стрельба заблокирована" : s.ReloadLeft > 0f ? $"Перезарядка: {s.ReloadLeft:0.0} с" : s.Ammo <= 0 ? "НЕТ БОЕПРИПАСОВ" : s.Firing ? "Огонь!" : "Готов";
                _l2.Text = $"Азимут: {s.Current:0}° (цель {s.Aim:0}°)   Наводка: {s.Focus:0}%\nСлежение: {(s.Sweep ? "ВКЛ" : "выкл")}   Очередь: {s.BurstSize}\nПатроны: {s.Ammo}/{s.MagazineSize}   Запас: {s.Reserve}\nПродувка: {(s.VentCd > 0.5f ? $"{s.VentCd:0} с" : "готова")}";
                _bar.MaxValue = 100f;
                _bar.Value = s.Focus;
                _barHeat.Value = s.Heat;
                _barFuel.MaxValue = MathF.Max(1f, s.MagazineSize);
                _barFuel.Value = s.Ammo;
                break;

            case GoobRailMode.Resource:
                _radar.Set(s.Scan, s.Range);
                _l1.Text = s.CooldownLeft > 0.05f ? $"Перезарядка: {s.CooldownLeft:0.0} с" : $"Радиус: {s.Range:0} м. Готов к сканированию";
                var lines = new List<string>();
                foreach (var e in s.Scan)
                    lines.Add($"{e.Bearing:0}°  {e.Distance:0} м  x{e.Count}");
                _l2.Text = lines.Count == 0 ? "Целей нет" : string.Join("\n", lines);
                break;
        }
    }
}

/// <summary>Круглый радар с вращающейся развёрткой и метками залежей.</summary>
public sealed class RailScanDisplay : Control
{
    private List<GoobScanEntry> _entries = new();
    private float _range = 400f;
    private float _t;

    public RailScanDisplay()
    {
        MinSize = new Vector2(260, 260);
    }

    public void Set(List<GoobScanEntry> entries, float range)
    {
        _entries = entries;
        _range = MathF.Max(1f, range);
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        _t += args.DeltaSeconds;
    }

    protected override void Draw(DrawingHandleScreen h)
    {
        var size = new Vector2(PixelSize.X, PixelSize.Y);
        var c = size / 2f;
        var r = MathF.Min(size.X, size.Y) / 2f - 8f;
        var phos = new Color(0.55f, 0.95f, 0.35f);
        var dim = new Color(0.20f, 0.42f, 0.14f);
        var frame = new Color(0.40f, 0.44f, 0.30f);
        var amber = new Color(1f, 0.72f, 0.18f);

        // лимб и экран
        h.DrawCircle(c, r + 6f, new Color(0.09f, 0.10f, 0.08f));
        h.DrawCircle(c, r + 6f, frame, false);
        h.DrawCircle(c, r + 3f, new Color(0.02f, 0.03f, 0.02f));
        h.DrawCircle(c, r, new Color(0.03f, 0.07f, 0.03f));

        // сканлайны
        for (var y = -r; y < r; y += 4f)
        {
            var hw = MathF.Sqrt(MathF.Max(0f, r * r - y * y));
            h.DrawLine(c + new Vector2(-hw, y), c + new Vector2(hw, y), new Color(0f, 0f, 0f, 0.22f));
        }

        // кольца дальности и сетка
        for (var i = 1; i <= 4; i++)
            h.DrawCircle(c, r * i / 4f, dim, false);
        h.DrawLine(c - new Vector2(r, 0), c + new Vector2(r, 0), dim);
        h.DrawLine(c - new Vector2(0, r), c + new Vector2(0, r), dim);
        var dg = r * 0.7071f;
        h.DrawLine(c - new Vector2(dg, dg), c + new Vector2(dg, dg), new Color(0.12f, 0.26f, 0.09f));
        h.DrawLine(c - new Vector2(dg, -dg), c + new Vector2(dg, -dg), new Color(0.12f, 0.26f, 0.09f));

        // деления азимута: через 10 градусов, длинные через 30, кардинальные ярче
        for (var d = 0; d < 360; d += 10)
        {
            var a = MathHelper.DegreesToRadians(d);
            var u = new Vector2(MathF.Sin(a), -MathF.Cos(a));
            var len = d % 90 == 0 ? 14f : d % 30 == 0 ? 9f : 5f;
            h.DrawLine(c + u * (r - len), c + u * r, d % 90 == 0 ? amber : d % 30 == 0 ? phos : dim);
        }

        // развёртка со шлейфом
        var sweep = _t * 1.6f;
        for (var i = 0; i < 18; i++)
        {
            var a = sweep - i * 0.04f;
            var col = new Color(0.55f, 0.95f, 0.35f, 0.55f * (1f - i / 18f));
            h.DrawLine(c, c + new Vector2(MathF.Sin(a), -MathF.Cos(a)) * r, col);
        }

        // метки залежей: заполненная точка, кольцо и прицельные засечки
        foreach (var e in _entries)
        {
            var b = MathHelper.DegreesToRadians(e.Bearing);
            var d = MathF.Min(1f, e.Distance / _range) * r;
            var p = c + new Vector2(MathF.Sin(b), -MathF.Cos(b)) * d;
            var rad = 3f + MathF.Min(e.Count, 6);
            h.DrawCircle(p, rad, amber);
            h.DrawCircle(p, rad + 4f, new Color(1f, 0.72f, 0.18f, 0.55f), false);
            h.DrawLine(p + new Vector2(-rad - 8f, 0), p + new Vector2(-rad - 3f, 0), amber);
            h.DrawLine(p + new Vector2(rad + 3f, 0), p + new Vector2(rad + 8f, 0), amber);
            h.DrawLine(p + new Vector2(0, -rad - 8f), p + new Vector2(0, -rad - 3f), amber);
            h.DrawLine(p + new Vector2(0, rad + 3f), p + new Vector2(0, rad + 8f), amber);
        }

        h.DrawCircle(c, 3f, phos);
        h.DrawCircle(c, 7f, phos, false);

        // уголки рамки
        foreach (var sx in new[] { -1f, 1f })
        {
            foreach (var sy in new[] { -1f, 1f })
            {
                var p = c + new Vector2(sx * (size.X / 2f - 3f), sy * (size.Y / 2f - 3f));
                h.DrawLine(p, p - new Vector2(sx * 16f, 0f), amber);
                h.DrawLine(p, p - new Vector2(0f, sy * 16f), amber);
            }
        }
    }
}