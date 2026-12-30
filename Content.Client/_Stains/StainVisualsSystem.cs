using System.Linq;
using System.Numerics;
using Content.Client.DisplacementMap;
using Content.Client.Inventory;
using Content.Shared._Stains;
using Content.Shared.DisplacementMap;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Humanoid;
using Content.Shared.Inventory;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._Stains;

/// <summary>
/// Draws dirt over any sprite layer: world sprite, icon in the UI, equipped and in-hand layers.
/// A copy of the layer is put right above the original and a shader paints splatters only on its opaque pixels,
/// so no extra textures are needed and clothes on top still cover what is below.
/// </summary>
public sealed partial class StainVisualsSystem : EntitySystem
{
    [Dependency] IGameTiming _timing = default!;
    [Dependency] IPrototypeManager _proto = default!;
    [Dependency] DisplacementMapSystem _displacement = default!;
    [Dependency] InventorySystem _inventory = default!;
    [Dependency] SharedHandsSystem _hands = default!;
    [Dependency] SpriteSystem _sprite = default!;

    private const string Prefix = "stain-overlay-";
    private static readonly ProtoId<ShaderPrototype> Plain = "StainOverlay";
    private static readonly ProtoId<ShaderPrototype> Displaced = "StainOverlayDisplaced";

    private static readonly Dictionary<HumanoidVisualLayers, StainZone> BodyLayers = new()
    {
        { HumanoidVisualLayers.Head, StainZone.Head }, { HumanoidVisualLayers.Snout, StainZone.Head },
        { HumanoidVisualLayers.HeadSide, StainZone.Head }, { HumanoidVisualLayers.HeadTop, StainZone.Head },
        { HumanoidVisualLayers.Hair, StainZone.Head }, { HumanoidVisualLayers.FacialHair, StainZone.Head },
        { HumanoidVisualLayers.Face, StainZone.Head },
        { HumanoidVisualLayers.Chest, StainZone.Torso }, { HumanoidVisualLayers.LArm, StainZone.Torso },
        { HumanoidVisualLayers.RArm, StainZone.Torso },
        { HumanoidVisualLayers.LHand, StainZone.Hands }, { HumanoidVisualLayers.RHand, StainZone.Hands },
        { HumanoidVisualLayers.Groin, StainZone.Legs }, { HumanoidVisualLayers.LLeg, StainZone.Legs },
        { HumanoidVisualLayers.RLeg, StainZone.Legs }, { HumanoidVisualLayers.Tail, StainZone.Legs },
        { HumanoidVisualLayers.LFoot, StainZone.Feet }, { HumanoidVisualLayers.RFoot, StainZone.Feet },
    };

    private readonly record struct Paint(Color Color, float Cover, float Low, float High);

