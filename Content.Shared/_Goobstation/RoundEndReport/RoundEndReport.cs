// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Serialization;

namespace Content.Shared._Goobstation.RoundEndReport;

/// <summary>
/// Extended per-player data shown in the round-end manifest.
/// </summary>
[Serializable, NetSerializable]
public sealed class RoundEndPlayerReport
{
    public RoundEndCondition Condition;
    public RoundEndWhereabouts Whereabouts;
    public bool Detained;
    public bool Disconnected;

    /// <summary>Most recent death, even if the character was revived afterwards.</summary>
    public RoundEndDeath? Death;

    public int Deaths;
    public int Revivals;

    /// <summary>Damage dealt to other players' characters while the round was running.</summary>
    public float DamageDealt;

    /// <summary>Damage healed on other players' characters.</summary>
    public float HealingDone;

    /// <summary>Names of characters whose death is attributed to this player. Empty if hidden by the server.</summary>
    public List<string> Victims = new();

    public List<string> AntagRoles = new();

    /// <summary>Job prototype IDs. RoundEndPlayerInfo.JobPrototypes is not sent over the network.</summary>
    public List<string> Jobs = new();
    public List<RoundEndObjective> Objectives = new();
}

[Serializable, NetSerializable]
public sealed class RoundEndDeath
{
    /// <summary>Time since round start.</summary>
    public TimeSpan Time;

    /// <summary>Damage type that dominated shortly before death.</summary>
    public string? ImmediateCause;

    /// <summary>Damage type of the last wound inflicted by someone, if it differs from the immediate cause.</summary>
    public string? UnderlyingCause;

    public string? Killer;
    public string? KillerJob;
    public string? Weapon;
    public bool SelfInflicted;
    public bool Gibbed;

    public string? Location;

    /// <summary>Ambient pressure in kPa, null if the body was destroyed before it could be measured.</summary>
    public float? Pressure;

    /// <summary>Ambient temperature in kelvin.</summary>
    public float? Temperature;

    /// <summary>Blood level relative to normal, 1 = 100%.</summary>
    public float? BloodLevel;

    public bool OnFire;
}

[Serializable, NetSerializable]
public sealed class RoundEndObjective
{
    public string Title = string.Empty;
    public string Description = string.Empty;

    /// <summary>0..1, or null when the server hides objective results.</summary>
    public float? Progress;
}

[Serializable, NetSerializable]
public enum RoundEndCondition : byte
{
    Unknown,
    Alive,
    Critical,
    Dead,
    Destroyed,
}

[Serializable, NetSerializable]
public enum RoundEndWhereabouts : byte
{
    Unknown,
    Evacuated,
    Station,
    OffStation,
    Cryosleep,
}
