// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Input;
using Robust.Shared.Timing;

namespace Content.Client.Power.Generator.Panel;

/// <summary>Riveted steel chassis, tinted per generator. Wear adds rust.</summary>
public sealed class PanelPlate : Control
{
    public Color Paint = Color.FromHex("#3b3f45");
    public float Wear;

    protected override void Draw(DrawingHandleScreen h)
    {
        var px = new Px(h, UIScale);
        var tint = new Color(Math.Min(1, Paint.R * 1.3f), Math.Min(1, Paint.G * 1.3f), Math.Min(1, Paint.B * 1.3f));
        px.Sprite("chassis", 0, 0, tint);
        if (Wear > 0)
            px.Sprite("rust", 0, 0, Color.White.WithAlpha(Math.Min(1, Wear)));
    }
}

/// <summary>Recessed, labelled area of the switchboard. Size is set in XAML.</summary>
public sealed class PanelSection : Control
{
    public string Title = string.Empty;
    public bool Cells { get; set; }
    /// <summary>Label under the button bay, which has none of its own.</summary>
    public string BayCaption = string.Empty;
    public bool FixedOutput;
    public string OutputCaption = string.Empty;

    private static readonly (int X, int Width)[] Bays = [(4, 84), (91, 52), (146, 64), (213, 70), (286, 58)];

    protected override void Draw(DrawingHandleScreen h)
    {
        var px = new Px(h, UIScale);
        var w = (int) (Width / 2);
        var height = (int) (Height / 2);
        px.Rect(0, 3, w, height - 3, Color.FromHex("#101114"));
        px.Rect(1, 4, w - 1, height - 4, Color.White.WithAlpha(0.35f));
        px.Rect(1, 4, w - 2, height - 5, Color.FromHex("#25262b"));
        px.Rect(6, 0, Px.TextWidth(Title) + 8, 9, Color.FromHex("#101114"));
        px.Text(10, 1, Title, Color.FromHex("#a8adb8"));

        if (!Cells)
            return;

        // One recessed bay per control, all on the same baseline.
        foreach (var (x, width) in Bays)
        {
            px.Rect(x, 11, width, 64, Color.FromHex("#101116"));
            px.Rect(x + 1, 12, width - 1, 63, Color.FromHex("#4a4d59"));
            px.Rect(x + 1, 12, width - 2, 62, Color.FromHex("#1b1c22"));
        }

        // Generators with a fixed output get a rating plate instead of the lever.
        if (FixedOutput)
        {
            px.Rect(102, 28, 30, 24, Color.FromHex("#0b0b10"));
            px.Rect(103, 29, 28, 22, Color.FromHex("#8d93a3"));
            px.Text(117, 33, "LV", Color.FromHex("#16181b"), 0.5f, 2);
            px.Text(117, 65, OutputCaption, Color.FromHex("#a8adb8"), 0.5f);
        }

        px.Text(178, 65, BayCaption, Color.FromHex("#a8adb8"), 0.5f);
    }
}

/// <summary>Square switchboard meter with a damped, slightly springy needle.</summary>
public sealed class AnalogGauge : Control
{
    public string Unit = string.Empty;
    public string Caption = string.Empty;
    public float Min;
    public float Max = 1;
    public float Value;
    /// <summary>Dial fraction where the red zone starts; 1 = none.</summary>
    public float RedFrom = 1;
    /// <summary>Needle noise in dial fractions while the engine runs.</summary>
    public float Tremble;

    private float _pos;
    private float _vel;
    private float _time;

    public AnalogGauge()
    {
        SetSize = new Vector2(82, 66) * 2;
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        var dt = MathF.Min(args.DeltaSeconds, 0.033f);
        _time += dt;
        var span = Max - Min;
        var target = span > 0 ? Math.Clamp((Value - Min) / span, -0.02f, 1.03f) : 0;
        target += Tremble * (MathF.Sin(_time * 37f) + MathF.Sin(_time * 23f)) * 0.5f;
        _vel += ((target - _pos) * 90f - _vel * 11f) * dt;
        _pos += _vel * dt;
    }

    private static (int X, int Y) Arc(float radius, float t)
    {
        var angle = MathHelper.DegreesToRadians(140f - 100f * t);
        return ((int) MathF.Round(41 + MathF.Cos(angle) * radius), (int) MathF.Round(48 - MathF.Sin(angle) * radius));
    }

