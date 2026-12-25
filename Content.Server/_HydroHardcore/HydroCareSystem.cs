using Content.Server.Atmos.EntitySystems;
using Content.Server.Botany;
using Content.Server.Botany.Components;
using Content.Server.Botany.Systems;
using Content.Shared._HydroHardcore;
using Content.Shared.Atmos;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Examine;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Popups;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._HydroHardcore;

public sealed partial class HydroCareSystem : EntitySystem
{
    [Dependency] private AtmosphereSystem _atmos = default!;
    [Dependency] private PlantHolderSystem _holder = default!;
    [Dependency] private SharedSolutionContainerSystem _solutions = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedPointLightSystem _lights = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private SharedTransformSystem _xform = default!;

    private static readonly TimeSpan PollDelay = TimeSpan.FromSeconds(0.5);
    private static readonly TimeSpan CycleDelay = TimeSpan.FromSeconds(15);

    /// <summary>Общий множитель расхода и урона. 0.5 - мягко, 2 - ад.</summary>
    private const float Difficulty = 1f;
    private const float MaxDamagePerCycle = 6f;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PlantHolderComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<HydroCareComponent, ExaminedEvent>(OnExamine);
        SubscribeLocalEvent<HydroCareComponent, InteractUsingEvent>(OnInteractUsing);
        SubscribeLocalEvent<HydroToolComponent, UseInHandEvent>(OnToolUseInHand);
    }

    private void OnMapInit(Entity<PlantHolderComponent> ent, ref MapInitEvent args)
    {
        var care = EnsureComp<HydroCareComponent>(ent);
        // Разносим лотки по времени, чтобы не считать все в один тик.
        care.NextCycle = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(5f, 20f));
    }

    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<HydroCareComponent, PlantHolderComponent>();
        while (query.MoveNext(out var uid, out var care, out var plant))
        {
            if (now < care.NextPoll)
                continue;
            care.NextPoll = now + PollDelay;

            AbsorbReagents((uid, care), plant);
            TrackPlanting(care, plant);
            GateHarvest((uid, care), plant);

            if (now < care.NextCycle)
                continue;
            care.NextCycle = now + CycleDelay;
            Cycle((uid, care), plant);
        }
    }

    #region Растение
    private void TrackPlanting(HydroCareComponent care, PlantHolderComponent plant)
    {
        var species = plant.Seed?.Name;
        if (species == care.PlantedSpecies)
            return;

        if (care.PlantedSpecies != null)
            care.PreviousSpecies = care.PlantedSpecies;
        care.PlantedSpecies = species;

        care.Stress = 0;
        care.Overgrowth = 0;
        care.Pollinated = false;
        care.Trellis = false;
        care.WasHarvestReady = false;
        care.Pest = HydroPest.None;
        care.PestSeverity = 0;

        // Корневая гниль остаётся в субстрате, листовые болезни уходят с растением.
        if (care.Disease != HydroDisease.RootRot)
        {
            care.Disease = HydroDisease.None;
            care.DiseaseLevel = 0;
        }

        // Монокультура утомляет почву.
        if (species != null)
            care.Fatigue = species == care.PreviousSpecies ? Math.Min(100, care.Fatigue + 35) : care.Fatigue * 0.4f;
    }

    /// <summary>Сбрасывает завязи, если растение не опылено или замучено.</summary>
    private void GateHarvest(Entity<HydroCareComponent> ent, PlantHolderComponent plant)
    {
        var (uid, care) = ent;
        if (plant.Seed == null || plant.Dead)
            return;

        if (!plant.Harvest)
        {
            if (care.WasHarvestReady)
                care.Pollinated = false; // собрали - следующее цветение заново
            care.WasHarvestReady = false;
            return;
        }

        if (care.WasHarvestReady)
            return;

        var profile = HydroProfiles.Get(plant.Seed.Name);
        string? fail = null;
        if (profile.Pollination && !care.Pollinated)
            fail = "hydro-popup-no-pollination";
        else if (_random.Prob(Math.Clamp((care.Stress - 35f) / 80f, 0f, 0.85f)))
            fail = "hydro-popup-fruit-drop";

        if (fail == null)
        {
            care.WasHarvestReady = true;
            return;
        }

        plant.Harvest = false;
        plant.LastProduce = plant.Age;
        care.Stress *= 0.7f;
        _popup.PopupEntity(Loc.GetString(fail), uid, PopupType.MediumCaution);
        _holder.UpdateSprite(uid, plant);
    }
    #endregion

    #region Цикл
    private void Cycle(Entity<HydroCareComponent> ent, PlantHolderComponent plant)
    {
        var (uid, care) = ent;
        var air = _atmos.GetContainingMixture(uid, true, true) ?? GasMixture.SpaceGas;

        // Влажность у листьев: тянется к значению, заданному поливом и температурой.
        var target = Math.Clamp(30f + plant.WaterLevel * 0.6f - Math.Max(0f, air.Temperature - 300f) * 1.5f, 5f, 98f);
        care.Humidity += (target - care.Humidity) * 0.15f;

        // Залитые корни задыхаются, тёплая вода держит меньше кислорода.
        var oxygenDelta = plant.WaterLevel > 85 ? -6f : plant.WaterLevel < 60 ? 5f : 1f;
        if (air.Temperature > 299f)
            oxygenDelta -= 3f;
        care.Oxygen = Math.Clamp(care.Oxygen + oxygenDelta * Difficulty, 0f, 100f);

        care.FungicideResistance = Math.Max(0, care.FungicideResistance - 0.01f);
        care.InsecticideResistance = Math.Max(0, care.InsecticideResistance - 0.01f);
        care.StickyTrap = Math.Max(0, care.StickyTrap - 1);

        if (plant.Seed == null || plant.Dead)
        {
            care.Fatigue = Math.Max(0, care.Fatigue - 0.5f);
            return;
        }

        var profile = HydroProfiles.Get(plant.Seed.Name);
        care.LastLight = MeasureLight(uid);
        Consume(care, plant, profile);
        UpdatePests(care, profile);
        UpdateDisease(ent, profile);

        if (profile.Pruning && plant.Age > plant.Seed.Maturation / 2)
            care.Overgrowth = Math.Min(100, care.Overgrowth + 2.5f * Difficulty);

        var (damage, problems) = Evaluate(care, plant, profile);

        // Stress копится от проблем и медленно спадает при хорошем уходе.
        care.Stress = Math.Clamp(care.Stress + (problems > 0 ? problems * 2.5f : -3f), 0f, 100f);

        if (damage > 0)
        {
            plant.Health -= Math.Min(damage * Difficulty, MaxDamagePerCycle);
            if (problems >= 2)
                _holder.AffectGrowth(uid, -1, plant);
            _holder.CheckHealth(uid, plant);
        }

        // Углекислотная подкормка и идеальный уход ускоряют рост.
        var co2 = air.TotalMoles > 0 ? air.GetMoles(Gas.CarbonDioxide) / air.TotalMoles : 0f;
        if (problems == 0 && !plant.Dead && co2 > 0.01f && _random.Prob(0.25f))
            _holder.AffectGrowth(uid, 1, plant);

        if (plant.DrawWarnings)
            _holder.UpdateSprite(uid, plant);
    }

    private void Consume(HydroCareComponent care, PlantHolderComponent plant, HydroProfile profile)
    {
        // Без воды корни почти ничего не берут. При плохом pH элементы не усваиваются, а копятся солями.
        if (plant.WaterLevel <= 10)
        {
            care.Salinity = Math.Min(100, care.Salinity + 1f);
            return;
        }

        var k = Difficulty * (0.5f + Math.Clamp(plant.Age / Math.Max(1f, plant.Seed!.Maturation), 0f, 1f) * 0.5f);
        care.Nitrogen = Math.Clamp(care.Nitrogen - 1.6f * profile.N * k + (profile.NitrogenFixer ? 0.8f : 0f), 0, 100);
        care.Phosphorus = Math.Max(0, care.Phosphorus - 0.8f * profile.P * k);
        care.Potassium = Math.Max(0, care.Potassium - 1.1f * profile.K * k);
        care.Micro = Math.Max(0, care.Micro - 0.6f * profile.Micro * k);
        care.Ph = Math.Clamp(care.Ph - 0.025f * k, 3f, 10f);
    }

    private float MeasureLight(EntityUid uid)
    {
        var origin = _xform.GetWorldPosition(uid);
        var total = 0f;
        foreach (var other in _lookup.GetEntitiesInRange(Transform(uid).Coordinates, 5f))
        {
            if (!_lights.TryGetLight(other, out var light) || !light.Enabled || light.Radius <= 0)
                continue;

            var distance = (_xform.GetWorldPosition(other) - origin).Length();
            total += light.Energy * Math.Max(0f, 1f - distance / Math.Min(light.Radius, 8f));
        }

        return total;
    }

    private void UpdatePests(HydroCareComponent care, HydroProfile profile)
    {
        if (care.Pest == HydroPest.None)
        {
            if (!_random.Prob(0.012f * Difficulty * (1f + care.Stress / 50f)))
                return;

            // Паутинный клещ любит сухость, белокрылка - сырость.
            care.Pest = care.Humidity < profile.HumMin ? HydroPest.SpiderMites
                : care.Humidity > profile.HumMax ? HydroPest.Whitefly
                : _random.Prob(0.5f) ? HydroPest.Aphids : HydroPest.Thrips;
            care.PestSeverity = 10;
            return;
        }

        var trapped = care.StickyTrap > 0 && care.Pest != HydroPest.SpiderMites;
        care.PestSeverity = Math.Clamp(care.PestSeverity + (trapped ? -3f : 4f * Difficulty), 0, 100);
        if (care.PestSeverity <= 0)
            care.Pest = HydroPest.None;
    }

    private void UpdateDisease(Entity<HydroCareComponent> ent, HydroProfile profile)
    {
        var (uid, care) = ent;
        if (care.Disease == HydroDisease.None)
        {
            var chance = 0.003f;
            var disease = HydroDisease.Rust;
            if (care.Oxygen < 40) { chance = 0.08f; disease = HydroDisease.RootRot; }
            else if (care.Humidity > profile.HumMax + 8) { chance = 0.05f; disease = HydroDisease.GrayMold; }
            else if (care.Humidity < profile.HumMin - 8) { chance = 0.025f; disease = HydroDisease.PowderyMildew; }
            else if (care.Overgrowth > 60) { chance = 0.04f; disease = HydroDisease.Blight; }

            if (_random.Prob(chance * Difficulty))
            {
                care.Disease = disease;
                care.DiseaseLevel = 10;
            }
            return;
        }

        care.DiseaseLevel = Math.Min(100, care.DiseaseLevel + 3f * Difficulty);

        // Запущенная инфекция разлетается спорами на соседние лотки.
        if (care.DiseaseLevel < 50 || care.Disease == HydroDisease.RootRot || !_random.Prob(0.08f))
            return;

        foreach (var other in _lookup.GetEntitiesInRange<HydroCareComponent>(Transform(uid).Coordinates, 1.6f))
        {
            if (other.Owner == uid || other.Comp.Disease != HydroDisease.None || other.Comp.PlantedSpecies == null)
                continue;

            other.Comp.Disease = care.Disease;
            other.Comp.DiseaseLevel = 8;
            break;
        }
    }

    private (float Damage, int Problems) Evaluate(HydroCareComponent care, PlantHolderComponent plant, HydroProfile p)
    {
        var damage = 0f;
        var problems = 0;

        void Hit(bool condition, float amount)
        {
            if (!condition)
                return;
            damage += amount;
            problems++;
        }

        Hit(care.Ph < p.PhMin || care.Ph > p.PhMax, 1f + Math.Max(p.PhMin - care.Ph, care.Ph - p.PhMax));
        Hit(care.Nitrogen < 20, 1.5f);
        Hit(care.Phosphorus < 20, 1f);
        Hit(care.Potassium < 20, 1f);
        Hit(care.Micro < 15, 1f);
        Hit(care.Salinity > p.SaltMax, 2f);
        Hit(care.Oxygen < 30, 2f);
        Hit(care.LastLight < p.LightMin, 1f);
        Hit(care.LastLight > p.LightMax, 0.8f);
        Hit(care.Humidity < p.HumMin || care.Humidity > p.HumMax, 0.6f);
        Hit(care.Pest != HydroPest.None && care.PestSeverity > 25, care.PestSeverity / 30f);
        Hit(care.Disease != HydroDisease.None && care.DiseaseLevel > 20, care.DiseaseLevel / 25f);
        Hit(care.Overgrowth > 75, 1f);
        Hit(care.Fatigue > 50, 1f);
        Hit(p.Trellis && !care.Trellis && plant.Age > plant.Seed!.Maturation / 2, 2f);

        return (damage, problems);
    }
    #endregion

    #region Химия
    private void AbsorbReagents(Entity<HydroCareComponent> ent, PlantHolderComponent plant)
    {
        var (uid, care) = ent;
        if (!_solutions.TryGetSolution(uid, plant.SoilSolutionName, out var soln, out var solution))
            return;

        if (solution.Volume <= 0)
        {
            care.LastWater = 0;
            return;
        }

        float Take(string id)
        {
            var amount = solution.GetTotalPrototypeQuantity(id);
            if (amount <= 0)
                return 0f;
            var value = amount.Float();
            _solutions.RemoveReagent(soln.Value, id, amount);
            return value;
        }

        float Feed(float level, float units)
        {
            // Всё, что сверх ёмкости субстрата, выпадает в соли.
            var result = level + units * 3f;
            care.Salinity = Math.Min(100, care.Salinity + units * 0.6f + Math.Max(0, result - 100) * 0.5f);
            return Math.Min(100, result);
        }

        care.Nitrogen = Feed(care.Nitrogen, Take("HydroNitrogen"));
        care.Phosphorus = Feed(care.Phosphorus, Take("HydroPhosphorus"));
        care.Potassium = Feed(care.Potassium, Take("HydroPotassium"));
        care.Micro = Feed(care.Micro, Take("HydroMicro"));

        care.Ph = Math.Clamp(care.Ph + (Take("HydroPhUp") - Take("HydroPhDown")) * 0.15f, 3f, 10f);
        care.Oxygen = Math.Min(100, care.Oxygen + Take("HydroPeroxide") * 8f);

        // Промывка: чистая вода вымывает соли (и немного питание). Вода остаётся ядру ботаники.
        var water = solution.GetTotalPrototypeQuantity("Water").Float();
        var poured = water - care.LastWater; // считаем только новую порцию, а не лежащую в субстрате
        care.LastWater = water;
        if (poured > 0 && care.Salinity > 0)
        {
            care.Salinity = Math.Max(0, care.Salinity - poured * 0.5f);
            care.Nitrogen = Math.Max(0, care.Nitrogen - poured * 0.1f);
            care.Potassium = Math.Max(0, care.Potassium - poured * 0.1f);
            care.Ph += (6.8f - care.Ph) * Math.Min(1f, poured / 100f);
        }

        var fungicide = Take("HydroFungicide");
        var antibiotic = Take("HydroBactericide");
        var soap = Take("HydroInsectSoap");
        var acaricide = Take("HydroAcaricide");

        var fungal = care.Disease is HydroDisease.RootRot or HydroDisease.PowderyMildew or HydroDisease.GrayMold or HydroDisease.Rust;
        if (fungicide > 0)
            Cure(care, fungal ? fungicide : 0, ref care.FungicideResistance);
        if (antibiotic > 0 && care.Disease == HydroDisease.Blight)
            Cure(care, antibiotic, ref care.FungicideResistance);

        if (soap > 0)
            KillPests(care, care.Pest is HydroPest.Aphids or HydroPest.Whitefly or HydroPest.Thrips ? soap : 0);
        if (acaricide > 0)
            KillPests(care, care.Pest == HydroPest.SpiderMites ? acaricide : 0);
    }

    private static void Cure(HydroCareComponent care, float units, ref float resistance)
    {
        care.DiseaseLevel -= units * 8f * (1f - resistance);
        resistance = Math.Min(0.8f, resistance + 0.08f);
        if (care.DiseaseLevel > 0)
            return;
        care.Disease = HydroDisease.None;
        care.DiseaseLevel = 0;
    }

    private static void KillPests(HydroCareComponent care, float units)
    {
        care.PestSeverity = Math.Max(0, care.PestSeverity - units * 8f * (1f - care.InsecticideResistance));
        care.InsecticideResistance = Math.Min(0.8f, care.InsecticideResistance + 0.08f);
        if (care.PestSeverity <= 0)
            care.Pest = HydroPest.None;
    }
    #endregion

    #region Взаимодействие
    private void OnInteractUsing(Entity<HydroCareComponent> ent, ref InteractUsingEvent args)
    {
        if (args.Handled
            || !TryComp<HydroToolComponent>(args.Used, out var tool)
            || !TryComp<PlantHolderComponent>(ent, out var plant))
            return;

        args.Handled = true;
        var care = ent.Comp;
        if (_timing.CurTime < care.NextToolUse)
            return;
        care.NextToolUse = _timing.CurTime + TimeSpan.FromSeconds(1.5);

        if (tool.Kind == HydroToolKind.Analyzer)
        {
            Report(ent, plant, args.User);
            return;
        }

        if (tool.Kind == HydroToolKind.Aerator)
        {
            care.Oxygen = Math.Min(100, care.Oxygen + 30);
            Say(ent, args.User, "hydro-popup-aerated");
            return;
        }

        if (plant.Seed == null || plant.Dead)
        {
            Say(ent, args.User, "hydro-popup-no-plant");
            return;
        }

        var profile = HydroProfiles.Get(plant.Seed.Name);
        var message = "hydro-popup-useless";
        var used = false;
        switch (tool.Kind)
        {
            case HydroToolKind.PollinationBrush:
                if (!profile.Pollination)
                    break;
                if (plant.Age < plant.Seed.Maturation * 0.6f)
                {
                    message = "hydro-popup-no-flowers";
                    break;
                }
                care.Pollinated = used = true;
                message = "hydro-popup-pollinated";
                break;

            case HydroToolKind.Secateurs:
                // Грязным секатором болезнь переносится с лотка на лоток.
                if (tool.Contamination != 0 && care.Disease == HydroDisease.None)
                {
                    care.Disease = (HydroDisease) tool.Contamination;
                    care.DiseaseLevel = 12;
                }
                if (care.Disease != HydroDisease.None && care.Disease != HydroDisease.RootRot)
                {
                    tool.Contamination = (byte) care.Disease;
                    care.DiseaseLevel = Math.Max(1, care.DiseaseLevel - 15);
                }
                if (care.Overgrowth < 25)
                    plant.Health -= 5; // обрезал здоровые побеги
                care.Overgrowth = 0;
                used = true;
                message = "hydro-popup-pruned";
                break;

            case HydroToolKind.Trellis:
                if (!profile.Trellis || care.Trellis)
                    break;
                care.Trellis = used = true;
                message = "hydro-popup-trellis";
                break;

            case HydroToolKind.StickyTrap:
                care.StickyTrap = 40;
                used = true;
                message = "hydro-popup-trap";
                break;

            case HydroToolKind.Ladybugs:
            case HydroToolKind.PredatoryMites:
                var prey = tool.Kind == HydroToolKind.Ladybugs ? HydroPest.Aphids : HydroPest.SpiderMites;
                if (care.Pest != prey)
                    break;
                care.Pest = HydroPest.None;
                care.PestSeverity = 0;
                used = true;
                message = "hydro-popup-biocontrol";
                break;
        }

        Say(ent, args.User, message);
        if (used && tool.Consumable)
            QueueDel(args.Used);
    }

    private void OnToolUseInHand(Entity<HydroToolComponent> ent, ref UseInHandEvent args)
    {
        if (args.Handled || ent.Comp.Kind != HydroToolKind.Secateurs)
            return;

        args.Handled = true;
        ent.Comp.Contamination = 0;
        _popup.PopupEntity(Loc.GetString("hydro-popup-sterilized"), args.User, args.User);
    }

    private void Say(EntityUid tray, EntityUid user, string message)
    {
        _popup.PopupEntity(Loc.GetString(message), tray, user);
    }

    private void Report(Entity<HydroCareComponent> ent, PlantHolderComponent plant, EntityUid user)
    {
        var care = ent.Comp;
        var p = HydroProfiles.Get(plant.Seed?.Name ?? string.Empty);
        var text = Loc.GetString("hydro-report",
            ("ph", care.Ph.ToString("F1")), ("phmin", p.PhMin.ToString("F1")), ("phmax", p.PhMax.ToString("F1")),
            ("n", (int) care.Nitrogen), ("p", (int) care.Phosphorus), ("k", (int) care.Potassium), ("micro", (int) care.Micro),
            ("salt", (int) care.Salinity), ("saltmax", (int) p.SaltMax), ("oxygen", (int) care.Oxygen),
            ("hum", (int) care.Humidity), ("hummin", (int) p.HumMin), ("hummax", (int) p.HumMax),
            ("light", care.LastLight.ToString("F2")), ("lightmin", p.LightMin.ToString("F2")), ("lightmax", p.LightMax.ToString("F1")),
            ("disease", Loc.GetString($"hydro-disease-{care.Disease}")), ("dlevel", (int) care.DiseaseLevel),
            ("pest", Loc.GetString($"hydro-pest-{care.Pest}")), ("plevel", (int) care.PestSeverity),
            ("overgrowth", (int) care.Overgrowth), ("fatigue", (int) care.Fatigue), ("stress", (int) care.Stress),
            ("trellis", Loc.GetString(!p.Trellis ? "hydro-na" : care.Trellis ? "hydro-yes" : "hydro-no")),
            ("pollen", Loc.GetString(!p.Pollination ? "hydro-na" : care.Pollinated ? "hydro-yes" : "hydro-no")));
        _popup.PopupEntity(text, ent, user, PopupType.Large);
    }

    private void OnExamine(Entity<HydroCareComponent> ent, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange || !TryComp<PlantHolderComponent>(ent, out var plant) || plant.Seed == null || plant.Dead)
            return;

        // Глазами видно только симптомы. Точные цифры даёт анализатор.
        var care = ent.Comp;
        var p = HydroProfiles.Get(plant.Seed.Name);
        var ev = args; // ref-параметр нельзя захватить локальной функцией
        using (ev.PushGroup(nameof(HydroCareComponent)))
        {
            void Show(bool condition, string id)
            {
                if (condition)
                    ev.PushMarkup(Loc.GetString(id));
            }

            Show(care.Nitrogen < 30, "hydro-symptom-nitrogen");
            Show(care.Phosphorus < 30, "hydro-symptom-phosphorus");
            Show(care.Potassium < 30, "hydro-symptom-potassium");
            Show(care.Micro < 25 || care.Ph < p.PhMin || care.Ph > p.PhMax, "hydro-symptom-chlorosis");
            Show(care.Salinity > p.SaltMax, "hydro-symptom-salt");
            Show(care.Oxygen < 40, "hydro-symptom-roots");
            Show(care.LastLight < p.LightMin, "hydro-symptom-dark");
            Show(care.LastLight > p.LightMax, "hydro-symptom-burn");
            Show(care.DiseaseLevel > 15, $"hydro-symptom-{care.Disease}");
            Show(care.PestSeverity > 20, $"hydro-symptom-{care.Pest}");
            Show(care.Overgrowth > 60, "hydro-symptom-overgrowth");
            Show(p.Trellis && !care.Trellis, "hydro-symptom-trellis");
            Show(p.Pollination && !care.Pollinated && plant.Age >= plant.Seed.Maturation * 0.6f, "hydro-symptom-flowers");
        }
    }
    #endregion
}
