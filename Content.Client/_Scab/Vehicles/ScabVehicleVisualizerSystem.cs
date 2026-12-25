using Content.Shared._Scab.Vehicles;
using Robust.Client.GameObjects;

namespace Content.Client._Scab.Vehicles;

/// <summary>
/// Борта темнеют по здоровью, копоть проступает на повреждённых сторонах,
/// слои разрушенных деталей скрываются, свет фар включается вместе с фарами.
/// </summary>
public sealed partial class ScabVehicleVisualizerSystem : VisualizerSystem<ScabVehicleComponent>
{
    [Dependency] private SpriteSystem _sprite = default!;

    private static readonly Color Dead = Color.FromHex("#241c14");

    private static readonly (VehicleVisuals Key, string Layer)[] Sides =
    {
        (VehicleVisuals.North, "north"),
        (VehicleVisuals.South, "south"),
        (VehicleVisuals.East, "east"),
        (VehicleVisuals.West, "west"),
    };

    protected override void OnAppearanceChange(EntityUid uid, ScabVehicleComponent component, ref AppearanceChangeEvent args)
    {
        if (args.Sprite == null)
            return;

        var sprite = (uid, args.Sprite);

        foreach (var (key, layer) in Sides)
        {
            if (!AppearanceSystem.TryGetData<float>(uid, key, out var f, args.Component))
                continue;

            if (_sprite.LayerMapTryGet(sprite, layer, out var idx, false))
                _sprite.LayerSetColor(sprite, idx, Color.InterpolateBetween(Dead, component.TintAlive, Math.Clamp(f, 0f, 1f)));

            // Копоть/вмятины проступают по мере повреждений стороны
            SetVisible(sprite, "scorch_" + layer + "_a", f < 0.7f);
            SetVisible(sprite, "scorch_" + layer + "_b", f < 0.4f);
        }

        // Фары, лучи и стоп-сигналы ведёт ScabVehicleAnimSystem (там же мигание при сбитом двигателе и торможение)

        if (AppearanceSystem.TryGetData<string>(uid, VehicleVisuals.Destroyed, out var destroyed, args.Component))
        {
            var set = new HashSet<string>(destroyed.Split(',', StringSplitOptions.RemoveEmptyEntries));
            foreach (var part in component.Parts)
            {
                foreach (var key in part.Layers)
                    SetVisible(sprite, key, !set.Contains(part.Id));
            }
        }
    }

    private void SetVisible(Entity<SpriteComponent?> sprite, string key, bool visible)
    {
        if (_sprite.LayerMapTryGet(sprite, key, out var idx, false))
            _sprite.LayerSetVisible(sprite, idx, visible);
    }
}