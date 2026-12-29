// SPDX-FileCopyrightText: 2026 SoftSim contributors
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections.Generic;
using System.Numerics;
using Content.Client.Inventory;
using Content.Goobstation.Common.SoftSim;
using Content.Goobstation.Common.SoftSim.Core;
using Content.Shared.Inventory;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Configuration;
using Robust.Shared.Prototypes;

namespace Content.Goobstation.Client.SoftSim;

/// <summary>Our shader on one clothing layer, and what was there before.</summary>
public sealed class SoftSimClothLayer
{
    public ShaderInstance Shader = default!;
    public string Kind = string.Empty;
    public ShaderInstance? Original;
    public string? OriginalPrototype;
}

[RegisterComponent]
public sealed partial class SoftSimWearerComponent : Component
{
    public SoftSimMotion Motion;
    public readonly BoneChain Chain = new();
    public readonly Dictionary<string, SoftSimClothLayer> Layers = new();
}

/// <summary>Cloaks, mantles and lab coats: a per-layer shader driven by a bone chain.</summary>
public sealed partial class SoftSimClothingSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IEyeManager _eye = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SpriteSystem _sprite = default!;
    [Dependency] private SoftSimVisualSystem _visuals = default!;
    [Dependency] private SoftSimWindClientSystem _wind = default!;

    // slot, shoulder height in the 32px frame (0 = feet), strength
    private static readonly (string Slot, float Anchor, float Strength)[] Slots =
    {
        ("neck", 0.7f, 1f),
        ("outerClothing", 0.55f, 0.85f),
    };

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<SoftSimWearerComponent, ComponentShutdown>(OnShutdownWearer);
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        var enabled = _cfg.GetCVar(SoftSimCVars.Cloth);
        var eyeRotation = _eye.CurrentEye.Rotation;
        var map = _eye.CurrentEye.Position.MapId;
        var bounds = _eye.GetWorldViewport().Enlarged(1f);

        var query = EntityQueryEnumerator<InventorySlotsComponent, SpriteComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var slots, out var sprite, out var xform))
        {
            if (!enabled || xform.MapID != map || !bounds.Contains(_transform.GetWorldPosition(xform)))
            {
                if (HasComp<SoftSimWearerComponent>(uid))
                    RemCompDeferred<SoftSimWearerComponent>(uid);
                continue;
            }

            var wearer = EnsureComp<SoftSimWearerComponent>(uid);
            wearer.Motion.Update(xform, frameTime);

            var gridRotation = xform.GridUid is { } grid ? _transform.GetWorldRotation(grid) : Angle.Zero;
            // Into the sprite's own frame, so a lying (rotated) body flutters along its own length.
            var toSprite = gridRotation + eyeRotation - sprite.Rotation;
            wearer.Chain.Update(frameTime,
                toSprite.RotateVec(wearer.Motion.Velocity),
                toSprite.RotateVec(_wind.GetWind(xform)));

            var still = wearer.Chain.IsAtRest();

            foreach (var (slot, anchor, strength) in Slots)
            {
                if (!slots.VisualLayerKeys.TryGetValue(slot, out var keys))
                    continue;

                var flutters = !still
                               && _inventory.TryGetSlotEntity(uid, slot, out var item)
                               && _visuals.RuleFor(item.Value) == SoftSimKind.Cloth;

                Apply((uid, sprite), wearer, slot, keys, flutters, anchor, strength);
            }
        }
    }

    private void Apply(Entity<SpriteComponent> ent, SoftSimWearerComponent wearer, string slot,
        HashSet<string> keys, bool flutters, float anchor, float strength)
    {
        foreach (var key in keys)
        {
            if (!_sprite.LayerMapTryGet(ent.AsNullable(), key, out var index, false)
                || !_sprite.TryGetLayer(ent.AsNullable(), key, out var layer, false)
                || layer.CopyToShaderParameters != null) // the displacement map itself is never drawn
                continue;

            var id = $"{slot}/{key}";
            wearer.Layers.TryGetValue(id, out var state);
            var applied = state != null && layer.Shader == state.Shader;

            if (!flutters)
            {
                if (applied)
                    Restore(ent.Comp, index, state!);
                continue;
            }

            if (!applied)
            {
                var kind = layer.ShaderPrototype?.Id switch
                {
                    null when layer.Shader == null => "SoftSimCloth",
                    "unshaded" => "SoftSimClothUnshaded",
                    "DisplacedDraw" => "SoftSimClothDisplaced",
                    "DisplacedStencilDraw" => "SoftSimClothDisplacedStencil",
                    _ => null, // an effect we don't know how to combine with
                };

                if (kind == null)
                    continue;

                // One instance per layer: each one receives its own displacement map.
                if (state == null || state.Kind != kind)
                {
                    state?.Shader.Dispose();
                    wearer.Layers[id] = state = new SoftSimClothLayer
                    {
                        Kind = kind,
                        Shader = _prototypes.Index<ShaderPrototype>(kind).InstanceUnique(),
                    };
                }

                state.Original = layer.Shader;
                state.OriginalPrototype = layer.ShaderPrototype?.Id;
                SetUniforms(state.Shader, wearer.Chain, anchor, strength);
                ent.Comp.LayerSetShader(index, state.Shader, kind);
                continue;
            }

            SetUniforms(state!.Shader, wearer.Chain, anchor, strength);
        }
    }

    private static void SetUniforms(ShaderInstance shader, BoneChain chain, float anchor, float strength)
    {
        shader.SetParameter("b1", chain.Offset[1] * strength);
        shader.SetParameter("b2", chain.Offset[2] * strength);
        shader.SetParameter("b3", chain.Offset[3] * strength);
        shader.SetParameter("flare", chain.Flare * strength);
        shader.SetParameter("flutter", chain.Flutter * strength);
        shader.SetParameter("lift", chain.Lift * strength);
        shader.SetParameter("phase", chain.Phase);
        shader.SetParameter("anchor", anchor);
        shader.SetParameter("frame", 32f);
    }

    private static void Restore(SpriteComponent sprite, int index, SoftSimClothLayer state)
    {
        if (state.OriginalPrototype == "unshaded")
            sprite.LayerSetShader(index, state.Shader, "unshaded"); // the instance is ignored for unshaded
        else
            sprite.LayerSetShader(index, state.Original, state.OriginalPrototype);
    }

    private void OnShutdownWearer(Entity<SoftSimWearerComponent> ent, ref ComponentShutdown args)
    {
        if (TryComp<SpriteComponent>(ent, out var sprite) && TryComp<InventorySlotsComponent>(ent, out var slots))
        {
            foreach (var (slot, anchor, strength) in Slots)
            {
                if (slots.VisualLayerKeys.TryGetValue(slot, out var keys))
                    Apply((ent.Owner, sprite), ent.Comp, slot, keys, false, anchor, strength);
            }
        }

        foreach (var layer in ent.Comp.Layers.Values)
            layer.Shader.Dispose();

        ent.Comp.Layers.Clear();
    }
}
