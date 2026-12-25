using Content.Shared._Goobstation.BloodGroups;
using Robust.Shared.Prototypes;

namespace Content.Server._Goobstation.BloodGroups;

[RegisterComponent]
public sealed partial class BloodGroupComponent : Component
{
    [DataField] public ProtoId<BloodGroupPrototype> Group;
    [DataField] public string Species = string.Empty;
    /// <summary>Антигены, к которым уже есть антитела.</summary>
    [DataField] public HashSet<ProtoId<BloodAntigenPrototype>> Sensitized = new();
    /// <summary>Идущая иммунизация: антиген -> когда появятся антитела.</summary>
    [ViewVariables] public Dictionary<ProtoId<BloodAntigenPrototype>, TimeSpan> Pending = new();
    /// <summary>Тяжесть гемолитической реакции.</summary>
    [ViewVariables] public float Reaction;
    [ViewVariables] public TimeSpan NextPopup;
}