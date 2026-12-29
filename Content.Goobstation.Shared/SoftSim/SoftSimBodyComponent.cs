// SPDX-FileCopyrightText: 2026 SoftSim contributors
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.GameStates;

namespace Content.Goobstation.Shared.SoftSim;

/// <summary>Marker for loose items and furniture. Added by the server automatically.</summary>
[RegisterComponent, NetworkedComponent, UnsavedComponent]
public sealed partial class SoftSimBodyComponent : Component
{
    [ViewVariables]
    public TimeSpan NextKick;
}
