// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.GameStates;

namespace Content.Shared.Clothing.Components;

/// <summary>
/// Magboots that turn the wearer into a walking magnetic singularity.
/// While toggled on and worn, the wearer becomes nigh-unkillable, regenerates,
/// and constantly pulls nearby loose items and mobs toward them.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class MagnetGodComponent : Component
{
    /// <summary>
    /// Radius of the magnetic pull field.
    /// </summary>
    [DataField]
    public float PullRadius = 9f;

    /// <summary>
    /// Impulse applied to pulled entities per pulse, scaled by their mass.
    /// </summary>
    [DataField]
    public float PullStrength = 15f;

    /// <summary>
    /// How often the pull pulse fires.
    /// </summary>
    [DataField]
    public float PullInterval = 0.2f;

    /// <summary>
    /// Shock damage dealt per pulse to damageable entities caught in the pull,
    /// scaled by distance falloff.
    /// </summary>
    [DataField]
    public float PullDamage = 4f;

    /// <summary>
    /// How long entities caught in the pull are stunned/knocked down, in seconds.
    /// 0 disables it.
    /// </summary>
    [DataField]
    public float PullStun = 0.4f;

    /// <summary>
    /// Shock damage reflected onto whatever damages the wearer.
    /// </summary>
    [DataField]
    public float ReflectDamage = 10f;

    /// <summary>
    /// Damage multiplier applied to the wearer. 0 means full immunity.
    /// </summary>
    [DataField]
    public float DamageMultiplier = 0f;

    /// <summary>
    /// Radius of the magnetic nova unleashed when the boots are activated.
    /// </summary>
    [DataField]
    public float NovaRadius = 6f;

    /// <summary>
    /// Impulse applied to entities caught in the nova, scaled by their mass.
    /// </summary>
    [DataField]
    public float NovaStrength = 200f;

    /// <summary>
    /// Shock damage dealt by the nova at point blank, falling off with distance.
    /// </summary>
    [DataField]
    public float NovaDamage = 25f;

    /// <summary>
    /// Fraction of the wearer's current damage pool healed per heal tick.
    /// </summary>
    [DataField]
    public float HealFraction = 0.15f;

    /// <summary>
    /// How often the wearer regenerates.
    /// </summary>
    [DataField]
    public float HealInterval = 1f;
}
