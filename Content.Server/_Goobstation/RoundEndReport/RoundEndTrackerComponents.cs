// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Goobstation.RoundEndReport;

namespace Content.Server._Goobstation.RoundEndReport;

/// <summary>
/// History of one mind. Lives on the mind entity, so it survives body swaps and gibbing.
/// </summary>
[RegisterComponent]
public sealed partial class RoundEndMindTrackerComponent : Component
{
    public RoundEndDeath? Death;
    public int Deaths;
    public int Revivals;
    public float DamageDealt;
    public float HealingDone;
    public Dictionary<EntityUid, string> Victims = new();
}

/// <summary>
/// Short-term medical history of a body.
/// </summary>
[RegisterComponent]
public sealed partial class RoundEndBodyTrackerComponent : Component
{
    /// <summary>Last mind seen in this body. Needed when the mind leaves before the body dies or is gibbed.</summary>
    public EntityUid? Mind;

    public readonly Queue<(TimeSpan Time, string Type, float Amount)> RecentDamage = new();

    public RoundEndHit? LastHit;

    /// <summary>Round time of the latest recorded death, used to keep the killing blow.</summary>
    public TimeSpan? DiedAt;
    public TimeSpan? LastSelfHarm;

    /// <summary>Weapon reported by the melee system just before the damage is applied.</summary>
    public (EntityUid Attacker, EntityUid Weapon, TimeSpan Time)? PendingMelee;
}

public sealed record RoundEndHit(
    TimeSpan Time,
    EntityUid? AttackerMind,
    string Attacker,
    string? AttackerJob,
    string? Weapon,
    string Type);
