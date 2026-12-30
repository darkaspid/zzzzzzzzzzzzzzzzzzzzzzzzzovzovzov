using System.Linq;
using Content.Shared._Funkystation.WallStains;
using Content.Shared._Stains;
using Content.Shared.Body.Components;
using Content.Shared.Chemistry;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Damage.Systems;
using Content.Shared.Fluids;
using Content.Shared.Fluids.Components;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Item;
using Content.Shared.Popups;
using Content.Shared.Standing;
using Content.Shared.SubFloor;
using Robust.Server.GameObjects;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Stains;

/// <summary>Decides who gets dirty, with what and where — mobs, clothes, items, structures and furniture.</summary>
public sealed partial class StainSystem : EntitySystem
{
    [Dependency] IGameTiming _timing = default!;
    [Dependency] IPrototypeManager _proto = default!;
    [Dependency] IRobustRandom _random = default!;
    [Dependency] EntityLookupSystem _lookup = default!;
    [Dependency] InventorySystem _inventory = default!;
    [Dependency] SharedContainerSystem _containers = default!;
    [Dependency] SharedHandsSystem _hands = default!;
    [Dependency] SharedMapSystem _map = default!;
    [Dependency] SharedPopupSystem _popup = default!;
    [Dependency] SharedPuddleSystem _puddle = default!;
    [Dependency] SharedSolutionContainerSystem _solutions = default!;
    [Dependency] StandingStateSystem _standing = default!;
    [Dependency] TransformSystem _transform = default!;

    private const float Interval = 0.5f;
    private static readonly TimeSpan DryTime = TimeSpan.FromMinutes(5);

    /// <summary>Max blood/dirt amount allowed on static structures/furniture so they look splattered, not dipped in paint.</summary>
    private const float StructureCap = 5.5f;

    private static readonly StainZone[] BodyZones =
        { StainZone.Head, StainZone.Torso, StainZone.Hands, StainZone.Legs, StainZone.Feet };

    /// <summary>Reagents that remove stains, with their strength.</summary>
    private static readonly Dictionary<string, float> Cleaners = new()
    {
        { "Water", 1f }, { "HolyWater", 1f }, { "SoapReagent", 3f }, { "SpaceCleaner", 4f },
    };

    private static readonly HashSet<string> Invisible = new() { "Oxygen", "Nitrogen", "CarbonDioxide", "Ice" };

