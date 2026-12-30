using System.Numerics;
using Robust.Shared.GameStates;
using Robust.Shared.Map;
using Robust.Shared.Serialization;

namespace Content.Shared._Gore;

/// <summary>
/// A piece of a body flying through the air. The height is analytic (h + v*t - g*t^2/2),
/// so the component is sent only when a new arc starts, not every tick.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class GoreFlightComponent : Component
{
    public const float Gravity = 11f;

    [DataField, AutoNetworkedField] public TimeSpan ArcStart;
    [DataField, AutoNetworkedField] public float ArcHeight;
    [DataField, AutoNetworkedField] public float ArcVelocity;
    [DataField, AutoNetworkedField] public int Bounces;

    public float HeightAt(TimeSpan now)
    {
        var t = MathF.Max(0f, (float) (now - ArcStart).TotalSeconds);
        return MathF.Max(0f, ArcHeight + ArcVelocity * t - Gravity * t * t / 2f);
    }
}

/// <summary>Raised by the body systems instead of their old weak throw.</summary>
[ByRefEvent]
public record struct GoreLaunchEvent(EntityUid Piece, EntityUid? Body, Vector2 Direction, bool Handled = false);

/// <summary>A limb was pulverized instead of cut off.</summary>
[ByRefEvent]
public readonly record struct GoreBurstEvent(EntityUid Body);

/// <summary>Purely visual blood droplets, simulated by every client on its own.</summary>
[Serializable, NetSerializable]
public sealed class GoreSprayEvent : EntityEventArgs
{
    public NetCoordinates Origin;
    public Vector2 Direction;
    public Color Color;
    public int Count;
    public float Force;
    public float Height;

    /// <summary>Stump that keeps spurting in heartbeat rhythm.</summary>
    public NetEntity? Follow;
    public int Pulses;
}
