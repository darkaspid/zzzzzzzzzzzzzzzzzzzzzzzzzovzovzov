using System.Linq;
using System.Numerics;
using Content.Shared._Rim.Medical;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;

namespace Content.Client._Rim.Medical;

/// <summary>Окно здоровья: слева карта тела, справа состояние и ранения.</summary>
public sealed partial class RimHealthWindow : DefaultWindow
{
    public event Action<NetEntity, int>? OnPriority;
    public event Action<NetEntity, int, RimProcedure>? OnPlan;
    public event Action<NetEntity, string>? OnTourniquetOff;
    private int _priority;
    public NetEntity Patient;

    private readonly RimBodyMap _map = new();
    private readonly BoxContainer _summary = new() { Orientation = BoxContainer.LayoutOrientation.Vertical };
    private readonly BoxContainer _list = new() { Orientation = BoxContainer.LayoutOrientation.Vertical };
    private readonly Button _healthy = new() { Text = Loc.GetString("rim-ui-show-all"), ToggleMode = true };

    private RimHealthStateEvent? _state;
    private string? _region;

    public RimHealthWindow()
    {
        Title = Loc.GetString("rim-ui-title");
        MinSize = new Vector2(760, 560);

        var left = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical };
        left.AddChild(_map);
        left.AddChild(_healthy);