    private float _accumulator;
    private int _tick;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<StainSplashEvent>(OnSplash);
        SubscribeLocalEvent<SplashOnWallEvent>(OnBurst);
        SubscribeLocalEvent<StainTargetComponent, DamageChangedEvent>(OnDamaged);
    }

    #region Public API

    /// <summary>True if a non-mob entity is a solid surface/item/furniture that should visually accumulate stains.</summary>
    public bool CanStainSurface(EntityUid uid)
    {
        if (TerminatingOrDeleted(uid)
            || HasComp<StainTargetComponent>(uid)
            || HasComp<PuddleComponent>(uid)
            || HasComp<SubFloorHideComponent>(uid)
            || _containers.IsEntityInContainer(uid))
            return false;

        if (HasComp<ItemComponent>(uid))
            return true;

        // Walls, doors, tables, chairs, lockers, crates, consoles, machines, etc.
        // Excludes cables, pipes, decals, lights, smoke, ghosts and other non-colliding overlays.
        return TryComp<PhysicsComponent>(uid, out var physics) && physics.CanCollide;
    }

    /// <summary>Applies patchy reagent stains to nearby structures, furniture, walls and items around a point.</summary>
    public void StainNearbySurfaces(EntityCoordinates coords, string reagent, float amount, float radius)
    {
        if (amount <= 0.1f || radius <= 0.05f)
            return;

        var origin = _transform.ToMapCoordinates(coords);
        foreach (var ent in _lookup.GetEntitiesInRange(coords, radius))
        {
            if (!CanStainSurface(ent))
                continue;

            var pos = _transform.GetMapCoordinates(ent);
            if (pos.MapId != origin.MapId)
                continue;

            var dist = (pos.Position - origin.Position).Length();
            var falloff = Math.Clamp(1f - dist / (radius + 0.35f), 0.15f, 1f);
            var isItem = HasComp<ItemComponent>(ent);
            var scaled = amount * falloff * (isItem ? 0.8f : 0.45f) * _random.NextFloat(0.6f, 1.15f);
            Apply(ent, StainZone.Surface, reagent, scaled);
        }
    }

    /// <summary>Puts a reagent on one zone of one surface. Returns how much actually stuck.</summary>
    public float Apply(EntityUid uid, StainZone zone, string reagent, float amount)
    {
        if (amount <= 0.05f || !_proto.TryIndex<ReagentPrototype>(reagent, out var proto))
            return 0f;

        if (!TryComp<StainableComponent>(uid, out var comp))
        {
            comp = AddComp<StainableComponent>(uid);
            comp.Seed = _random.Next(1, 997);
        }

        // Non-item static structures cap lower so they show crisp splatters rather than solid red paint.
        var isStructure = !HasComp<StainTargetComponent>(uid) && !HasComp<ItemComponent>(uid);
        var cap = isStructure ? StructureCap : StainableComponent.Capacity;

        var used = comp.Stains.Where(s => s.Zone == zone).Sum(s => s.Amount);
        var add = MathF.Min(amount, cap);

        // A fresh layer covers the old one when there is no free space left.
        var overflow = used + add - cap;
        if (overflow > 0f)
        {
            for (var i = comp.Stains.Count - 1; i >= 0 && overflow > 0f; i--)
            {
                var old = comp.Stains[i];
                if (old.Zone != zone || old.Reagent == reagent)
                    continue;

                var cut = MathF.Min(old.Amount, overflow);
                old.Amount -= cut;
                overflow -= cut;
                if (old.Amount <= 0.05f)
                    comp.Stains.RemoveAt(i);
                else
                    comp.Stains[i] = old;
            }

            add -= MathF.Max(overflow, 0f);
        }

        if (add <= 0.05f)
            return 0f;

        var index = comp.Stains.FindIndex(s => s.Zone == zone && s.Reagent == reagent);
        var entry = index >= 0
            ? comp.Stains[index]
            : new StainEntry { Zone = zone, Reagent = reagent, Color = proto.SubstanceColor };
        entry.Amount += add;
        entry.DriesAt = _timing.CurTime + DryTime;

        if (index >= 0)
            comp.Stains[index] = entry;
        else
            comp.Stains.Add(entry);

        Dirty(uid, comp);
        return add;
    }

    /// <summary>Removes dirt. Dried stains are much more stubborn.</summary>
    public void Wash(EntityUid uid, float power, StainZone? zone = null)
    {
        if (!TryComp<StainableComponent>(uid, out var comp) || comp.Stains.Count == 0)
            return;

        for (var i = comp.Stains.Count - 1; i >= 0; i--)
        {
            var entry = comp.Stains[i];
            if (zone != null && entry.Zone != zone && entry.Zone != StainZone.Surface)
                continue;

            entry.Amount -= _timing.CurTime >= entry.DriesAt ? power * 0.4f : power;
            if (entry.Amount <= 0.15f)
                comp.Stains.RemoveAt(i);
            else
                comp.Stains[i] = entry;
        }

        Dirty(uid, comp);
    }

    /// <summary>Hits a zone of a mob from outside: clothes soak it first, the rest reaches the skin.</summary>
    public void Cover(EntityUid mob, StainZone zone, string reagent, float amount)
    {
        // Makes sure the mob itself can be examined even if only its clothes are dirty.
        if (!HasComp<StainableComponent>(mob))
            AddComp<StainableComponent>(mob).Seed = _random.Next(1, 997);

        foreach (var slot in StainExamineSystem.Coverage[zone])
        {
            if (amount < 0.2f)
                return;

            if (!_inventory.TryGetSlotEntity(mob, slot, out var item))
                continue;

            var stuck = Apply(item.Value, zone, reagent, amount * 0.8f);
            amount = (amount - stuck) * 0.7f + stuck * 0.15f;
        }

        Apply(mob, zone, reagent, amount);
    }

    /// <summary>The surface that is visible on a zone: outermost clothing or bare skin.</summary>
    public EntityUid Outermost(EntityUid mob, StainZone zone)
    {
        foreach (var slot in StainExamineSystem.Coverage[zone])
        {
            if (_inventory.TryGetSlotEntity(mob, slot, out var item))
                return item.Value;
        }

        return mob;
    }

    private static string? PrimaryReagent(BloodstreamComponent blood)
    {
        // Plain enumeration: the component only grants read access to other systems.
        string? best = null;
        var most = 0f;
        foreach (var quantity in blood.BloodReferenceSolution.Contents)
        {
            if (quantity.Quantity.Float() <= most)
                continue;

            most = quantity.Quantity.Float();
            best = quantity.Reagent.Prototype;
        }

        return best;
    }

    /// <summary>Cleaning strength and dirt of a solution.</summary>
    private (float Clean, List<(string Reagent, float Quantity)> Dirt) Analyze(Solution solution)
    {
        var clean = 0f;
        var dirt = new List<(string, float)>();
        foreach (var (id, quantity) in solution.Contents)
        {
            if (Cleaners.TryGetValue(id.Prototype, out var strength))
                clean += strength * quantity.Float();
            else if (!Invisible.Contains(id.Prototype))
                dirt.Add((id.Prototype, quantity.Float()));
        }

        return (clean, dirt.OrderByDescending(d => d.Item2).Take(2).ToList());
    }

    /// <summary>Applies a whole solution to chosen zones of a mob, or to the surface of an item/structure/furniture.</summary>
    private void Expose(EntityUid target, Solution solution, float scale, params StainZone[] zones)
    {
        var (clean, dirt) = Analyze(solution);
        var total = dirt.Sum(d => d.Quantity);
        var isMob = HasComp<StainTargetComponent>(target);

        // Mostly water or cleaner: it rinses instead of staining.
        if (clean > total)
        {
            var power = MathF.Min(clean * scale * 0.3f, 4f);
            if (!isMob)
                Wash(target, power);
            else
            {
                foreach (var zone in zones)
                {
                    Wash(Outermost(target, zone), power, zone);
                    Wash(target, power * 0.3f, zone);
                }
            }

            return;
        }

        foreach (var (reagent, quantity) in dirt)
        {
            var amount = MathF.Min(quantity * scale, StainableComponent.Capacity);
            if (!isMob)
            {
                Apply(target, StainZone.Surface, reagent, amount);
                continue;
            }

            foreach (var zone in zones)
                Cover(target, zone, reagent, amount * _random.NextFloat(0.6f, 1.2f));
        }
    }

    #endregion

    #region Events

    private void OnSplash(ref StainSplashEvent args)
    {
        if (args.Method != ReactionMethod.Touch
            || !HasComp<StainTargetComponent>(args.Target) && !CanStainSurface(args.Target))
            return;

        Expose(args.Target, args.Solution, 0.7f, BodyZones);

        if (HasComp<StainTargetComponent>(args.Target))
        {
            foreach (var held in _hands.EnumerateHeld(args.Target))
                Expose(held, args.Solution, 0.25f);
        }
    }

    /// <summary>Vomiting, wall splashes and bodies bursting: mobs AND nearby structures/furniture get splattered.</summary>
    private void OnBurst(ref SplashOnWallEvent args)
    {
        var origin = _transform.ToMapCoordinates(args.Coordinates);

        foreach (var ent in _lookup.GetEntitiesInRange(args.Coordinates, 1.6f))
        {
            if (HasComp<StainTargetComponent>(ent))
            {
                var distance = (_transform.GetMapCoordinates(ent).Position - origin.Position).Length();
                if (distance < 0.2f) // the source itself: down the front
                    Expose(ent, args.Solution, 0.3f, StainZone.Torso, StainZone.Feet);
                else
                    Expose(ent, args.Solution, 0.25f / MathF.Max(distance, 0.3f), StainZone.Torso, StainZone.Legs, StainZone.Feet);
            }
            else if (CanStainSurface(ent))
            {
                var distance = (_transform.GetMapCoordinates(ent).Position - origin.Position).Length();
                var scale = distance < 0.6f ? 0.28f : 0.16f / MathF.Max(distance, 0.4f);
                Expose(ent, args.Solution, scale);
            }
        }
    }

    private void OnDamaged(Entity<StainTargetComponent> ent, ref DamageChangedEvent args)
    {
        if (!args.DamageIncreased || args.DamageDelta is not { } delta
            || !TryComp<BloodstreamComponent>(ent, out var blood)
            || PrimaryReagent(blood) is not { } reagent)
            return;

        var force = 0f;
        foreach (var (type, value) in delta.DamageDict)
        {
            force += type switch
            {
                "Slash" => value.Float(),
                "Piercing" => value.Float() * 0.8f,
                "Blunt" => value.Float() * 0.35f,
                _ => 0f,
            };
        }

        // Scratches and slow damage ticks do not spray anything.
        if (force < 3f)
            return;

        var amount = MathF.Min(force * 0.25f, 7f);
        Cover(ent, _random.Pick(BodyZones), reagent, amount);
        Cover(ent, StainZone.Torso, reagent, amount * 0.5f);

        // Strong hits also lightly splatter adjacent furniture/walls/tables.
        if (force >= 10f)
            StainNearbySurfaces(Transform(ent).Coordinates, reagent, amount * 0.3f, 1.2f);

        if (args.Origin is not { } attacker || attacker == ent.Owner || !HasComp<StainTargetComponent>(attacker))
            return;

        // Only close combat splatters the attacker and the weapon.
        var from = _transform.GetMapCoordinates(attacker);
        var to = _transform.GetMapCoordinates(ent);
        if (from.MapId != to.MapId || (from.Position - to.Position).Length() > 1.8f)
            return;

        Cover(attacker, StainZone.Hands, reagent, amount * 0.5f);
        Cover(attacker, StainZone.Torso, reagent, amount * 0.35f);
        if (_random.Prob(0.25f))
            Cover(attacker, StainZone.Head, reagent, amount * 0.3f);

        foreach (var held in _hands.EnumerateHeld(attacker))
            Apply(held, StainZone.Surface, reagent, amount * 0.6f);
    }

    #endregion

    #region Continuous contact

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        _accumulator += frameTime;
        if (_accumulator < Interval)
            return;
        _accumulator -= Interval;

        // Collected first: staining adds components, which must not happen during enumeration.
        var mobs = new List<Entity<StainTargetComponent>>();
        var query = EntityQueryEnumerator<StainTargetComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var target, out _))
            mobs.Add((uid, target));

        foreach (var mob in mobs)
        {
            if (TerminatingOrDeleted(mob) || _containers.IsEntityInContainer(mob))
                continue;

            var position = _transform.GetMapCoordinates(mob);
            var moved = position.MapId == mob.Comp.LastPosition.MapId
                ? (position.Position - mob.Comp.LastPosition.Position).Length()
                : 0f;
            mob.Comp.LastPosition = position;

            PuddleContact(mob, moved);
            Bleeding(mob);
            HandContact(mob);
            Rubbing(mob);
        }

        if (++_tick % 4 == 0)
            ItemsInPuddles();
    }

    private bool TryGetPuddle(EntityUid uid, out Entity<SolutionComponent> soln, out Solution solution)
    {
        var xform = Transform(uid);
        if (xform.GridUid is { } gridUid && TryComp<MapGridComponent>(gridUid, out var grid))
        {
            var tile = _map.TileIndicesFor(gridUid, grid, xform.Coordinates);
            var anchored = _map.GetAnchoredEntitiesEnumerator(gridUid, grid, tile);
            while (anchored.MoveNext(out var other))
            {
                if (TryComp<PuddleComponent>(other, out var puddle)
                    && _solutions.TryGetSolution(other.Value, puddle.SolutionName, out var found, out var contents)
                    && contents.Volume > 0)
                {
                    soln = found.Value;
                    solution = contents;
                    return true;
                }
            }
        }

        soln = default;
        solution = default!;
        return false;
    }

    private void PuddleContact(Entity<StainTargetComponent> mob, float moved)
    {
        if (!TryGetPuddle(mob, out var soln, out var solution))
            return;

        var down = _standing.IsDown(mob.Owner);
        StainZone[] zones;
        float scale;

        if (down)
        {
            // Lying or crawling: the whole body soaks, crawling smears more.
            zones = BodyZones;
            scale = moved > 0.1f ? 0.2f : 0.1f;
        }
        else if (moved > 1.8f) // running splashes up to the knees
        {
            zones = new[] { StainZone.Feet, StainZone.Legs };
            scale = 0.25f;
        }
        else
        {
            zones = new[] { StainZone.Feet };
            scale = moved > 0.1f ? 0.15f : 0.03f;
        }

        var (clean, dirt) = Analyze(solution);
        var volume = solution.Volume.Float();
        var (cleanDominant, amount) = (clean > dirt.Sum(d => d.Quantity), MathF.Min(volume, 20f) * scale);
        Expose(mob, solution, amount / MathF.Max(volume, 1f), zones);

        // What stuck to the body is gone from the floor.
        if (!cleanDominant)
            _solutions.SplitSolution(soln, MathF.Min(volume, down ? 0.4f : 0.1f));

        if (cleanDominant || !down || _timing.CurTime < mob.Comp.NextPopup)
            return;

        mob.Comp.NextPopup = _timing.CurTime + TimeSpan.FromSeconds(10);
        _popup.PopupEntity(Loc.GetString("stain-popup-soaking"), mob, mob, PopupType.SmallCaution);
    }

    private void Bleeding(Entity<StainTargetComponent> mob)
    {
        if (!TryComp<BloodstreamComponent>(mob, out var blood) || blood.BleedAmount <= 0f
            || PrimaryReagent(blood) is not { } reagent)
            return;

        var amount = MathF.Min(blood.BleedAmount * 0.12f, 1.2f);

        // The wound stays in one place: mostly the torso, running down to the legs.
        Cover(mob, StainZone.Torso, reagent, amount);
        if (blood.BleedAmount > 3f)
            Cover(mob, StainZone.Legs, reagent, amount * 0.5f);
        if (_random.Prob(0.2f))
            Cover(mob, StainZone.Hands, reagent, amount); // clutching the wound

        // Arterial spurts reach the people and furniture next to the victim.
        if (blood.BleedAmount < 6f || !_random.Prob(0.3f))
            return;

        foreach (var other in _lookup.GetEntitiesInRange(Transform(mob).Coordinates, 1.3f))
        {
            if (other == mob.Owner)
                continue;

            if (HasComp<StainTargetComponent>(other))
                Cover(other, _random.Pick(BodyZones), reagent, amount * 2f);
            else if (CanStainSurface(other))
                Apply(other, StainZone.Surface, reagent, amount * 0.7f);
        }
    }

    /// <summary>Moves part of the fresh dirt from one surface to another.</summary>
    private void Smear(EntityUid from, StainZone fromZone, EntityUid to, StainZone toZone, float share)
    {
        if (from == to || !TryComp<StainableComponent>(from, out var comp))
            return;

        for (var i = comp.Stains.Count - 1; i >= 0; i--)
        {
            var entry = comp.Stains[i];
            if (entry.Zone != fromZone && entry.Zone != StainZone.Surface
                || entry.Amount < 2f
                || _timing.CurTime >= entry.DriesAt)
                continue;

            // Contact never makes the receiver dirtier than the source.
            var there = TryComp<StainableComponent>(to, out var dest)
                ? dest.Stains.Where(s => s.Zone == toZone && s.Reagent == entry.Reagent).Sum(s => s.Amount)
                : 0f;
            var amount = (entry.Amount - there) * share;
            if (amount <= 0.1f)
                continue;

            var moved = Apply(to, toZone, entry.Reagent, amount);
            if (moved <= 0f)
                continue;

            entry.Amount -= moved * 0.5f;
            comp.Stains[i] = entry;
            Dirty(from, comp);
        }
    }

    private void HandContact(Entity<StainTargetComponent> mob)
    {
        var hands = Outermost(mob, StainZone.Hands);
        foreach (var held in _hands.EnumerateHeld(mob.Owner))
        {
            Smear(hands, StainZone.Hands, held, StainZone.Surface, 0.1f);
            Smear(held, StainZone.Surface, hands, StainZone.Hands, 0.1f);
        }

        // Dirty skin marks freshly put on clothes, and soaked clothes mark the skin.
        foreach (var zone in BodyZones)
        {
            var outer = Outermost(mob, zone);
            if (outer == mob.Owner)
                continue;

            Smear(mob, zone, outer, zone, 0.04f);
            Smear(outer, zone, mob, zone, 0.02f);
        }

        Drip(mob);
    }

    /// <summary>Soaked clothes drip onto the floor.</summary>
    private void Drip(Entity<StainTargetComponent> mob)
    {
        if (_timing.CurTime < mob.Comp.NextDrip)
            return;
        mob.Comp.NextDrip = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(4f, 8f));

        var surface = Outermost(mob, StainZone.Torso);
        if (!TryComp<StainableComponent>(surface, out var comp))
            return;

        var index = comp.Stains.FindIndex(s => s.Amount > 8f && _timing.CurTime < s.DriesAt);
        if (index < 0)
            return;

        var entry = comp.Stains[index];
        entry.Amount -= 0.6f;
        comp.Stains[index] = entry;
        Dirty(surface, comp);
        _puddle.TrySpillAt(Transform(mob).Coordinates, new Solution(entry.Reagent, 0.3f), out _, false);
    }

    /// <summary>Passing by closely, hugging, dragging: fresh dirt rubs off.</summary>
    private void Rubbing(Entity<StainTargetComponent> mob)
    {
        foreach (var other in _lookup.GetEntitiesInRange<StainTargetComponent>(Transform(mob).Coordinates, 0.7f))
        {
            if (other.Owner == mob.Owner || _containers.IsEntityInContainer(other))
                continue;

            foreach (var zone in new[] { StainZone.Torso, StainZone.Hands, StainZone.Legs })
            {
                if (_random.Prob(0.5f))
                    Smear(Outermost(mob, zone), zone, Outermost(other, zone), zone, 0.12f);
            }
        }
    }

    private void ItemsInPuddles()
    {
        var puddles = new List<(EntityUid, string)>();
        var query = EntityQueryEnumerator<PuddleComponent>();
        while (query.MoveNext(out var uid, out var puddle))
            puddles.Add((uid, puddle.SolutionName));

        foreach (var (uid, name) in puddles)
        {
            if (!_solutions.TryGetSolution(uid, name, out _, out var solution) || solution.Volume <= 0)
                continue;

            foreach (var ent in _lookup.GetEntitiesInRange(Transform(uid).Coordinates, 0.5f))
            {
                if (CanStainSurface(ent))
                    Expose(ent, solution, MathF.Min(1.1f / MathF.Max(solution.Volume.Float(), 1f), 0.55f));
            }
        }
    }

    #endregion
}