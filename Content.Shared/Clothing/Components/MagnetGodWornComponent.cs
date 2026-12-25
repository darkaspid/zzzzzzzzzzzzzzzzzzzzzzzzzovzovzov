// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared.Clothing.Components;

/// <summary>
/// Marker placed on a wearer while their <see cref="MagnetGodComponent"/> boots
/// are toggled on and equipped. Drives flight, damage resistance and the
/// magnetic pull field. Managed by <see cref="SharedMagnetGodSystem"/>.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class MagnetGodWornComponent : Component
{
    /// <summary>
    /// The boots entity granting these effects.
    /// </summary>
    [DataField, AutoNetworkedField]
    public EntityUid Boots;

    /// <summary>
    /// Server-side timer for the next pull pulse.
    /// </summary>
    public TimeSpan NextPull;

    /// <summary>
    /// Server-side timer for the next regeneration tick.
    /// </summary>
    public TimeSpan NextHeal;
}
