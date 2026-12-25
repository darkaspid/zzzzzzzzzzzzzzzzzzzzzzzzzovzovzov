using Robust.Client.Graphics;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;

namespace Content.Client._Effects;

public sealed partial class ClientEffectsSystem : EntitySystem
{
    [Dependency] IOverlayManager _overlays = default!;

    private VitalsOverlay _overlay = default!;

    public override void Initialize()
    {
        base.Initialize();
        _overlay = new VitalsOverlay();
        _overlays.AddOverlay(_overlay);
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _overlay.Detach();
        _overlays.RemoveOverlay(_overlay);
    }
}