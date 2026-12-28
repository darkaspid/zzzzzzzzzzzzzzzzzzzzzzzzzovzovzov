// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;

namespace Content.Client.Power.Generator.Panel;

/// <summary>
/// Pixel-grid drawing: every coordinate is an art pixel, one art pixel is 2x2 UI units.
/// </summary>
internal readonly struct Px(DrawingHandleScreen handle, float uiScale)
{
    private const string Chars = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZkzБГДЖЗИЙЛПУФЦЧШЩЪЫЬЭЮЯ.,:!%/()-—~+>°•? АВЕКМНОРСТХЁ";
    private const string Widths = "5555555555555555553555555555555555554455555555555555655555512115522355343253555555555555";

    private static readonly Dictionary<string, Texture> Textures = new();
    private readonly float _k = 2 * uiScale;

    public static Texture Tex(string name)
    {
        if (!Textures.TryGetValue(name, out var texture))
        {
            texture = IoCManager.Resolve<IResourceCache>()
                .GetResource<TextureResource>($"/Textures/Interface/GeneratorPanel/{name}.png").Texture;
            Textures[name] = texture;
        }

        return texture;
    }

    private UIBox2 Box(int x, int y, int w, int h)
    {
        return new UIBox2(MathF.Round(x * _k), MathF.Round(y * _k), MathF.Round((x + w) * _k), MathF.Round((y + h) * _k));
    }

    public void Rect(int x, int y, int w, int h, Color color)
    {
        handle.DrawRect(Box(x, y, w, h), color);
    }

    /// <summary>The one push button style used across the control section.</summary>
    public void Button(int x, int y, int w, int h, bool pressed, bool hover)
    {
        Rect(x, y, w, h, Color.FromHex("#0b0b10"));
        var top = pressed ? y + 2 : y + 1;
        var height = pressed ? h - 3 : h - 4;
        Rect(x + 1, top, w - 2, height, Color.FromHex(pressed ? "#3a3d4a" : hover ? "#5d6275" : "#4c5162"));
        Rect(x + 1, top, w - 2, 1, Color.FromHex(pressed ? "#262833" : "#868da1"));
        if (!pressed)
            Rect(x + 1, y + h - 3, w - 2, 2, Color.FromHex("#2c2f3a"));
    }

    public void Sprite(string name, int x, int y, Color? modulate = null)
    {
        var texture = Tex(name);
        handle.DrawTextureRectRegion(texture, Box(x, y, texture.Width, texture.Height),
            new UIBox2(0, 0, texture.Width, texture.Height), modulate);
    }

    /// <summary>One frame of a horizontal or vertical strip.</summary>
    public void Frame(string name, int x, int y, int w, int h, int frameX, int frameY = 0, Color? modulate = null)
    {
        handle.DrawTextureRectRegion(Tex(name), Box(x, y, w, h),
            UIBox2.FromDimensions(new Vector2(frameX * w, frameY * h), new Vector2(w, h)), modulate);
    }

    public void Line(int x0, int y0, int x1, int y1, Color color)
    {
        var dx = Math.Abs(x1 - x0);
        var dy = -Math.Abs(y1 - y0);
        var sx = x0 < x1 ? 1 : -1;
        var sy = y0 < y1 ? 1 : -1;
        var error = dx + dy;
        while (true)
        {
            Rect(x0, y0, 1, 1, color);
            if (x0 == x1 && y0 == y1)
                break;

            var twice = 2 * error;
            if (twice >= dy)
            {
                error += dy;
                x0 += sx;
            }

            if (twice <= dx)
            {
                error += dx;
                y0 += sy;
            }
        }
    }

    private static int Glyph(char c)
    {
        var index = Chars.IndexOf(c);
        if (index < 0)
            index = Chars.IndexOf(char.ToUpperInvariant(c));
        if (index < 0)
            index = Chars.IndexOf(char.IsWhiteSpace(c) ? ' ' : '?');
        return index;
    }

    public static int TextWidth(string text)
    {
        var width = 0;
        foreach (var c in text)
        {
            width += Widths[Glyph(c)] - '0' + 1;
        }

        return Math.Max(0, width - 1);
    }

    /// <param name="align">0 = left, 0.5 = centre, 1 = right of x.</param>
    public void Text(int x, int y, string text, Color color, float align = 0, int scale = 1)
    {
        var font = Tex("font");
        x -= (int) (TextWidth(text) * scale * align);
        foreach (var c in text)
        {
            var i = Glyph(c);
            var width = Widths[i] - '0';
            handle.DrawTextureRectRegion(font, Box(x, y, width * scale, 7 * scale),
                UIBox2.FromDimensions(new Vector2(i % 16 * 6, i / 16 * 7), new Vector2(width, 7)), color);
            x += (width + 1) * scale;
        }
    }
}
