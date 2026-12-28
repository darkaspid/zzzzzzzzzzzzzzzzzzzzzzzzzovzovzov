// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Materials;
using Content.Server.Popups;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.DoAfter;
using Content.Shared.Interaction;
using Content.Shared.Power.Generator;
using Content.Shared.Verbs;

namespace Content.Server.Power.Generator;

public sealed partial class BiomassGeneratorSystem : EntitySystem
{
    [Dependency] MaterialStorageSystem _material = default!;
    [Dependency] SharedSolutionContainerSystem _solution = default!;
    [Dependency] SharedDoAfterSystem _doAfter = default!;
    [Dependency] PopupSystem _popup = default!;

    private const string RiceReagent = "Rice";
    private const string RiceProto = "RiceBushel";
    private const float Ambient = 20f;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<BiomassFuelGeneratorAdapterComponent, InteractUsingEvent>(OnInteractUsing);
        SubscribeLocalEvent<BiomassFuelGeneratorAdapterComponent, GeneratorGetFuelEvent>(OnGetFuel);
        SubscribeLocalEvent<BiomassFuelGeneratorAdapterComponent, GeneratorUseFuel>(OnUseFuel);
        SubscribeLocalEvent<BiomassFuelGeneratorAdapterComponent, GeneratorGetCloggedEvent>(OnGetClogged);
        SubscribeLocalEvent<BiomassFuelGeneratorAdapterComponent, GeneratorEmpty>(OnEmpty);
        SubscribeLocalEvent<BiomassFuelGeneratorAdapterComponent, GeneratorModifyOutputEvent>(OnModifyOutput);
        SubscribeLocalEvent<BiomassFuelGeneratorAdapterComponent, GeneratorStartChanceEvent>(OnStartChance);
        SubscribeLocalEvent<BiomassFuelGeneratorAdapterComponent, PortableGeneratorCleanAshMessage>(OnCleanMessage);
        SubscribeLocalEvent<BiomassFuelGeneratorAdapterComponent, GeneratorCleanAshDoAfterEvent>(OnCleaned);
        SubscribeLocalEvent<BiomassFuelGeneratorAdapterComponent, GetVerbsEvent<AlternativeVerb>>(OnVerbs);
    }

    public int Planks(EntityUid uid, BiomassFuelGeneratorAdapterComponent comp)
        => _material.GetMaterialAmount(uid, comp.WoodMaterial) / comp.UnitsPerPlank;

    private void OnInteractUsing(Entity<BiomassFuelGeneratorAdapterComponent> ent, ref InteractUsingEvent args)
    {
        if (args.Handled
            || EntityManager.IsQueuedForDeletion(args.Used)
            || !_solution.TryGetSolution(args.Used, "food", out _, out var food))
            return;

        var rice = food.GetTotalPrototypeQuantity(RiceReagent).Float() * ent.Comp.FuelPerRiceReagent;
        if (rice <= 0)
            return;

        args.Handled = true;
        if (ent.Comp.Rice + rice > ent.Comp.MaxRice + 0.001f)
        {
            _popup.PopupEntity(Loc.GetString("rice-generator-hopper-full"), ent, args.User);
            return;
        }

        ent.Comp.Rice += rice;
        QueueDel(args.Used);
        _popup.PopupEntity(Loc.GetString("rice-generator-rice-added"), ent, args.User);
    }

    private void OnGetFuel(Entity<BiomassFuelGeneratorAdapterComponent> ent, ref GeneratorGetFuelEvent args)
        => args.Fuel = Planks(ent, ent.Comp) + ent.Comp.WoodBuffer + ent.Comp.Rice;

    private void OnUseFuel(Entity<BiomassFuelGeneratorAdapterComponent> ent, ref GeneratorUseFuel args)
    {
        var comp = ent.Comp;
        var hasWood = comp.WoodBuffer > 0 || Planks(ent, comp) > 0;

        // Co-firing: 40% rice while both are loaded.
        var rice = Math.Min(comp.Rice, args.FuelUsed * (hasWood ? 0.4f : 1f));
        var wood = args.FuelUsed - rice;

        while (comp.WoodBuffer < wood
               && Planks(ent, comp) > 0
               && _material.TryChangeMaterialAmount(ent, comp.WoodMaterial, -comp.UnitsPerPlank))
        {
            comp.WoodBuffer += 1f;
        }

        wood = Math.Min(wood, comp.WoodBuffer);
        comp.WoodBuffer -= wood;
        // Out of wood: rice covers the rest.
        rice = Math.Min(comp.Rice, args.FuelUsed - wood);
        comp.Rice -= rice;

        comp.Ash = Math.Min(100f, comp.Ash + wood * comp.AshPerWood + rice * comp.AshPerRice);
    }

    private void OnGetClogged(Entity<BiomassFuelGeneratorAdapterComponent> ent, ref GeneratorGetCloggedEvent args)
        => args.Clogged |= ent.Comp.Ash >= 100f;

    private void OnEmpty(Entity<BiomassFuelGeneratorAdapterComponent> ent, ref GeneratorEmpty args)
    {
        _material.EjectAllMaterial(ent);

        var perBushel = ent.Comp.FuelPerRiceReagent * 10f;
        var bushels = (int) MathF.Floor(ent.Comp.Rice / perBushel + 0.001f);
        for (var i = 0; i < bushels; i++)
        {
            Spawn(RiceProto, Transform(ent).Coordinates);
        }
        ent.Comp.Rice = Math.Max(0, ent.Comp.Rice - bushels * perBushel);
    }

    private void OnModifyOutput(Entity<BiomassFuelGeneratorAdapterComponent> ent, ref GeneratorModifyOutputEvent args)
    {
        // A cold gasifier gives weak gas; a dirty grate chokes the draught.
        var heat = Math.Clamp((ent.Comp.Temperature - 150f) / 550f, 0.15f, 1f);
        var draught = 1f - Math.Max(0f, ent.Comp.Ash - 60f) / 100f;
        args.Power *= heat * draught;
    }

    private void OnStartChance(Entity<BiomassFuelGeneratorAdapterComponent> ent, ref GeneratorStartChanceEvent args)
        => args.Chance = ent.Comp.Temperature > 300f ? ent.Comp.HotStartChance : ent.Comp.ColdStartChance;

    private void OnVerbs(Entity<BiomassFuelGeneratorAdapterComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract || ent.Comp.Ash <= 0)
            return;

        var user = args.User;
        var on = Comp<FuelGeneratorComponent>(ent).On;
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("rice-generator-verb-clean"),
            Disabled = on,
            Message = on ? Loc.GetString("fuel-generator-verb-disable-on") : null,
            Act = () => TryClean(ent, user),
        });
    }

    private void OnCleanMessage(Entity<BiomassFuelGeneratorAdapterComponent> ent, ref PortableGeneratorCleanAshMessage args)
        => TryClean(ent, args.Actor);

    private void TryClean(Entity<BiomassFuelGeneratorAdapterComponent> ent, EntityUid user)
    {
        if (Comp<FuelGeneratorComponent>(ent).On || ent.Comp.Ash <= 0)
            return;

        _doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, user, ent.Comp.CleanTime,
            new GeneratorCleanAshDoAfterEvent(), ent, ent)
        {
            BreakOnDamage = true,
            BreakOnMove = true,
            NeedHand = true,
        });
    }

    private void OnCleaned(Entity<BiomassFuelGeneratorAdapterComponent> ent, ref GeneratorCleanAshDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled || Comp<FuelGeneratorComponent>(ent).On)
            return;

        args.Handled = true;
        if (ent.Comp.Ash >= 25f)
            Spawn("Ash", Transform(ent).Coordinates);
        ent.Comp.Ash = 0;
        _popup.PopupEntity(Loc.GetString("rice-generator-cleaned"), ent, args.User);
    }

    public override void Update(float frameTime)
    {
        var query = EntityQueryEnumerator<BiomassFuelGeneratorAdapterComponent, FuelGeneratorComponent>();
        while (query.MoveNext(out var uid, out var bio, out var gen))
        {
            var target = Ambient;
            if (gen.On)
            {
                var hasRice = bio.Rice > 0;
                var hasWood = bio.WoodBuffer > 0 || Planks(uid, bio) > 0;
                // Mix burns best, rice husk alone burns badly.
                target += 780f * (hasRice && hasWood ? 1f : hasWood ? 0.9f : 0.68f);
            }

            var tau = target > bio.Temperature ? bio.HeatTime : bio.CoolTime;
            bio.Temperature += (target - bio.Temperature) * (1f - MathF.Exp(-frameTime / tau));
        }
    }
}

[ByRefEvent]
public record struct GeneratorModifyOutputEvent(float Power);

[ByRefEvent]
public record struct GeneratorStartChanceEvent(float Chance);
