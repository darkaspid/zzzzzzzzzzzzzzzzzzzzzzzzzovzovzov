using System.Numerics;
using Robust.Shared.Containers;

namespace Content.Server._Goobstation.PhaseBlade;

public enum PhaseBladeFlightState : byte
{
    Outbound,
    Hover,
    Return,
    Spiral,
}

/// <summary>Серверное состояние летящего клинка. Сам предмет лежит в контейнере этой сущности.</summary>
[RegisterComponent]
public sealed partial class PhaseBladeFlightComponent : Component
{
    public EntityUid Owner;
    public EntityUid Blade;
    public Container Container = default!;
    public PhaseBladeFlightState State;
    public bool Released;
    public float Age;
    public float Side = 1f;

    // Бросок по дуге: квадратичная кривая Безье.
    public Vector2 Start, Control, End;
    public float Progress;
    public float PathLength = 1f;

    public float HoverLeft;
    public bool WallHover;
    public float SparkTimer;

    // Возврат: самонаведение с ограниченным радиусом поворота даёт красивые дуги.
    public float ReturnTime;
    public Vector2 Velocity;

    // Спираль.
    public float Elapsed;
    public float Phase;

    public Dictionary<EntityUid, float> HitCooldowns = new();
}

/// <summary>Метка фазы: помеченная цель получает «Разрыв» от следующего рывка.</summary>
[RegisterComponent]
public sealed partial class PhaseMarkComponent : Component
{
    public TimeSpan Expires;
    public EntityUid? Visual;
}
