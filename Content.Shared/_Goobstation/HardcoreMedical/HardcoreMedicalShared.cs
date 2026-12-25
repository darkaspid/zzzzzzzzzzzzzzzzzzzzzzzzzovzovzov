using System.Diagnostics.CodeAnalysis;
using Content.Shared._Shitmed.Body;
using Content.Shared.Body.Components;
using Content.Shared.Body.Part;
using Content.Shared.DoAfter;
using Content.Shared.Humanoid;
using Robust.Shared.Configuration;
using Robust.Shared.Serialization;

namespace Content.Shared._Goobstation.HardcoreMedical;

[CVarDefs]
public sealed class HardMedCVars
{
    public static readonly CVarDef<bool> Enabled = CVarDef.Create("hardmed.enabled", true, CVar.SERVERONLY);
    public static readonly CVarDef<float> PneumoSeconds = CVarDef.Create("hardmed.pneumo_seconds", 210f, CVar.SERVERONLY);
    public static readonly CVarDef<float> PneumoChance = CVarDef.Create("hardmed.pneumo_chance", 0.45f, CVar.SERVERONLY);
    public static readonly CVarDef<float> BlastChance = CVarDef.Create("hardmed.blast_chance", 0.30f, CVar.SERVERONLY);
    public static readonly CVarDef<float> FractureChance = CVarDef.Create("hardmed.fracture_chance", 0.20f, CVar.SERVERONLY);
    public static readonly CVarDef<float> SepsisSeconds = CVarDef.Create("hardmed.sepsis_seconds", 300f, CVar.SERVERONLY);
    public static readonly CVarDef<int> DcsMinExposure = CVarDef.Create("hardmed.dcs_min_exposure", 8, CVar.SERVERONLY);
    public static readonly CVarDef<float> DcsStrokeFatal = CVarDef.Create("hardmed.dcs_stroke_fatal", 0.55f, CVar.SERVERONLY);
}

/// <summary>Collapsed lung. Death by suffocation unless the pleural cavity is drained.</summary>
[RegisterComponent]
public sealed partial class PneumothoraxComponent : Component
{
    public float DeathSeconds = 210f;
    public bool Incised;
    public TimeSpan Deadline;
}

/// <summary>Broken leg: slow + running tears tissue.</summary>
[RegisterComponent]
public sealed partial class FracturedLegComponent : Component
{
    [DataField] public float SpeedMultiplier = 0.6f;
    [DataField] public float BurstCooldownSeconds = 4f;
    public TimeSpan NextBurst;
}

/// <summary>Auto-added to humanoids. Tracks vacuum exposure and the bends.</summary>
[RegisterComponent]
public sealed partial class DecompressionTrackerComponent : Component
{
    public int ExposedSeconds;
    public bool Sick;
    public TimeSpan SickSince;
    public int HyperbaricSeconds;
}

/// <summary>Wound infection: fever -> necrosis -> septic shock -> cardiac arrest.</summary>
[RegisterComponent]
public sealed partial class SepsisComponent : Component
{
    [DataField] public BodyPartType Limb = BodyPartType.Arm;
    public float DeathSeconds = 300f;
    public TimeSpan Start;
    public int Stage;
    public bool LimbLost;
    public bool Amputated;
    public TimeSpan StumpDeadline;
}

[Serializable, NetSerializable] public sealed partial class PneumoIncisionDoAfterEvent : SimpleDoAfterEvent { }
[Serializable, NetSerializable] public sealed partial class PneumoDrainDoAfterEvent : SimpleDoAfterEvent { }
[Serializable, NetSerializable] public sealed partial class AmputationDoAfterEvent : SimpleDoAfterEvent { }
[Serializable, NetSerializable] public sealed partial class CauterizeDoAfterEvent : SimpleDoAfterEvent { }

public static class HardMedHelpers
{
    public static bool IdHas(string id, string[] fragments)
    {
        foreach (var f in fragments)
            if (id.Contains(f, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>
    /// Woundmed/Shitmed bodies apply damage to individual body parts, not to the root mob.
    /// Resolves the humanoid root that should carry the condition, which body part was hit
    /// (null when unknown, e.g. simple bodies), and whether this DamageChangedEvent is the
    /// whole-body aggregate raised on a complex body root (part events already fired).
    /// Returns false for non-humanoids.
    /// </summary>
    public static bool TryGetDamageBody(IEntityManager ent, EntityUid uid,
        [NotNullWhen(true)] out EntityUid body, out BodyPartType? hitPart, out bool aggregate)
    {
        body = uid;
        hitPart = null;
        aggregate = false;

        if (ent.TryGetComponent<BodyPartComponent>(uid, out var part) && part.Body is { } owner)
        {
            body = owner;
            hitPart = part.PartType;
        }
        else if (ent.TryGetComponent<BodyComponent>(uid, out var bodyComp) && bodyComp.BodyType == BodyType.Complex)
        {
            aggregate = true;
        }

        return ent.HasComponent<HumanoidAppearanceComponent>(body);
    }

    public static bool HitsChest(BodyPartType? part) =>
        part is null || (part.Value & BodyPartType.Chest) != 0;

    public static bool HitsLeg(BodyPartType? part) =>
        part is null || (part.Value & (BodyPartType.Leg | BodyPartType.Foot)) != 0;
}
