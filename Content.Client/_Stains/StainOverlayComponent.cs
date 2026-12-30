using Robust.Client.Graphics;

namespace Content.Client._Stains;

/// <summary>Remembers which extra layers were added to a sprite, to remove or rebuild them.</summary>
[RegisterComponent]
public sealed partial class StainOverlayComponent : Component
{
    public readonly List<string> Keys = new();
    public readonly List<ShaderInstance> Shaders = new();
    public int Signature;
}