        var right = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, HorizontalExpand = true, Margin = new Thickness(8, 0, 0, 0) };
        right.AddChild(_summary);
        var scroll = new ScrollContainer { VerticalExpand = true, HorizontalExpand = true };
        scroll.AddChild(_list);
        right.AddChild(scroll);

        var root = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal };
        root.AddChild(left);
        root.AddChild(right);
        Contents.AddChild(root);

        _healthy.OnToggled += _ => Rebuild();
        _map.OnRegion += region =>
        {
            _region = _region == region ? null : region;
            Rebuild();
        };
    }

    public void Update(RimHealthStateEvent state)
    {
        Patient = state.Patient;
        _state = state;
        Rebuild();
    }

    private static Label Line(string text, Color? color = null) => new() { Text = text, FontColorOverride = color };

    private static string Percent(float value) => $"{(int) MathF.Round(value * 100)}%";

    private static Color Grade(float health) => health switch
    {
        >= 0.99f => Color.LightGray,
        >= 0.7f => Color.Yellow,
        >= 0.35f => Color.Orange,
        _ => Color.Red,
    };

    private static string Key(string group, Enum value) => Loc.GetString($"rim-{group}-{value.ToString().ToLowerInvariant()}");

    private void Text(string key, Color? color = null, params (string, object)[] args) =>
        _summary.AddChild(Line(Loc.GetString(key, args), color));

    private void Summary(RimHealthStateEvent s)
    {
        Text("rim-ui-consciousness", Grade(s.Consciousness), ("v", Percent(s.Consciousness)));
        Text("rim-ui-pain", Grade(1 - s.Pain), ("v", Percent(s.Pain)));
        if (s.HasHeart)
            Text("rim-ui-pulse", s.HeartRate is < 45 or > 120 ? Color.Red : Color.LightGray, ("v", (int) s.HeartRate));
        if (s.Bleed > 0.05f)
            Text("rim-ui-bleeding", Color.Red, ("v", s.Bleed.ToString("0.0")));

        if (s.Full)
        {
            if (s.HasHeart)
            {
                // нижнее давление оцениваем по среднему
                var pressure = $"{(int) (s.Pressure * 1.3f)}/{(int) (s.Pressure * 0.85f)}";
                Text("rim-ui-pressure", Grade(Math.Clamp(s.Pressure / 85f, 0, 1)), ("v", pressure), ("rhythm", Key("rhythm", s.Rhythm)));
            }
            if (!s.Machine)
                Text("rim-ui-spo2", Grade(Math.Clamp((s.SpO2 - 0.6f) / 0.37f, 0, 1)), ("v", Percent(s.SpO2)));
            Text("rim-ui-temperature", null, ("v", s.Temperature.ToString("0.0")));
            if (s.HasBlood)
                Text("rim-ui-blood", Grade(s.Blood), ("v", Percent(s.Blood)));
            if (s.Shock != RimShock.None)
                Text("rim-ui-shock", Color.Red, ("v", Key("shock", s.Shock)));

            foreach (var (key, value, min) in new[]
                     {
                         ("toxin", s.Toxin * 100, 2f), ("radiation", s.Radiation * 100, 2f), ("sepsis", s.Sepsis * 100, 3f),
                         ("braindamage", s.BrainDamage * 100, 2f), ("skull", s.Skull, 5f), ("pericardium", s.Pericardium, 10f),
                         ("hemothorax", s.Hemothorax, 30f), ("abdomen", s.Abdomen, 30f),
                         ("air-right", s.AirRight * 100, 5f), ("air-left", s.AirLeft * 100, 5f),
                     })
            {
                if (value > min)
                    Text($"rim-ui-{key}", Color.Orange, ("v", (int) value));
            }
        }

        if (s.DeathCause != null)
            Text("rim-ui-death", Color.Red, ("v", s.DeathCause));
        if (s.Operation is { } procedure)
            Text("rim-ui-operation", Color.Cyan, ("name", Key("procedure", procedure)), ("step", s.Step + 1), ("steps", s.Steps), ("tool", Key("tool", s.NextTool)));

        foreach (var cavity in s.CavityProcedures)
        {
            var button = new Button { Text = Key("procedure", cavity), HorizontalAlignment = HAlignment.Left };
            button.OnPressed += _ => OnPlan?.Invoke(Patient, 0, cavity);
            _summary.AddChild(button);
        }

        foreach (var region in s.Tourniquets)
        {
            var button = new Button { Text = Loc.GetString("rim-ui-tourniquet-off", ("v", Loc.GetString($"rim-region-{region.ToLowerInvariant()}"))), HorizontalAlignment = HAlignment.Left };
            button.OnPressed += _ => OnTourniquetOff?.Invoke(Patient, region);
            _summary.AddChild(button);
        }

        var caps = new GridContainer { Columns = 3 };
        foreach (var (cap, value) in s.Capacities)
        {
            var label = Line($"{Key("cap", cap)}: {Percent(value)}", Grade(value));
            label.Margin = new Thickness(0, 0, 14, 0);
            caps.AddChild(label);
        }
        _summary.AddChild(caps);
    }

    private string Describe(RimHealthStateEvent s, RimInjuryView injury)
    {
        var material = s.Material is "mech" or "plant" ? $"-{s.Material}" : "";
        var text = $"   {Loc.GetString($"rim-injury-{injury.Type.ToString().ToLowerInvariant()}{material}")} ({injury.Severity:0})";

        void Add(bool condition, string key, params (string, object)[] args)
        {
            if (condition)
                text += $" · {Loc.GetString(key, args)}";
        }

        Add(injury.Bleed > 0.05f, "rim-ui-flow", ("v", injury.Bleed.ToString("0.0")));
        Add(injury.Packed, "rim-ui-packed");
        Add(injury.Dressing > 0 && !injury.Packed, injury.Soak >= 0.8f ? "rim-ui-soaked" : "rim-ui-dressed");
        Add(injury.Repaired, "rim-ui-repaired");
        Add(injury.Splinted && !injury.Fixed, "rim-ui-splinted");
        Add(injury.Fixed, "rim-ui-fixed");
        Add(injury.Foreign, "rim-ui-foreign");
        // без анализатора видно только явное нагноение
        Add(s.Full ? injury.Bacteria > 0.08f : injury.Bacteria > 0.45f, "rim-ui-infection", ("v", Percent(injury.Bacteria)));
        return text;
    }

    private void Rebuild()
    {
        if (_state is not { } s)
            return;

        _summary.RemoveAllChildren();
        _list.RemoveAllChildren();
        Summary(s);

        var regions = s.Parts
            .GroupBy(p => p.Region)
            .ToDictionary(g => g.Key, g => (Health: g.Min(p => p.Health), Missing: g.All(p => p.Missing), Bad: g.Any(p => p.Injuries.Count > 0)));
        var wounds = s.Parts.Where(p => p.Injuries.Count > 0).Select(p => (p.X, p.Y, p.Injuries.Sum(i => i.Severity))).ToList();
        _map.Set(regions, wounds, _region);

        var shown = 0;
        foreach (var part in s.Parts.OrderByDescending(p => p.Injuries.Sum(i => i.Bleed * 50 + i.Severity)))
        {
            if (_region != null && part.Region != _region || !_healthy.Pressed && part.Injuries.Count == 0)
                continue;
            // защита от тысяч контролов после взрыва
            if (++shown > 80)
                break;

            var header = part.Missing ? $"{part.Name} — {Loc.GetString("rim-ui-missing")}" : $"{part.Name} — {Percent(part.Health)}";
            _list.AddChild(Line(header, part.Missing ? Color.DarkGray : Grade(part.Health)));

            foreach (var injury in part.Injuries)
            {
                var id = injury.Id;
                var button = new Button { Text = Describe(s, injury), ToolTip = Loc.GetString("rim-ui-priority"), ToggleMode = true };
                button.Pressed = id == _priority;
                button.OnPressed += _ =>
                {
                    _priority = id;
                    OnPriority?.Invoke(Patient, id);
                };
                _list.AddChild(button);

                if (id != _priority)
                    continue;

                var row = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal };
                foreach (var procedure in injury.Procedures)
                {
                    var plan = new Button { Text = Key("procedure", procedure) };
                    plan.OnPressed += _ => OnPlan?.Invoke(Patient, id, procedure);
                    row.AddChild(plan);
                }
                _list.AddChild(row);
            }
        }

        if (shown == 0)
            _list.AddChild(Line(Loc.GetString("rim-ui-healthy")));
    }
}

