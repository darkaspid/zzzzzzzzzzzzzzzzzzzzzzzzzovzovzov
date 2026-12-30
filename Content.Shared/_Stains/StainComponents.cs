using Content.Shared.Chemistry;
using Content.Shared.Chemistry.Components;
using Content.Shared.DoAfter;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared._Stains;

/// <summary>Where on the body a stain sits. Surface = the whole object (items lying around, held in hands).</summary>
[Serializable, NetSerializable]
public enum StainZone : byte { Surface, Head, Torso, Hands, Legs, Feet }

[DataDefinition, Serializable, NetSerializable]
public partial struct StainEntry
{
    [DataField] public StainZone Zone;
    [DataField] public string Reagent;
    [DataField] public Color Color;
    [DataField] public float Amount;
    [DataField] public TimeSpan DriesAt;
}

/// <summary>Anything that currently has (or had) stains: clothing, items, mob skin.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class StainableComponent : Component
{
    /// <summary>Maximum amount of one zone; reaching it means fully soaked.</summary>
    public const float Capacity = 10f;

    [DataField, AutoNetworkedField] public List<StainEntry> Stains = new();

    /// <summary>Seed of the splatter pattern, so two shirts never look identical.</summary>
    [DataField, AutoNetworkedField] public int Seed;
}

/// <summary>Mobs that collect dirt from puddles, wounds, splashes and each other.</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class StainTargetComponent : Component
{
    // Server-only bookkeeping.
    public Robust.Shared.Map.MapCoordinates LastPosition;
    public TimeSpan NextDrip;
    public TimeSpan NextPopup;
}

public enum WashStationKind : byte { Sink, Shower, Washer }

[RegisterComponent]
public sealed partial class WashStationComponent : Component
{
    [DataField(required: true)] public WashStationKind Kind;
    [DataField] public TimeSpan CycleTime = TimeSpan.FromSeconds(25);
    [DataField] public TimeSpan ShowerTime = TimeSpan.FromSeconds(60);

    public bool Running;
    public TimeSpan EndsAt;
    public TimeSpan NextPuddle;
    public EntityUid? Sound;
}

[Serializable, NetSerializable]
public enum WashStationVisuals : byte { Running }

[Serializable, NetSerializable]
public sealed partial class WashDoAfterEvent : SimpleDoAfterEvent;

/// <summary>Broadcast whenever a solution splashes onto an entity.</summary>
[ByRefEvent]
public readonly record struct StainSplashEvent(EntityUid Target, Solution Solution, ReactionMethod Method);