    protected override void Draw(DrawingHandleScreen h)
    {
        var px = new Px(h, UIScale);
        px.Sprite("gauge", 0, 0);
        var ink = Color.FromHex("#23221c");
        var red = Color.FromHex("#a8352a");

        for (var i = 0; i < 50; i++)
        {
            var t = i / 50f;
            var from = Arc(32, t);
            var to = Arc(32, (i + 1) / 50f);
            px.Line(from.X, from.Y, to.X, to.Y, t >= RedFrom ? red : ink);
            if (t < RedFrom)
                continue;

            var inner = Arc(30, t);
            px.Line(from.X, from.Y, inner.X, inner.Y, red);
        }

        for (var i = 0; i <= 10; i++)
        {
            var t = i / 10f;
            var from = Arc(32, t);
            var to = Arc(i % 5 == 0 ? 27 : 30, t);
            px.Line(from.X, from.Y, to.X, to.Y, t >= RedFrom ? red : ink);
        }

        for (var i = 0; i <= 2; i++)
        {
            var v = Min + (Max - Min) * i / 2f;
            var label = v >= 1000 ? $"{v / 1000:0.#}k" : $"{v:0.#}";
            // The end labels sit under the arc so long numbers never cross it.
            if (i == 1)
                px.Text(41, 6, label, ink, 0.5f);
            else
                px.Text(i == 0 ? 7 : 75, 32, label, ink, i / 2f);
        }


        var tip = Arc(30, Math.Clamp(_pos, -0.05f, 1.05f));
        px.Line(42, 49, tip.X + 1, tip.Y + 1, Color.Black.WithAlpha(0.2f));
        px.Line(41, 48, tip.X, tip.Y, Color.FromHex("#c02a1e"));
        px.Sprite("gauge_hub", 29, 46);
        px.Text(41, 55, $"{Caption} {Unit}", Color.FromHex("#d8dadd"), 0.5f);
    }
}

public sealed class IndicatorLamp : Control
{
    public Color Color = Color.Lime;
    public bool Lit;
    public bool Blink;
    public string Caption = string.Empty;
    private float _time;

    public IndicatorLamp()
    {
        SetSize = new Vector2(56, 10) * 2;
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        _time += args.DeltaSeconds;
    }

    protected override void Draw(DrawingHandleScreen h)
    {
        var px = new Px(h, UIScale);
        var lit = Lit && (!Blink || _time % 0.8f < 0.45f);
        if (lit)
            px.Rect(0, 0, 9, 9, Color.WithAlpha(0.3f));

        px.Frame("lamp", 0, 0, 9, 9, 0);
        px.Frame("lamp", 0, 0, 9, 9, 1, 0, lit ? Color : Color.InterpolateBetween(Color, Color.Black, 0.7f));
        px.Text(11, 1, Caption, Color.FromHex(lit ? "#ffffff" : "#8d929c"));
    }
}

/// <summary>Mechanical engine hour meter.</summary>
public sealed class HourMeter : Control
{
    public TimeSpan Time;
    public string Caption = string.Empty;

    public HourMeter()
    {
        SetSize = new Vector2(64, 28) * 2;
    }

    protected override void Draw(DrawingHandleScreen h)
    {
        var px = new Px(h, UIScale);
        // Five digits of hours plus tenths.
        var text = ((long) (Time.TotalHours * 10) % 1_000_000).ToString("D6");
        px.Rect(4, 0, 56, 13, Color.FromHex("#0e0f12"));
        for (var i = 0; i < 6; i++)
        {
            var tenth = i == 5;
            px.Rect(5 + i * 9, 1, 8, 11, Color.FromHex(tenth ? "#d8d3bb" : "#22242a"));
            px.Rect(5 + i * 9, 1, 8, 2, Color.Black.WithAlpha(0.35f));
            px.Text(9 + i * 9, 3, text[i].ToString(), tenth ? Color.Black : Color.White, 0.5f);
        }

        px.Text(32, 17, Caption, Color.FromHex("#d8dadd"), 0.5f);
    }
}

/// <summary>Horizontal segmented level bar.</summary>
public sealed class LevelBar : Control
{
    public float Value;
    public Color Color = Color.Orange;
    public string Caption = string.Empty;
    public bool Tall;

    public LevelBar()
    {
        SetSize = new Vector2(110, 42) * 2;
    }

