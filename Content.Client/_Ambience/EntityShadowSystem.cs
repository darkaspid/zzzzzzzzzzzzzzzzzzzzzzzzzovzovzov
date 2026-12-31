using Content.Shared._Ambience;
using Content.Shared.Examine;
using Robust.Client.Graphics;
using Robust.Shared.Configuration;

namespace Content.Client._Ambience;

/// <summary>
/// Manages the lifecycle of <see cref="EntityShadowOverlay"/> based on CVar settings,
/// ensuring GPU render targets are freed immediately when shadows are disabled.
/// </summary>
public sealed partial class EntityShadowSystem : EntitySystem
{
    [Dependency] private readonly IConfigurationManager _config = default!;
    [Dependency] private readonly IOverlayManager _overlays = default!;
    [Dependency] private readonly ExamineSystemShared _examine = default!;

    private bool _enabled;
    private float _strength;

    public override void Initialize()
    {
        base.Initialize();

        _config.OnValueChanged(AmbienceCVars.Shadows, OnShadowsChanged, true);
        _config.OnValueChanged(AmbienceCVars.ShadowStrength, OnStrengthChanged, true);
    }

    public override void Shutdown()
    {
        base.Shutdown();

        _config.UnsubValueChanged(AmbienceCVars.Shadows, OnShadowsChanged);
        _config.UnsubValueChanged(AmbienceCVars.ShadowStrength, OnStrengthChanged);

        if (_overlays.HasOverlay<EntityShadowOverlay>())
            _overlays.RemoveOverlay<EntityShadowOverlay>();
    }

    private void OnShadowsChanged(bool enabled)
    {
        _enabled = enabled;
        UpdateOverlayState();
    }

    private void OnStrengthChanged(float strength)
    {
        _strength = strength;
        UpdateOverlayState();
    }

    private void UpdateOverlayState()
    {
        var shouldBeActive = _enabled && _strength > 0.01f;
        var hasOverlay = _overlays.HasOverlay<EntityShadowOverlay>();

        if (shouldBeActive && !hasOverlay)
        {
            _overlays.AddOverlay(new EntityShadowOverlay(_examine));
        }
        else if (!shouldBeActive && hasOverlay)
        {
            _overlays.RemoveOverlay<EntityShadowOverlay>();
        }
    }
}