/// <summary>Силуэт из прямоугольников. Клик по зоне фильтрует список.</summary>
public sealed partial class RimBodyMap : Control
{
    public event Action<string>? OnRegion;

    // пациент смотрит на нас: его правая сторона слева
    private static readonly (string Region, float X, float Y, float W, float H)[] Zones =
    {
        ("Head", 90, 5, 60, 60), ("Neck", 106, 67, 28, 16), ("Chest", 76, 85, 88, 90), ("Groin", 80, 177, 80, 55),
        ("RArm", 44, 87, 28, 125), ("LArm", 168, 87, 28, 125), ("RHand", 40, 215, 32, 34), ("LHand", 168, 215, 32, 34),
        ("RLeg", 82, 235, 35, 150), ("LLeg", 123, 235, 35, 150), ("RFoot", 70, 388, 47, 24), ("LFoot", 123, 388, 47, 24),
        ("Wings", 6, 20, 34, 60), ("Tail", 188, 270, 40, 90),
    };

    private Dictionary<string, (float Health, bool Missing, bool Bad)> _regions = new();
    private string? _selected;
    private List<(float X, float Y, float Severity)> _wounds = new();

    public RimBodyMap()
    {
        MinSize = new Vector2(236, 420);
        MouseFilter = MouseFilterMode.Stop;
    }

    public void Set(Dictionary<string, (float, bool, bool)> regions, List<(float, float, float)> wounds, string? selected)
    {
        _wounds = wounds;
        _regions = regions;
        _selected = selected;
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        foreach (var zone in Zones)
        {
            if (!_regions.TryGetValue(zone.Region, out var info))
                continue;

            var box = UIBox2.FromDimensions(new Vector2(zone.X, zone.Y) * UIScale, new Vector2(zone.W, zone.H) * UIScale);
            var color = info.Missing ? Color.FromHex("#222222")
                : !info.Bad ? Color.FromHex("#3d7a4a")
                : info.Health >= 0.7f ? Color.FromHex("#b7a42f")
                : info.Health >= 0.35f ? Color.FromHex("#c56a22")
                : Color.FromHex("#a82a2a");

            handle.DrawRect(box, color);
            handle.DrawRect(box, _selected == zone.Region ? Color.White : Color.Black, false);
        }

        // метки на настоящих координатах ран: 185 см роста на 405 пикселей карты
        foreach (var (x, y, severity) in _wounds)
        {
            var point = new Vector2(120 + x * 2.6f, 408 - y * 2.2f) * UIScale;
            handle.DrawCircle(point, Math.Clamp(1.5f + severity / 12f, 2, 6) * UIScale, Color.FromHex("#ff2020"));
        }
    }

    protected override void KeyBindDown(GUIBoundKeyEventArgs args)
    {
        base.KeyBindDown(args);
        if (args.Function != Robust.Shared.Input.EngineKeyFunctions.UIClick)
            return;

        var pos = args.RelativePosition;
        foreach (var zone in Zones)
        {
            if (pos.X < zone.X || pos.X > zone.X + zone.W || pos.Y < zone.Y || pos.Y > zone.Y + zone.H)
                continue;
            OnRegion?.Invoke(zone.Region);
            args.Handle();
            return;
        }
    }
}