    protected override void Draw(DrawingHandleScreen h)
    {
        var px = new Px(h, UIScale);
        var split = Caption.Split(':', 2);
        px.Text(0, 0, split[0], Color.FromHex("#a8adb8"));
        if (split.Length > 1)
            px.Text(110, 0, split[1].Trim(), Color.White, 1);

        // A thick tank of ten cells; the single fuel gauge gets a taller one with a scale.
        var height = Tall ? 18 : 6;
        px.Rect(0, 8, 110, height + 2, Color.FromHex("#0b0b10"));
        px.Rect(1, 8 + height + 2, 109, 1, Color.FromHex("#4a4d59"));
        var filled = (int) MathF.Ceiling(Math.Clamp(Value, 0, 1) * 10 - 0.01f);
        for (var i = 0; i < 10; i++)
        {
            var x = 2 + i * 11;
            if (i >= filled)
            {
                px.Rect(x, 9, 9, height, Color.FromHex("#1d1f26"));
                continue;
            }

            px.Rect(x, 9, 9, height, Color);
            px.Rect(x, 9, 9, 1, Color.InterpolateBetween(Color, Color.White, 0.5f));
            px.Rect(x, 9, 1, height, Color.InterpolateBetween(Color, Color.White, 0.3f));
            px.Rect(x, 9 + height - 2, 9, 2, Color.InterpolateBetween(Color, Color.Black, 0.4f));
        }

        if (!Tall)
            return;

        for (var i = 0; i <= 4; i++)
        {
            px.Rect(2 + i * 26, 29, 1, i % 2 == 0 ? 3 : 2, Color.FromHex("#8d929c"));
        }

        px.Text(0, 34, "0", Color.FromHex("#e0603a"));
        px.Text(55, 34, "1/2", Color.FromHex("#8d929c"), 0.5f);
        px.Text(110, 34, "MAX", Color.FromHex("#8d929c"), 1);
    }
}

/// <summary>Physical push button; round ones look like an emergency-stop mushroom.</summary>
public sealed class PanelButton : BaseButton
{
    public string Text = string.Empty;
    public Color Color = Color.FromHex("#6b7078");
    public bool Round { get; set; }
    public string TopText = string.Empty;
    /// <summary>0..1 fill, used for the starter cord progress.</summary>
    public float Progress;

    protected override void Draw(DrawingHandleScreen h)
    {
        var px = new Px(h, UIScale);
        var down = DrawMode == DrawModeEnum.Pressed;

        if (Round)
        {
            px.Frame("stop", 0, 0, 52, 52, Disabled ? 2 : down ? 1 : 0);
            var lift = down ? 2 : 0;
            var color = Disabled ? Color.FromHex("#b9a3a3") : DrawMode == DrawModeEnum.Hover ? Color.Yellow : Color.White;
            px.Text(26, 15 + lift, TopText, color, 0.5f);
            px.Text(26, 25 + lift, Text,
                Disabled ? Color.FromHex("#b9a3a3") : DrawMode == DrawModeEnum.Hover ? Color.Yellow : Color.White, 0.5f);
            return;
        }

        var disabled = DrawMode == DrawModeEnum.Disabled;
        var height = (int) (Height / 2);
        px.Button(0, 0, 48, height, down, DrawMode == DrawModeEnum.Hover);
        var shift = down ? 1 : 0;
        var ink = Color.FromHex(disabled ? "#777b86" : "#e4e6e9");

        // The tall variant carries an eject symbol above the word.
        if (height >= 30)
        {
            for (var i = 0; i < 5; i++)
            {
                px.Rect(23 - i, 8 + i + shift, 1 + i * 2, 1, ink);
            }

            px.Rect(19, 15 + shift, 9, 2, ink);
            px.Text(24, height - 13 + shift, Text, ink, 0.5f);
            return;
        }

        px.Text(24, (height - 7) / 2 + shift, Text, ink, 0.5f);
    }
}

/// <summary>Power setpoint: minus and plus buttons, or the mouse wheel.</summary>
public sealed class PowerKnob : Control
{
    public int Min;
    public int Max = 1;
    public int Value;
    public string Caption = string.Empty;
    public event Action<int>? OnChanged;

    public PowerKnob()
    {
        SetSize = new Vector2(84, 64) * 2;
        MouseFilter = MouseFilterMode.Stop;
    }

    private void Step(int delta)
    {
        var next = Math.Clamp(Value + delta, Min, Max);
        if (next == Value)
            return;
        Value = next;
        OnChanged?.Invoke(Value);
    }

