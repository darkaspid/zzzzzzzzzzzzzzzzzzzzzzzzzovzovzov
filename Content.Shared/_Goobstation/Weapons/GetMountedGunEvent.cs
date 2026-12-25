// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Weapons.Ranged.Components;

namespace Content.Shared._Goobstation.Weapons;

/// <summary>
///     Raised on a shooter to let a vehicle or emplacement supply the gun they are firing.
/// </summary>
[ByRefEvent]
public record struct GetMountedGunEvent(Entity<GunComponent>? Gun = null);
