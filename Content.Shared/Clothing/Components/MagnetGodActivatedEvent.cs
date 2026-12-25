// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.GameObjects;

namespace Content.Shared.Clothing.Components;

/// <summary>
/// Raised on a wearer at the moment their <see cref="MagnetGodComponent"/> boots
/// powers up (equipped while toggled on, or toggled on while worn).
/// </summary>
public sealed class MagnetGodActivatedEvent : EntityEventArgs;
