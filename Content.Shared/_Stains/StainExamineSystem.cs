using System.Linq;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Examine;
using Content.Shared.Inventory;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Shared._Stains;

public sealed partial class StainExamineSystem : EntitySystem
{
    [Dependency] IGameTiming _timing = default!;
    [Dependency] IPrototypeManager _proto = default!;
    [Dependency] InventorySystem _inventory = default!;

    /// <summary>Slots covering a zone, ordered from the outermost to the innermost.</summary>
    public static readonly Dictionary<StainZone, string[]> Coverage = new()
    {
        { StainZone.Head, new[] { "head", "mask", "eyes" } },
        { StainZone.Torso, new[] { "outerClothing", "jumpsuit" } },
        { StainZone.Hands, new[] { "gloves" } },
        { StainZone.Legs, new[] { "outerClothing", "jumpsuit" } },
        { StainZone.Feet, new[] { "shoes" } },
    };

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<StainableComponent, ExaminedEvent>(OnExamined);
    }

    private void OnExamined(Entity<StainableComponent> ent, ref ExaminedEvent args)
    {
        using (args.PushGroup(nameof(StainExamineSystem)))
        {
            if (!HasComp<StainTargetComponent>(ent))
            {
                foreach (var entry in ent.Comp.Stains)
                    Push(args, "stain-examine-item", entry);
                return;
            }

            // For a person only what is actually visible: the outermost layer of every zone.
            foreach (var (zone, slots) in Coverage)
            {
                var surface = ent.Owner;
                foreach (var slot in slots)
                {
                    if (!_inventory.TryGetSlotEntity(ent, slot, out var item))
                        continue;
                    surface = item.Value;
                    break;
                }

                if (!TryComp<StainableComponent>(surface, out var stain))
                    continue;

                foreach (var entry in stain.Stains.Where(e => e.Zone == zone || e.Zone == StainZone.Surface))
                    Push(args, "stain-examine-body", entry with { Zone = zone });
            }
        }
    }

    private void Push(ExaminedEvent args, string message, StainEntry entry)
    {
        if (!_proto.TryIndex<ReagentPrototype>(entry.Reagent, out var reagent))
            return;

        var level = entry.Amount switch { < 2f => "specks", < 5f => "stains", < 8f => "heavy", _ => "soaked" };
        args.PushMarkup(Loc.GetString(message,
            ("zone", Loc.GetString($"stain-zone-{entry.Zone.ToString().ToLowerInvariant()}")),
            ("level", Loc.GetString($"stain-level-{level}")),
            ("color", entry.Color.ToHex()),
            ("reagent", reagent.LocalizedName),
            ("state", Loc.GetString(_timing.CurTime >= entry.DriesAt ? "stain-dried" : "stain-fresh"))));
    }
}