    protected override void KeyBindDown(GUIBoundKeyEventArgs args)
    {
        base.KeyBindDown(args);
        if (args.Function != EngineKeyFunctions.UIClick)
            return;

        // One art pixel is 2 UI units. The buttons take big steps, the wheel single kilowatts.
        var at = args.RelativePosition / 2;
        if (at.Y is < 12 or > 29)
            return;

        var step = Math.Max(1, (Max - Min) / 8);
        if (at.X < 22)
            Step(-step);
        else if (at.X > 62)
            Step(step);
        args.Handle();
    }

    protected override void MouseWheel(GUIMouseWheelEventArgs args)
    {
        base.MouseWheel(args);
        Step(Math.Sign(args.Delta.Y));
        args.Handle();
    }

    protected override void Draw(DrawingHandleScreen h)
    {
        var px = new Px(h, UIScale);
        var t = Max > Min ? Math.Clamp((Value - Min) / (float) (Max - Min), 0, 1) : 0;
        var amber = Color.FromHex("#d99a45");

        px.Button(5, 13, 15, 15, false, false);
        px.Text(13, 17, "-", Color.FromHex("#d8dadd"), 0.5f);
        px.Button(64, 13, 15, 15, false, false);
        px.Text(72, 17, "+", Color.FromHex("#d8dadd"), 0.5f);

        px.Rect(23, 13, 38, 15, Color.FromHex("#0b0b10"));
        px.Rect(24, 14, 36, 13, Color.FromHex("#1d1710"));
        px.Text(42, 17, $"{Value} kW", amber, 0.5f);

        for (var i = 0; i < 18; i++)
        {
            px.Rect(6 + i * 4, 35, 3, 5, i < (int) MathF.Round(t * 18) ? amber : Color.FromHex("#33343c"));
        }

        px.Text(6, 44, Min.ToString(), Color.FromHex("#8d929c"));
        px.Text(78, 44, Max.ToString(), Color.FromHex("#8d929c"), 1);
        px.Text(42, 55, Caption, Color.FromHex("#a8adb8"), 0.5f);
    }
}

/// <summary>Ignition key: OFF / RUN / START. Turning it pulls the starter.</summary>
public sealed class KeySwitch : BaseButton
{
    public bool Running;
    public float Progress;
    public bool Starting;
    public string OffText = string.Empty;
    public string RunText = string.Empty;
    public string StartText = string.Empty;
    public string Caption = string.Empty;

    private float _angle = -50;

    public KeySwitch()
    {
        SetSize = new Vector2(66, 64) * 2;
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        var target = Starting ? 50f : Running ? 0f : -50f;
        _angle += (target - _angle) * Math.Min(1, args.DeltaSeconds * 12);
    }

    protected override void Draw(DrawingHandleScreen h)
    {
        var px = new Px(h, UIScale);
        // The handle snaps between three drawn positions, as a sprite would.
        var frame = _angle < -25 ? 0 : _angle > 25 ? 2 : 1;
        var dim = Color.FromHex("#6b6f7a");
        px.Text(33, 3, RunText, frame == 1 ? Color.FromHex("#a9bd74") : dim, 0.5f);
        px.Text(3, 13, OffText, frame == 0 ? Color.White : dim);
        px.Text(63, 13, StartText, frame == 2 ? Color.FromHex("#d9b45a") : dim, 1);
        px.Frame("key", 15, 18, 36, 36, frame, 0, Color.FromHex(DrawMode == DrawModeEnum.Hover ? "#ffffff" : "#e4e4e4"));

        // The caption turns into a progress bar only while the starter is turning.
        if (!Starting)
        {
            px.Text(33, 55, Caption, Color.FromHex("#a8adb8"), 0.5f);
            return;
        }

        px.Rect(7, 53, 52, 9, Color.FromHex("#0b0b10"));
        px.Rect(8, 54, (int) (50 * Math.Clamp(Progress, 0, 1)), 7, Color.Yellow);
    }
}

/// <summary>Two-position rotary switch for the output voltage.</summary>
public sealed class RotarySelector : BaseButton
{
    public bool Right;
    public string LeftText = "HV";
    public string RightText = "MV";
    public string Caption = string.Empty;

    public RotarySelector()
    {
        SetSize = new Vector2(50, 64) * 2;
    }

