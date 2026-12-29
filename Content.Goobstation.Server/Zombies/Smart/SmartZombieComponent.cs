// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC.Pathfinding;
using Robust.Shared.Map;

namespace Content.Goobstation.Server.Zombies.Smart;

/// <summary>
/// Runtime-состояние мозга одного зомби. Вешается автоматически, в прототипах указывать не нужно.
/// </summary>
[RegisterComponent, Access(typeof(SmartZombieSystem))]
public sealed partial class SmartZombieComponent : Component
{
    [ViewVariables] public ZombieState State = ZombieState.Idle;

    /// <summary>Кого преследуем.</summary>
    [ViewVariables] public EntityUid? Target;

    /// <summary>Преграда (окно, решётка, дверь, шкаф), которую сейчас ломаем.</summary>
    [ViewVariables] public EntityUid? Barrier;

    /// <summary>Всё, что зомби знает о добыче.</summary>
    public readonly Dictionary<EntityUid, PreyMemory> Memory = new();

    /// <summary>Преграды, которые ударили током: не трогать до указанного времени.</summary>
    public readonly Dictionary<EntityUid, TimeSpan> Avoid = new();

    /// <summary>Проверенные и пустые следы: орда не должна подсовывать их заново.</summary>
    public readonly Dictionary<EntityUid, TimeSpan> Cleared = new();

    public Stimulus? Heard;

    public TimeSpan NextThink;
    public TimeSpan NextSiege;
    public TimeSpan BreachUntil;
    public MapCoordinates? AmbushPoint;
    public TimeSpan AmbushUntil;
    public TimeSpan ReactUntil;
    public TimeSpan NextCall;
    public TimeSpan SearchPointUntil;
    public TimeSpan NextWander;
    public TimeSpan FrenzyUntil;

    public readonly Queue<MapCoordinates> SearchPoints = new();

    public int HordeId = -1;
    public int HordeSize = 1;
    public Vector2 HordeCenter;

    public float SpeedScale = 1f;

    // Отслеживание застревания.
    public Vector2 ProgressPosition;
    public TimeSpan ProgressTime;

    // Проверка "проще обойти или проломить".
    public EntityUid? RouteTarget;
    public Task<PathResultEvent>? RouteTask;
    public CancellationTokenSource? RouteCancel;
    public bool RouteIsOpen;
    public TimeSpan RouteValidUntil;
}

public enum ZombieState : byte
{
    Idle,
    Investigate,
    Search,
    Chase,
    Breach,
    Attack,
}

/// <summary>Что зомби помнит о конкретной жертве.</summary>
public struct PreyMemory
{
    public MapCoordinates Position;
    public Vector2 Velocity;
    public TimeSpan SeenAt;

    /// <summary>Видел сам (true) или узнал от орды (false).</summary>
    public bool Firsthand;

    /// <summary>Шкаф или ящик, в который жертва залезла на глазах у зомби.</summary>
    public EntityUid? HidingIn;
}

/// <summary>Услышанный звук.</summary>
public struct Stimulus
{
    public MapCoordinates Position;
    public float Strength;
    public TimeSpan HeardAt;

    /// <summary>Через сколько пересказов дошёл крик. Ограничивает эхо по всей станции.</summary>
    public int Hops;
}
