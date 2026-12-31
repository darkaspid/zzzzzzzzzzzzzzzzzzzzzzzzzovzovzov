using System.Numerics;
using Robust.Shared.Map;
using Robust.Shared.Serialization;

namespace Content.Shared._Gore;

[Serializable, NetSerializable]
public sealed class RealisticBlastVisualEvent : EntityEventArgs
{
    public Vector2 Position { get; }
    public MapId MapId { get; }
    public float PowerScale { get; }
    public float Radius { get; }
    public float WaveSpeed { get; }
    public float Confinement { get; }

    public RealisticBlastVisualEvent(
        Vector2 position,
        MapId mapId,
        float powerScale,
        float radius,
        float waveSpeed,
        float confinement)
    {
        Position = position;
        MapId = mapId;
        PowerScale = powerScale;
        Radius = radius;
        WaveSpeed = waveSpeed;
        Confinement = confinement;
    }
}