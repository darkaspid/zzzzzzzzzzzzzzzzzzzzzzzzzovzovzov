using System.Numerics;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Maths;
using Robust.Shared.Random;

namespace Content.Server._Ultrakill;

/// <summary>Releases a horde (default: Filth) around itself on map init and deletes itself.</summary>
public sealed partial class UltrakillHordeSpawnerSystem : EntitySystem
{
    [Dependency] IRobustRandom _random = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<UltrakillHordeSpawnerComponent, MapInitEvent>(OnMapInit);
    }

    private void OnMapInit(EntityUid uid, UltrakillHordeSpawnerComponent comp, MapInitEvent args)
    {
        var coords = Transform(uid).Coordinates;
        for (var i = 0; i < comp.Count; i++)
        {
            var offset = _random.NextAngle().ToVec() * _random.NextFloat(comp.Radius);
            Spawn(comp.Prototype, coords.Offset(offset));
        }

        QueueDel(uid);
    }
}