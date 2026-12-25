using System.Numerics;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Timing;

namespace Content.Client._DeathScreen;

/// <summary>
/// Чёрный экран смерти: мгновенное затемнение, затем текст, затем кнопки.
/// </summary>
public sealed class DeathScreenControl : Control
{
    private const float TextStart = 5f;
    private const float TextFade = 0.9f;
    private const float ButtonsStart = 5f;
    private const float ButtonsFade = 0.5f;

    public event Action? GhostPressed;
    public event Action? LobbyPressed;
    public event Action? QuitPressed;

    private readonly PanelContainer _background;
    private readonly BoxContainer _text;
    private readonly BoxContainer _buttons;
    private readonly List<Button> _buttonList = new();
    private float _age;

    public DeathScreenControl(IResourceCache cache, string message)
    {
        MouseFilter = MouseFilterMode.Stop;

        _background = new PanelContainer
        {
            PanelOverride = new StyleBoxFlat { BackgroundColor = Color.Black },
        };
        AddChild(_background);

        var font = cache.GetResource<FontResource>("/Fonts/NotoSans/NotoSans-Bold.ttf");

        var column = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            HorizontalAlignment = HAlignment.Center,
            VerticalAlignment = VAlignment.Center,
        };
        AddChild(column);

        _text = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical };
        _text.AddChild(new Label
        {
            Text = Loc.GetString("death-screen-title"),
            FontOverride = new VectorFont(font, 40),
            FontColorOverride = Color.FromHex("#8E0B0B"),
            HorizontalAlignment = HAlignment.Center,
        });
        _text.AddChild(new Label
        {
            Text = message,
            FontOverride = new VectorFont(font, 14),
            FontColorOverride = Color.FromHex("#9A9A9A"),
            HorizontalAlignment = HAlignment.Center,
            Margin = new Thickness(0, 16, 0, 48),
        });
        column.AddChild(_text);

        _buttons = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            HorizontalAlignment = HAlignment.Center,
            SeparationOverride = 8,
        };
        column.AddChild(_buttons);

        AddButton("death-screen-ghost", () => GhostPressed?.Invoke());
        AddButton("death-screen-lobby", () => LobbyPressed?.Invoke());
        AddButton("death-screen-quit", () => QuitPressed?.Invoke());

        Apply();
    }

    private void AddButton(string key, Action action)
    {
        var button = new Button
        {
            Text = Loc.GetString(key),
            MinSize = new Vector2(280, 36),
            Disabled = true,
        };
        button.OnPressed += _ => action();
        _buttons.AddChild(button);
        _buttonList.Add(button);
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        _age += args.DeltaSeconds;
        Apply();
    }

    private void Apply()
    {
        _background.Modulate = Color.White;
        _text.Modulate = Color.White.WithAlpha(Math.Clamp((_age - TextStart) / TextFade, 0f, 1f));
        _buttons.Modulate = Color.White.WithAlpha(Math.Clamp((_age - ButtonsStart) / ButtonsFade, 0f, 1f));

        foreach (var button in _buttonList)
        {
            button.Disabled = _age < ButtonsStart;
        }
    }
}
