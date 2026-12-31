// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Explosion;
using Content.Shared.Explosion.Components;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Shared.GameStates;
using Robust.Shared.Graphics.RSI;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Client.Explosion;

public sealed partial class ExplosionOverlaySystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IPrototypeManager _protoMan = default!;
    [Dependency] private readonly IResourceCache _resCache = default!;
    [Dependency] private readonly IOverlayManager _overlayMan = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly SharedPointLightSystem _lights = default!;
    [Dependency] private readonly SharedMapSystem _mapSystem = default!;
    [Dependency] private readonly SharedAppearanceSystem _appearance = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ExplosionVisualsComponent, ComponentInit>(OnExplosionInit);
        SubscribeLocalEvent<ExplosionVisualsComponent, ComponentRemove>(OnCompRemove);
        SubscribeLocalEvent<ExplosionVisualsComponent, ComponentHandleState>(OnExplosionHandleState);
        _overlayMan.AddOverlay(new ExplosionOverlay(_appearance));
    }

    private void OnExplosionHandleState(EntityUid uid, ExplosionVisualsComponent component, ref ComponentHandleState args)
    {
        if (args.Current is not ExplosionVisualsState state)
            return;

        component.Epicenter = state.Epicenter;
        component.SpaceTiles = state.SpaceTiles;
        component.Tiles.Clear();

        foreach (var (nent, data) in state.Tiles)
        {
            component.Tiles[GetEntity(nent)] = data;
        }

        component.Intensity = state.Intensity;
        component.ExplosionType = state.ExplosionType;
        component.SpaceMatrix = state.SpaceMatrix;
        component.SpaceTileSize = state.SpaceTileSize;

        if (TryComp(uid, out ExplosionVisualsTexturesComponent? textures) && !textures.LightCalibrated && component.Intensity.Count > 0)
            SetupOrCalibrateLight(component, textures);
    }

    private void OnCompRemove(EntityUid uid, ExplosionVisualsComponent component, ComponentRemove args)
    {
        if (TryComp(uid, out ExplosionVisualsTexturesComponent? textures) &&
            textures.LightEntity != default &&
            !Deleted(textures.LightEntity))
        {
            QueueDel(textures.LightEntity);
            textures.LightEntity = default;
        }
    }

    private void OnExplosionInit(EntityUid uid, ExplosionVisualsComponent component, ComponentInit args)
    {
        var textures = EnsureComp<ExplosionVisualsTexturesComponent>(uid);
        textures.StartTime = _timing.CurTime;
        textures.Seed = _random.NextFloat(0.1f, 0.99f);

        if (!_protoMan.TryIndex(component.ExplosionType, out ExplosionPrototype? type))
            return;

        textures.FireColor = type.FireColor;
        textures.IntensityPerState = MathF.Max(type.IntensityPerState, 0.1f);
        textures.BaseLightColor = type.LightColor;

        var fireRsi = _resCache.GetResource<RSIResource>(type.TexturePath).RSI;
        textures.FireFrames.Clear();
        foreach (var state in fireRsi)
        {
            textures.FireFrames.Add(state.GetFrames(RsiDirection.South));
            if (textures.FireFrames.Count == type.FireStates)
                break;
        }

        if (component.Intensity.Count > 0)
            SetupOrCalibrateLight(component, textures);
    }

    private void SetupOrCalibrateLight(ExplosionVisualsComponent component, ExplosionVisualsTexturesComponent textures)
    {
        if (!_mapSystem.MapExists(component.Epicenter.MapId))
            return;

        var steps = Math.Max(component.Intensity.Count, 1);

        // Большой радиус (для ядерки до 115 тайлов!), чтобы вспышка с длинными тенями
        // пробивала коридоры, но цвет — чистый ослепляюще бело-золотой, а не кислотно-жёлтый.
        var radius = Math.Clamp(9.0f + steps * 2.25f, 10f, 115f);
        var energy = Math.Clamp(5.5f + MathF.Sqrt(steps) * 2.85f, 6.0f, 22.0f);

        if (textures.LightEntity == default || Deleted(textures.LightEntity))
            textures.LightEntity = Spawn("ExplosionLight", component.Epicenter);

        var light = _lights.EnsureLight(textures.LightEntity);
        _lights.SetCastShadows(textures.LightEntity, true, light);
        _lights.SetRadius(textures.LightEntity, radius, light);
        _lights.SetEnergy(textures.LightEntity, energy, light);
        _lights.SetColor(textures.LightEntity, new Color(1.0f, 0.97f, 0.88f), light);
        _lights.SetEnabled(textures.LightEntity, true, light);

        textures.InitialLightRadius = radius;
        textures.InitialLightEnergy = energy;
        textures.LightCalibrated = true;
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<ExplosionVisualsComponent, ExplosionVisualsTexturesComponent>();

        while (query.MoveNext(out var uid, out var visuals, out var textures))
        {
            if (textures.LightEntity == default || Deleted(textures.LightEntity))
                continue;

            var elapsed = (float) (now - textures.StartTime).TotalSeconds;
            if (elapsed < 0f)
                continue;

            var light = _lights.EnsureLight(textures.LightEntity);
            var steps = Math.Max(visuals.Intensity.Count, 1);
            var duration = Math.Clamp(1.1f + MathF.Sqrt(steps) * 0.42f, 1.2f, 3.8f);
            var t = Math.Clamp(elapsed / duration, 0f, 1f);

            if (t >= 1f)
            {
                _lights.SetEnergy(textures.LightEntity, 0f, light);
                _lights.SetEnabled(textures.LightEntity, false, light);
                continue;
            }

            // Фаза 1 (0..18%): ослепительный бело-золотой удар света по коридорам.
            // Фаза 2 (18..100%): мощное мерцающее огненно-оранжевое и багровое зарево.
            var flicker = t > 0.16f
                ? 0.82f + 0.18f * MathF.Sin(elapsed * 45f + textures.Seed * 19f) * MathF.Cos(elapsed * 28f)
                : 1f;

            var energyCurve = t < 0.18f
                ? MathF.Pow(1f - t / 0.18f, 0.55f) * 0.45f + 0.55f
                : MathF.Pow(1f - (t - 0.18f) / 0.82f, 1.75f) * 0.55f;

            var radiusCurve = 0.38f + 0.62f * MathF.Pow(1f - t, 0.72f);

            var baseCol = textures.BaseLightColor;
            var isExotic = baseCol.B > baseCol.R + 0.15f || (baseCol.G > baseCol.R + 0.15f && baseCol.G > 0.4f);

            Color curCol;
            if (isExotic)
            {
                curCol = Color.InterpolateBetween(new Color(1.0f, 0.99f, 0.95f), baseCol, MathF.Min(t * 3.0f, 1f));
            }
            else
            {
                curCol = t < 0.28f
                    ? Color.InterpolateBetween(new Color(1.0f, 0.97f, 0.88f), new Color(1.0f, 0.62f, 0.18f), t / 0.28f)
                    : Color.InterpolateBetween(new Color(1.0f, 0.62f, 0.18f), new Color(0.92f, 0.20f, 0.04f), (t - 0.28f) / 0.72f);
            }

            _lights.SetEnergy(textures.LightEntity, MathF.Max(0.05f, textures.InitialLightEnergy * energyCurve * flicker), light);
            _lights.SetRadius(textures.LightEntity, MathF.Max(2.5f, textures.InitialLightRadius * radiusCurve), light);
            _lights.SetColor(textures.LightEntity, curCol, light);
        }
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _overlayMan.RemoveOverlay<ExplosionOverlay>();
    }
}