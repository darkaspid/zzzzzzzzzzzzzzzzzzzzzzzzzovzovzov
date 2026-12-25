using Content.Shared._Goobstation.PhaseBlade;
using Content.Shared.Item.ItemToggle.Components;
using Robust.Client.GameObjects;
using Robust.Shared.Timing;

namespace Content.Client._Goobstation.PhaseBlade;

/// <summary>Анимации самого клинка: рост лезвия при включении и пульсация света.</summary>
public sealed class PhaseBladeVisualsSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly SpriteSystem _sprite = default!;
    [Dependency] private readonly SharedPointLightSystem _lights = default!;

    private const float GrowTime = 0.24f;
    private readonly Dictionary<EntityUid, float> _grow = new();
    private readonly List<EntityUid> _done = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PhaseBladeComponent, AppearanceChangeEvent>(OnAppearance);
    }

    private void OnAppearance(Entity<PhaseBladeComponent> ent, ref AppearanceChangeEvent args)
    {
        if (args.Sprite == null || !TryComp<ItemToggleComponent>(ent, out var toggle))
            return;

        if (toggle.Activated)
            _grow[ent] = (float) _timing.RealTime.TotalSeconds;
        else
            _grow.Remove(ent);
    }

    public override void FrameUpdate(float frameTime)
    {
        var now = (float) _timing.RealTime.TotalSeconds;

        _done.Clear();
        foreach (var (uid, started) in _grow)
        {
            if (!TryComp<SpriteComponent>(uid, out var sprite)
                || !_sprite.LayerMapTryGet((uid, sprite), "blade", out var layer, false))
            {
                _done.Add(uid);
                continue;
            }

            var t = (now - started) / GrowTime;
            if (t >= 1f)
            {
                _sprite.LayerSetRsiState((uid, sprite), layer, "blade");
                _sprite.LayerSetAutoAnimated((uid, sprite), layer, true);
                _done.Add(uid);
                continue;
            }

            _sprite.LayerSetAutoAnimated((uid, sprite), layer, false);
            _sprite.LayerSetRsiState((uid, sprite), layer, $"grow{Math.Clamp((int) (t * 5f), 0, 4)}");
        }

        foreach (var uid in _done)
            _grow.Remove(uid);

        // Лёгкое дыхание света у включённого клинка.
        var query = EntityQueryEnumerator<PhaseBladeComponent, PointLightComponent, ItemToggleComponent>();
        while (query.MoveNext(out var uid, out _, out var light, out var toggle))
        {
            if (toggle.Activated)
                _lights.SetEnergy(uid, 2.1f + 0.45f * MathF.Sin(now * 8f), light);
        }
    }
}
