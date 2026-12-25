using System.Numerics;
using Content.Shared.Actions;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._Goobstation.PhaseBlade;

[RegisterComponent]
public sealed partial class PhaseBladeComponent : Component
{
    [DataField] public EntProtoId BlinkActionId = "ActionPhaseBladeBlink";
    [DataField] public EntProtoId ThrowActionId = "ActionPhaseBladeThrow";
    [DataField] public EntProtoId SpiralActionId = "ActionPhaseBladeSpiral";
    [DataField] public EntProtoId FlyingId = "PhaseBladeFlying";

    [DataField] public EntityUid? BlinkAction;
    [DataField] public EntityUid? ThrowAction;
    [DataField] public EntityUid? SpiralAction;

    /// <summary>Множитель урона клинка в полёте (бросок и спираль).</summary>
    [DataField] public float FlightDamageMultiplier = 2.5f;
    /// <summary>Доп. удар «Разрыв» при рывке в помеченную цель (доля от урона клинка).</summary>
    [DataField] public float RendMultiplier = 0.6f;
    /// <summary>Эхо: отложенный удар по месту, откуда ты исчез.</summary>
    [DataField] public float EchoMultiplier = 0.5f;
    [DataField] public float EchoDelay = 0.35f;
    [DataField] public float EchoRadius = 1.6f;
    [DataField] public float MarkDuration = 6f;

    [DataField] public float BlinkRange = 6f;
    [DataField] public float ThrowRange = 10f;
    [DataField] public float ThrowSpeed = 38f;
    [DataField] public float ReturnSpeed = 52f;
    [DataField] public float CursorSnapRadius = 3f;
    /// <summary>Изгиб траектории броска как доля от дальности.</summary>
    [DataField] public float ArcBend = 0.3f;

    [DataField] public float SpiralTurns = 5f;
    [DataField] public float SpiralDuration = 2.5f;
    [DataField] public float SpiralStartRadius = 1f;
    [DataField] public float SpiralEndRadius = 4.2f;
    /// <summary>Размер вторичного (встречного) витка: из него вырастает звезда-гипотрохоида.</summary>
    [DataField] public float SpiralLobeRatio = 0.33f;
    [DataField] public float SpiralLobeFrequency = -3f;

    public EntityUid? LastHit;
    public TimeSpan LastHitTime;
    public bool PendingReset;
}

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class PhaseBladeFlyingComponent : Component
{
    /// <summary>Скорость вращения спрайта, рад/с.</summary>
    [DataField, AutoNetworkedField] public float SpinSpeed = 32f;

    /// <summary>Сколько секунд живёт хвост за клинком.</summary>
    [DataField, AutoNetworkedField] public float TrailLifetime = 0.5f;
}

/// <summary>Сетевое событие для визуалки рывка: послеобразы, полоса, сплющивание.</summary>
[Serializable, NetSerializable]
public sealed class PhaseBladeBlinkVisualEvent : EntityEventArgs
{
    public NetEntity User;
    public Vector2 From;
    public Vector2 To;

    public PhaseBladeBlinkVisualEvent(NetEntity user, Vector2 from, Vector2 to)
    {
        User = user;
        From = from;
        To = to;
    }
}

public sealed partial class PhaseBladeBlinkEvent : InstantActionEvent;
public sealed partial class PhaseBladeThrowEvent : WorldTargetActionEvent;
public sealed partial class PhaseBladeSpiralEvent : InstantActionEvent;
