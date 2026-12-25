// SPDX-License-Identifier: AGPL-3.0-or-later
using Robust.Shared.Prototypes;

namespace Content.Shared._Goobstation.ChefKitchen;

/// <summary>Кулинарное состояние еды: прожарка двух сторон на нагревателе.</summary>
[RegisterComponent]
public sealed partial class ChefFoodComponent : Component
{
    /// <summary>Прожарка двух сторон в "тепловых единицах".</summary>
    [DataField] public float SideA;
    [DataField] public float SideB;
    /// <summary>Какая сторона сейчас на жаре.</summary>
    [DataField] public bool BDown;
    [DataField] public EntityUid? Cook;
    [DataField] public TimeSpan? LastHeated;
}