    protected override void Draw(DrawingHandleScreen h)
    {
        var px = new Px(h, UIScale);
        var hover = DrawMode == DrawModeEnum.Hover;

        void Key(int y, string text, bool active)
        {
            px.Button(6, y, 38, 18, active, hover && !active);
            var down = active ? 1 : 0;
            px.Rect(11, y + 6 + down, 5, 5, Color.FromHex("#0b0b10"));
            px.Rect(12, y + 7 + down, 3, 3, Color.FromHex(active ? "#f0b050" : "#3b3226"));
            px.Text(29, y + 5 + down, text, Color.FromHex(active ? "#ffffff" : "#a8adb8"), 0.5f);
        }

        Key(10, LeftText, !Right);
        Key(31, RightText, Right);
        px.Text(25, 55, Caption, Color.FromHex("#a8adb8"), 0.5f);
    }
}

/// <summary>Digital genset controller screen with an output history graph.</summary>
public sealed class LcdScreen : Control
{
    public readonly List<string> Lines = new();
    public bool Alarm;
    /// <summary>Current output as a fraction of maximum, sampled into the graph.</summary>
    public float Sample;

    private const int Samples = 90;
    private readonly float[] _history = new float[Samples];
    private float _sampleTime;

    public LcdScreen()
    {
        SetSize = new Vector2(220, 86) * 2;
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        _sampleTime += args.DeltaSeconds;
        if (_sampleTime < 0.5f)
            return;
        _sampleTime = 0;
        for (var i = 0; i < Samples - 1; i++)
        {
            _history[i] = _history[i + 1];
        }

        _history[Samples - 1] = Math.Clamp(Sample, 0, 1);
    }

    protected override void Draw(DrawingHandleScreen h)
    {
        var px = new Px(h, UIScale);
        var ink = Color.FromHex(Alarm ? "#ffb08a" : "#8fe8a0");
        px.Sprite("lcd", 0, 0);
        if (Alarm)
            px.Rect(4, 4, 212, 78, Color.Red.WithAlpha(0.14f));

        var row = 0;
        foreach (var line in Lines)
        {
            foreach (var part in Wrap(line))
            {
                if (row < 7)
                    px.Text(10, 8 + row++ * 10, part, ink);
            }
        }

        // The chart gives way to text when a warning needs the room.
        if (row > 5)
            return;

        // Load history, 0-100%: frame, grid and filled curve.
        var grid = ink.WithAlpha(0.22f);
        px.Text(26, 58, "100", ink.WithAlpha(0.6f), 1);
        px.Text(26, 71, "0%", ink.WithAlpha(0.6f), 1);
        px.Rect(29, 57, 1, 22, ink.WithAlpha(0.6f));
        px.Rect(29, 78, 181, 1, ink.WithAlpha(0.6f));
        for (var x = 32; x < 210; x += 4)
        {
            px.Rect(x, 58, 2, 1, grid);
            px.Rect(x, 68, 2, 1, grid);
        }

        for (var x = 60; x <= 210; x += 30)
        {
            for (var y = 60; y < 78; y += 4)
            {
                px.Rect(x, y, 1, 2, grid);
            }
        }

        for (var i = 0; i < Samples; i++)
        {
            var height = (int) MathF.Round(_history[i] * 20);
            if (height == 0)
                continue;

            px.Rect(30 + i * 2, 78 - height, 2, height, ink.WithAlpha(0.3f));
            px.Rect(30 + i * 2, 78 - height, 2, 1, ink);
        }
    }

    private static IEnumerable<string> Wrap(string line)
    {
        var current = string.Empty;
        foreach (var word in line.Split(' '))
        {
            var next = current.Length == 0 ? word : $"{current} {word}";
            if (current.Length > 0 && Px.TextWidth(next) > 202)
            {
                yield return current;
                current = word;
            }
            else
            {
                current = next;
            }
        }

        yield return current;
    }
}

/// <summary>A line of the pixel font. Drops to half size only if the text would not fit.</summary>
public sealed class PixelLabel : Control
{
    public string Text = string.Empty;
    public Color? FontColorOverride { get; set; }
    public int TextScale { get; set; } = 1;

    protected override void Draw(DrawingHandleScreen h)
    {
        var scale = Px.TextWidth(Text) * TextScale <= Width / 2 ? TextScale : 1;
        new Px(h, UIScale).Text(0, 0, Text, FontColorOverride ?? Color.White, 0, scale);
    }
}
