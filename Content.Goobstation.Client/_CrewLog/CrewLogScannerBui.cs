using Content.Goobstation.Shared._CrewLog;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.IoC;

namespace Content.Goobstation.Client._CrewLog;

public sealed partial class CrewLogScannerBoundUserInterface : BoundUserInterface
{
    [Dependency] private IClipboardManager _clipboard = default!;
    private DefaultWindow? _window;
    private readonly Label _label = new() { };
    private string _text = "";

    public CrewLogScannerBoundUserInterface(EntityUid owner, Enum uiKey) : base(owner, uiKey) { }

    protected override void Open()
    {
        base.Open();
        IoCManager.InjectDependencies(this);
        _window = new DefaultWindow { Title = "Журнал экипажа", MinSize = new(560, 480) };
        var copy = new Button { Text = "Копировать всё" };
        copy.OnPressed += _ => _clipboard.SetText(_text);
        var scroll = new ScrollContainer { VerticalExpand = true, HScrollEnabled = true };
        scroll.AddChild(_label);
        var box = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical };
        box.AddChild(copy);
        box.AddChild(scroll);
        _window.Contents.AddChild(box);
        _window.OnClose += Close;
        _window.OpenCentered();
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        if (state is not CrewLogScannerState s || _window == null)
            return;
        _window.Title = $"Журнал: {s.Name}";
        _text = $"=== Журнал {s.Name} ===\n" + string.Join("\n", s.Lines);
        _label.Text = _text;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) _window?.Dispose();
    }
}
