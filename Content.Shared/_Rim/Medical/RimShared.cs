using Content.Shared.DoAfter;
using Content.Shared.Movement.Systems;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._Rim.Medical;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class RimBodyComponent : Component
{
    [DataField(required: true)]
    public ProtoId<RimBodyPrototype> Body;

    [DataField, AutoNetworkedField] public float Pain;
    [DataField, AutoNetworkedField] public float Consciousness = 1;
    [DataField, AutoNetworkedField] public float Sight = 1;
    [DataField, AutoNetworkedField] public float Hearing = 1;
    [DataField, AutoNetworkedField] public float Speed = 1;

    // Расширенная телеметрия для реалистичных клиентских эффектов крита, пульса и адреналина
    [DataField, AutoNetworkedField] public float Blood = 1;
    [DataField, AutoNetworkedField] public float SpO2 = 0.98f;
    [DataField, AutoNetworkedField] public float HeartRate = 75f;
    [DataField, AutoNetworkedField] public float Adrenaline;
    [DataField, AutoNetworkedField] public RimShock Shock;
    [DataField, AutoNetworkedField] public bool Arrest;
    [DataField, AutoNetworkedField] public bool DownedByPain;
    [DataField, AutoNetworkedField] public int CollapseCount;
    [DataField, AutoNetworkedField] public int SurgeCount;

    /// <summary>Живое состояние. Только на сервере.</summary>
    public RimBodyState? State;
    /// <summary>Ранение, которое врач выбрал лечить первым.</summary>
    public int Priority;
    /// <summary>Уже оторванные у настоящего тела конечности.</summary>
    public HashSet<string> Severed = new();
}

[Prototype("rimBody")]
public sealed partial class RimBodyPrototype : IPrototype
{
    [IdDataField] public string ID { get; private set; } = default!;
    [DataField] public string Material = "flesh";
    [DataField] public float HpScale = 1;
    [DataField] public float Pain = 1;
    [DataField] public float Bleed = 1;
    [DataField] public float Infection = 1;
    [DataField] public float Heal = 1;
    [DataField] public float Regrow;
    [DataField] public bool Blood = true;
    [DataField] public bool Breathes = true;
    [DataField] public bool Systemic = true;
    [DataField] public bool Natural = true;
    [DataField] public bool Heart = true;
    [DataField] public bool Machine;
    [DataField(required: true)] public List<string> Parts = new();
}

/// <summary>Делает обычный предмет медицинским, не трогая его прототип.</summary>
[Prototype("rimItem")]
public sealed partial class RimItemPrototype : IPrototype
{
    /// <summary>ID прототипа сущности.</summary>
    [IdDataField] public string ID { get; private set; } = default!;
    [DataField(required: true)] public RimAction Action;
    /// <summary>Для инструментов хирургии.</summary>
    [DataField] public RimTool Tool;
    [DataField] public float Quality = 0.5f;
    [DataField] public float Time = 3;
    [DataField] public bool Consume;
    /// <summary>Пусто - подходит для всех материалов.</summary>
    [DataField] public List<string> Materials = new();
}

[Serializable, NetSerializable]
public sealed partial class RimTreatDoAfterEvent : SimpleDoAfterEvent;

[Serializable, NetSerializable]
public sealed class RimInjuryView
{
    public int Id;
    public RimInjuryType Type;
    public float Severity, Bleed, Bacteria, Dressing, Soak;
    public bool Packed, Repaired, Splinted, Fixed, Foreign;
    public List<RimProcedure> Procedures = new();
}

[Serializable, NetSerializable]
public sealed class RimPartView
{
    public string Name = "";
    public string Region = "";
    public float Health, X, Y;
    public bool Missing;
    public List<RimInjuryView> Injuries = new();
}

[Serializable, NetSerializable]
public sealed class RimHealthStateEvent : EntityEventArgs
{
    public NetEntity Patient;
    public bool Open, Full, HasHeart, HasBlood, Machine;
    public string Material = "flesh";
    public float Consciousness, Pain, Bleed, Blood, HeartRate, Pressure, SpO2, Temperature;
    public float Toxin, Radiation, Sepsis, Skull, Pericardium, Hemothorax, Abdomen, AirRight, AirLeft, BrainDamage;
    public RimRhythm Rhythm;
    public RimShock Shock;
    public string? DeathCause;
    public RimProcedure? Operation;
    public RimTool NextTool;
    public int Step, Steps;
    public List<string> Tourniquets = new();
    public List<RimProcedure> CavityProcedures = new();
    public List<(RimCap Cap, float Value)> Capacities = new();
    public List<RimPartView> Parts = new();
}

[Serializable, NetSerializable]
public sealed class RimPriorityEvent : EntityEventArgs
{
    public NetEntity Patient;
    public int Injury;
}

[Serializable, NetSerializable]
public sealed class RimPlanEvent : EntityEventArgs
{
    public NetEntity Patient;
    public int Injury;
    public RimProcedure Procedure;
}

[Serializable, NetSerializable]
public sealed class RimTourniquetOffEvent : EntityEventArgs
{
    public NetEntity Patient;
    public string Region = "";
}

[Serializable, NetSerializable]
public sealed class RimCloseEvent : EntityEventArgs
{
    public NetEntity Patient;
}

/// <summary>Скорость считается в shared, чтобы движение предсказывалось без рывков.</summary>
public sealed partial class RimMovementSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<RimBodyComponent, RefreshMovementSpeedModifiersEvent>(OnRefresh);
    }

    private void OnRefresh(Entity<RimBodyComponent> ent, ref RefreshMovementSpeedModifiersEvent args)
    {
        args.ModifySpeed(ent.Comp.Speed, ent.Comp.Speed);
    }
}

/// <summary>Кто-то применяет лечебный предмет старой системой, например из руки на себя.</summary>
[ByRefEvent]
public record struct RimUseMedicineEvent(EntityUid User, EntityUid Item);

/// <summary>Цикл штатного массажа сердца.</summary>
[ByRefEvent]
public record struct RimCprEvent(bool Repeat = false);