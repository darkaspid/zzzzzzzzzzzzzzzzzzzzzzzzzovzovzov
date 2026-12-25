using Content.Shared.Chemistry.Reagent;
using Content.Shared.DoAfter;
using Content.Shared.Humanoid.Prototypes;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._Goobstation.BloodGroups;

/// <summary>Антиген. Natural = у реципиента без антигена уже есть антитела (как в ABO).</summary>
[Prototype]
public sealed partial class BloodAntigenPrototype : IPrototype
{
    [IdDataField] public string ID { get; private set; } = default!;
    [DataField("system", required: true)] public ProtoId<BloodSystemPrototype> BloodSystem { get; private set; }
    [DataField] public string DisplayName { get; private set; } = string.Empty;
    [DataField] public bool Natural { get; private set; }
    [DataField] public float Severity { get; private set; } = 1f;
}

/// <summary>Группа крови = набор антигенов + свой реагент + этикетка пакета.</summary>
[Prototype]
public sealed partial class BloodGroupPrototype : IPrototype
{
    [IdDataField] public string ID { get; private set; } = default!;
    [DataField("system", required: true)] public ProtoId<BloodSystemPrototype> BloodSystem { get; private set; }
    [DataField] public string DisplayName { get; private set; } = string.Empty;
    [DataField(required: true)] public ProtoId<ReagentPrototype> Reagent { get; private set; }
    [DataField] public float Weight { get; private set; } = 1f;
    [DataField] public string LabelCode { get; private set; } = "Raw";
    [DataField] public HashSet<ProtoId<BloodAntigenPrototype>> Antigens { get; private set; } = new();
}

/// <summary>Система групп крови расы. Между системами совместимости нет.</summary>
[Prototype]
public sealed partial class BloodSystemPrototype : IPrototype
{
    [IdDataField] public string ID { get; private set; } = default!;
    [DataField] public List<ProtoId<SpeciesPrototype>> Species { get; private set; } = new();
    /// <summary>Кровь расы до назначения группы.</summary>
    [DataField(required: true)] public ProtoId<ReagentPrototype> DefaultReagent { get; private set; }
    /// <summary>"Безымянная" кровь: универсальный донор для этой системы.</summary>
    [DataField] public List<ProtoId<ReagentPrototype>> LegacyReagents { get; private set; } = new();
}

[RegisterComponent, NetworkedComponent]
public sealed partial class BloodBagComponent : Component
{
    [DataField] public string Solution = "bag";
    /// <summary>true = забор крови у донора, false = переливание.</summary>
    [DataField] public bool Drawing;
    [DataField] public float Delay = 2f;
    [DataField] public float Chunk = 10f;
    /// <summary>Ниже этого уровня крови донора забор запрещён.</summary>
    [DataField] public float MinDonorLevel = 0.8f;
}

[RegisterComponent, NetworkedComponent]
public sealed partial class BloodTestKitComponent : Component
{
    [DataField] public float Delay = 3f;
}

[Serializable, NetSerializable]
public enum BloodBagVisuals : byte
{
    Label,
}

[Serializable, NetSerializable]
public sealed partial class BloodBagDoAfterEvent : SimpleDoAfterEvent;

[Serializable, NetSerializable]
public sealed partial class BloodTestDoAfterEvent : SimpleDoAfterEvent;