    private sealed record Wanted(SpriteComponent.Layer Layer, List<Paint> Paints, int Seed, DisplacementData? Displacement);

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<StainOverlayComponent, ComponentShutdown>(OnShutdown);
    }

    private void OnShutdown(Entity<StainOverlayComponent> ent, ref ComponentShutdown args)
    {
        if (TryComp<SpriteComponent>(ent, out var sprite) && !TerminatingOrDeleted(ent))
            Clear((ent, sprite), ent.Comp);
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        var sprites = new List<Entity<SpriteComponent>>();
        var mobs = EntityQueryEnumerator<StainTargetComponent, SpriteComponent>();
        while (mobs.MoveNext(out var uid, out _, out var sprite))
            sprites.Add((uid, sprite));

        var items = EntityQueryEnumerator<StainableComponent, SpriteComponent>();
        while (items.MoveNext(out var uid, out _, out var sprite))
        {
            if (!HasComp<StainTargetComponent>(uid))
                sprites.Add((uid, sprite));
        }

        foreach (var ent in sprites)
            Refresh(ent);
    }

    private void Refresh(Entity<SpriteComponent> ent)
    {
        TryComp<StainOverlayComponent>(ent, out var overlay);
        var wanted = Collect(ent, overlay);

        if (wanted.Count == 0)
        {
            if (overlay != null && overlay.Keys.Count > 0)
                Clear(ent, overlay);
            return;
        }

        var hash = new HashCode();
        foreach (var want in wanted)
        {
            var layer = want.Layer;
            hash.Add(layer);
            hash.Add(layer.ActualRsi);
            hash.Add(layer.State.Name);
            hash.Add(layer.Visible);
            hash.Add(layer.Offset);
            hash.Add(layer.Scale);
            hash.Add(layer.DirOffset);
            hash.Add(layer.Rotation.Theta);
            foreach (var paint in want.Paints)
                hash.Add(paint);
        }

        var signature = hash.ToHashCode();
        overlay ??= AddComp<StainOverlayComponent>(ent);
        if (overlay.Signature == signature && overlay.Keys.Count > 0 && Present(ent, overlay))
            return;

        Clear(ent, overlay);
        overlay.Signature = signature;

        var number = 0;
        foreach (var want in wanted)
            AddOverlay(ent, overlay, want, number++);
    }

    private bool Present(Entity<SpriteComponent> ent, StainOverlayComponent overlay)
    {
        return overlay.Keys.All(key => _sprite.LayerMapTryGet(ent.AsNullable(), key, out _, false));
    }

    private void Clear(Entity<SpriteComponent> ent, StainOverlayComponent overlay)
    {
        foreach (var key in overlay.Keys)
            _sprite.RemoveLayer(ent.AsNullable(), key, false);
        overlay.Keys.Clear();

        foreach (var shader in overlay.Shaders)
            shader.Dispose();
        overlay.Shaders.Clear();
    }

    private void AddOverlay(Entity<SpriteComponent> ent, StainOverlayComponent overlay, Wanted want, int number)
    {
        var source = want.Layer;
        if (source.ActualRsi is not { } rsi)
            return;

        // The index is looked up on every insertion, earlier overlays shift it.
        var index = 0;
        foreach (var layer in ent.Comp.AllLayers)
        {
            if (ReferenceEquals(layer, source))
                break;
            index++;
        }

        index++;
        var key = $"{Prefix}{number}";
        var copy = _sprite.AddBlankLayer(ent, index);
        _sprite.LayerMapSet(ent.AsNullable(), key, index);
        overlay.Keys.Add(key);

        _sprite.LayerSetRsi(copy, rsi, source.State);
        _sprite.LayerSetOffset(copy, source.Offset);
        _sprite.LayerSetScale(copy, source.Scale);
        _sprite.LayerSetRotation(copy, source.Rotation);
        _sprite.LayerSetDirOffset(copy, source.DirOffset);
        _sprite.LayerSetAnimationTime(copy, source.AnimationTime);

        var shader = _proto.Index(want.Displacement == null ? Plain : Displaced).Instance().Duplicate();
        if (want.Displacement != null
            && _displacement.TryAddDisplacement(want.Displacement, ent, index, key, out var mapKey))
        {
            overlay.Keys.Add(mapKey);
        }

        for (var i = 0; i < 3; i++)
        {
            var paint = i < want.Paints.Count ? want.Paints[i] : default;
            shader.SetParameter($"color{i}", paint.Color);
            shader.SetParameter($"shape{i}", new Vector3(paint.Cover, paint.Low, paint.High));
        }

        shader.SetParameter("seed", (float) want.Seed);
        shader.SetParameter("texSize", new Vector2(rsi.Size.X, rsi.Size.Y));
        ent.Comp.LayerSetShader((object) key, shader);
        overlay.Shaders.Add(shader);
    }

    private List<Wanted> Collect(Entity<SpriteComponent> ent, StainOverlayComponent? overlay)
    {
        var result = new List<Wanted>();
        var own = new HashSet<object>();
        if (overlay != null)
        {
            foreach (var key in overlay.Keys)
            {
                if (_sprite.LayerMapTryGet(ent.AsNullable(), key, out var i, false))
                    own.Add(ent.Comp[i]);
            }
        }

        var taken = new HashSet<object>(own);

        void Want(int index, StainableComponent stain, StainZone? zone, bool worn, DisplacementData? displacement = null)
        {
            if (ent.Comp[index] is not SpriteComponent.Layer layer || !taken.Add(layer))
                return;

            if (!layer.Visible || !layer.State.IsValid || layer.CopyToShaderParameters != null)
                return;

            var paints = GetPaints(stain, zone, worn);
            if (paints.Count > 0)
                result.Add(new Wanted(layer, paints, stain.Seed + (int) (zone ?? 0), displacement));
        }

        if (!HasComp<StainTargetComponent>(ent))
        {
            if (TryComp<StainableComponent>(ent, out var stain))
            {
                for (var i = 0; i < ent.Comp.AllLayers.Count(); i++)
                    Want(i, stain, null, false);
            }

            return result;
        }

        // Equipped clothing.
        if (TryComp<InventorySlotsComponent>(ent, out var slots) && TryComp<InventoryComponent>(ent, out var inventory))
        {
            var humanoid = CompOrNull<HumanoidAppearanceComponent>(ent);
            foreach (var (slot, keys) in slots.VisualLayerKeys)
            {
                var hasItem = _inventory.TryGetSlotEntity(ent, slot, out var item);
                var displacements = humanoid?.Sex switch
                {
                    Sex.Male when inventory.MaleDisplacements.Count > 0 => inventory.MaleDisplacements,
                    Sex.Female when inventory.FemaleDisplacements.Count > 0 => inventory.FemaleDisplacements,
                    _ => inventory.Displacements,
                };

                foreach (var key in keys)
                {
                    if (!_sprite.LayerMapTryGet(ent.AsNullable(), key, out var i, false))
                        continue;

                    if (hasItem && TryComp<StainableComponent>(item, out var stain))
                    {
                        var data = displacements.GetValueOrDefault(slot);
                        // Species-specific sprites are already shaped and are not displaced.
                        if (inventory.SpeciesId != null && ent.Comp[i] is SpriteComponent.Layer l
                            && l.State.Name?.EndsWith(inventory.SpeciesId) == true)
                            data = null;

                        Want(i, stain, null, true, data);
                    }

                    // Clothing layers never get the body's own stains.
                    taken.Add(ent.Comp[i]);
                }
            }
        }

        // Items in hands.
        if (TryComp<HandsComponent>(ent, out var hands))
        {
            var revealedLayers = hands.RevealedLayers;
            foreach (var (id, hand) in hands.Hands)
            {
                if (!revealedLayers.TryGetValue(hand.Location, out var keys))
                    continue;

                StainableComponent? stain = null;
                if (_hands.TryGetHeldItem((ent.Owner, hands), id, out var held))
                    TryComp(held, out stain);

                foreach (var key in keys)
                {
                    if (!_sprite.LayerMapTryGet(ent.AsNullable(), key, out var i, false))
                        continue;

                    if (stain != null)
                        Want(i, stain, null, false);
                    taken.Add(ent.Comp[i]);
                }
            }
        }

        // Bare body.
        if (!TryComp<StainableComponent>(ent, out var skin) || skin.Stains.Count == 0)
            return result;

        if (HasComp<HumanoidAppearanceComponent>(ent))
        {
            foreach (var (visual, zone) in BodyLayers)
            {
                if (_sprite.LayerMapTryGet(ent.AsNullable(), (Enum) visual, out var i, false))
                    Want(i, skin, zone, false);
            }
        }
        else
        {
            // Animals and robots have no body zones: the whole sprite gets dirty.
            for (var i = 0; i < ent.Comp.AllLayers.Count(); i++)
                Want(i, skin, null, false);
        }

        return result;
    }

    private List<Paint> GetPaints(StainableComponent stain, StainZone? zone, bool worn)
    {
        var paints = new List<Paint>();
        foreach (var entry in stain.Stains
                     .Where(s => zone == null || s.Zone == zone || s.Zone == StainZone.Surface)
                     .OrderByDescending(s => s.Amount)
                     .Take(3))
        {
            var dried = _timing.CurTime >= entry.DriesAt;
            var shade = dried ? 0.55f : 1f;
            var color = new Color(entry.Color.R * shade, entry.Color.G * shade, entry.Color.B * shade,
                dried ? 0.82f : 0.93f);

            // On a worn item the stain stays at the height where it landed (0 = feet, 1 = top of the head).
            var (low, high) = !worn ? (0f, 1f) : entry.Zone switch
            {
                StainZone.Head => (0.62f, 1f),
                StainZone.Torso => (0.3f, 0.7f),
                StainZone.Hands => (0.25f, 0.55f),
                StainZone.Legs => (0.08f, 0.45f),
                StainZone.Feet => (0f, 0.25f),
                _ => (0f, 1f),
            };

            // Quantized so that sprites are rebuilt only on visible changes.
            var cover = MathF.Ceiling(Math.Clamp(entry.Amount / StainableComponent.Capacity, 0f, 1f) * 12f) / 12f;
            paints.Add(new Paint(color, cover, low, high));
        }

        return paints;
    }
}
