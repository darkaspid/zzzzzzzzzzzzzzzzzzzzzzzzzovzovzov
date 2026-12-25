using System.Linq;
using Content.Server.Body.Systems;
using Content.Shared._Goobstation.BloodGroups;
using Content.Shared._Shitmed.Damage;
using Content.Shared._Shitmed.Targeting;
using Content.Shared.Body.Components;
using Content.Shared.Body.Events;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Cloning.Events;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Goobstation.Maths.FixedPoint;
using Content.Shared.Humanoid;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Content.Shared.Rejuvenate;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Goobstation.BloodGroups;

public sealed partial class BloodGroupSystem : EntitySystem
{
    [Dependency] BloodstreamSystem _bloodstream = default!;
    [Dependency] DamageableSystem _damageable = default!;
    [Dependency] MobStateSystem _mobState = default!;
    [Dependency] SharedPopupSystem _popup = default!;
    [Dependency] IPrototypeManager _proto = default!;
    [Dependency] IRobustRandom _random = default!;
    [Dependency] SharedSolutionContainerSystem _solutions = default!;
    [Dependency] IGameTiming _timing = default!;

    public const string Antidote = "Hemostabilizer";

    // ---------------- баланс ----------------
    private const float Interval = 0.5f;
    private const float CompatibleRate = 10f;     // ед/с: совместимая кровь приживается
    private const float HemolysisRate = 2f;       // ед/с: чужая кровь разрушается постепенно
    private const float MaxReaction = 12f;
    private const float Decay = 0.08f;            // в секунду: с максимума до нуля за 2,5 минуты
    private const float AntidoteRate = 0.5f;      // ед/с расход стабилизатора
    private const float AntidotePower = 1f;       // реакции снимает 1 ед
    private const float PrimingFactor = 0.25f;
    private const float ForeignSeverity = 2f;
    private const float PoisonPerPoint = 0.08f;
    private const float AirlossPerPoint = 0.03f;
    private static readonly TimeSpan SensitizeDelay = TimeSpan.FromSeconds(90);

    private readonly Dictionary<string, BloodSystemPrototype> _bySpecies = new();
    private readonly Dictionary<string, BloodGroupPrototype> _byReagent = new();
    private readonly Dictionary<string, List<BloodGroupPrototype>> _bySystem = new();
    private readonly HashSet<string> _allBlood = new();
    private readonly List<(EntityUid Uid, string Species)> _assign = new();
    private readonly List<ReagentQuantity> _foreign = new();
    private float _accum;

    public override void Initialize()
    {
        base.Initialize();
        Rebuild();
        // MapInit для BloodstreamComponent уже занят ванильной системой (дубль подписки роняет сервер),
        // поэтому группы назначаются в Update.
        SubscribeLocalEvent<PrototypesReloadedEventArgs>(OnReload);
        SubscribeLocalEvent<BloodGroupComponent, MetabolismExclusionEvent>(OnExclusion);
        SubscribeLocalEvent<BloodGroupComponent, RejuvenateEvent>(OnRejuvenate);
        SubscribeLocalEvent<BloodGroupComponent, CloningEvent>(OnCloning);
    }

    private void Rebuild()
    {
        _bySpecies.Clear();
        _byReagent.Clear();
        _bySystem.Clear();
        _allBlood.Clear();

        foreach (var system in _proto.EnumeratePrototypes<BloodSystemPrototype>())
        {
            foreach (var species in system.Species)
                _bySpecies[species.Id] = system;

            _allBlood.Add(system.DefaultReagent.Id);
            foreach (var legacy in system.LegacyReagents)
                _allBlood.Add(legacy.Id);
        }

        foreach (var group in _proto.EnumeratePrototypes<BloodGroupPrototype>())
        {
            _byReagent[group.Reagent.Id] = group;
            _allBlood.Add(group.Reagent.Id);
            if (!_bySystem.TryGetValue(group.BloodSystem.Id, out var list))
                _bySystem[group.BloodSystem.Id] = list = new List<BloodGroupPrototype>();
            list.Add(group);
        }
    }

    private void OnReload(PrototypesReloadedEventArgs args)
    {
        Rebuild();
        var query = EntityQueryEnumerator<BloodGroupComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            comp.Sensitized.RemoveWhere(a => !_proto.HasIndex(a));
            comp.Pending.Clear();
            if (!_proto.HasIndex(comp.Group))
                RemCompDeferred<BloodGroupComponent>(uid); // назначится заново
        }
    }

    public string? GetDisplayName(EntityUid uid)
    {
        if (!TryComp<BloodGroupComponent>(uid, out var bloodGroup)
            || !_proto.TryIndex(bloodGroup.Group, out var group))
            return null;

        return $"{group.BloodSystem.Id}: {group.DisplayName}";
    }

    public bool IsBlood(string reagent) => _allBlood.Contains(reagent);

    public bool TryGetGroup(string reagent, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out BloodGroupPrototype? group)
        => _byReagent.TryGetValue(reagent, out group);

    public BloodGroupPrototype? Roll(string systemId)
    {
        if (!_bySystem.TryGetValue(systemId, out var list) || list.Count == 0)
            return null;

        var pick = _random.NextFloat() * list.Sum(g => g.Weight);
        foreach (var group in list)
        {
            pick -= group.Weight;
            if (pick <= 0f)
                return group;
        }

        return list[^1];
    }

    public bool SetGroup(EntityUid uid, BloodGroupPrototype group)
    {
        if (!TryComp<BloodstreamComponent>(uid, out var blood))
            return false;

        var comp = EnsureComp<BloodGroupComponent>(uid);
        comp.Group = group.ID;
        comp.Species = TryComp<HumanoidAppearanceComponent>(uid, out var humanoid) ? humanoid.Species.Id : string.Empty;
        comp.Sensitized.Clear();
        comp.Pending.Clear();
        comp.Reaction = 0f;

        // Сохраняем ДНК в крови: ChangeBloodReagent(id) её бы потерял.
        List<ReagentData>? data = null;
        foreach (var quantity in blood.BloodReferenceSolution.Contents)
        {
            data = quantity.Reagent.Data;
            break;
        }

        var solution = new Solution();
        solution.AddReagent(new ReagentId(group.Reagent.Id, data), FixedPoint2.New(1));
        _bloodstream.ChangeBloodReagents(uid, solution);
        return true;
    }

    // ---------------- совместимость ----------------

    /// <summary>Проверка без побочных эффектов.</summary>
    public bool IsCompatible(BloodGroupComponent recipient, BloodGroupPrototype own, BloodGroupPrototype donor)
    {
        return donor.BloodSystem == own.BloodSystem
               && donor.Antigens.All(a => own.Antigens.Contains(a)
                                          || !_proto.Index(a).Natural && !recipient.Sensitized.Contains(a));
    }

    private float Evaluate(BloodGroupComponent comp, BloodGroupPrototype own, BloodSystemPrototype system, string reagent)
    {
        foreach (var legacy in system.LegacyReagents)
        {
            if (legacy.Id == reagent)
                return 0f;
        }

        // Неизвестная группа здесь = "сырая" кровь чужой расы.
        if (!_byReagent.TryGetValue(reagent, out var donor) || donor.BloodSystem != own.BloodSystem)
            return ForeignSeverity;

        var severity = 0f;
        foreach (var id in donor.Antigens)
        {
            if (own.Antigens.Contains(id) || !_proto.TryIndex(id, out var antigen))
                continue;

            if (antigen.Natural || comp.Sensitized.Contains(id))
            {
                severity += antigen.Severity;
                continue;
            }

            // Первая встреча: слабая реакция, антитела появятся позже (не посреди того же переливания).
            severity += antigen.Severity * PrimingFactor;
            comp.Pending.TryAdd(id, _timing.CurTime + SensitizeDelay);
        }

        return severity;
    }

    // ---------------- события ----------------

    private void OnExclusion(Entity<BloodGroupComponent> ent, ref MetabolismExclusionEvent args)
    {
        // Кровь и стабилизатор обрабатывает эта система, метаболизм их не трогает.
        if (!TryComp<BloodstreamComponent>(ent, out var blood)
            || !_solutions.TryGetSolution(ent.Owner, blood.BloodSolutionName, out _, out var solution))
            return;

        foreach (var quantity in solution.Contents)
        {
            var id = quantity.Reagent.Prototype.Id;
            if (_allBlood.Contains(id) || id == Antidote)
                args.Reagents.Add(quantity.Reagent);
        }
    }

    private void OnRejuvenate(Entity<BloodGroupComponent> ent, ref RejuvenateEvent args)
    {
        ent.Comp.Reaction = 0f;
        ent.Comp.Pending.Clear();
    }

    private void OnCloning(Entity<BloodGroupComponent> ent, ref CloningEvent args)
    {
        // Группа наследуется, иммунная память нет: тело новое.
        if (_proto.TryIndex(ent.Comp.Group, out var group))
            SetGroup(args.CloneUid, group);
    }

    // ---------------- цикл ----------------

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        _accum += frameTime;
        if (_accum < Interval)
            return;

        var dt = _accum;
        _accum = 0f;
        AssignMissing();

        var query = EntityQueryEnumerator<BloodGroupComponent, BloodstreamComponent>();
        while (query.MoveNext(out var uid, out var comp, out var blood))
        {
            // Труп не реагирует. Стазис замедляет всё через множитель метаболизма.
            if (_mobState.IsDead(uid) || !_proto.TryIndex(comp.Group, out var own))
                continue;

            var scaled = dt / MathF.Max(0.1f, blood.UpdateIntervalMultiplier);

            foreach (var pair in comp.Pending.ToArray())
            {
                if (pair.Value > _timing.CurTime)
                    continue;

                comp.Sensitized.Add(pair.Key);
                comp.Pending.Remove(pair.Key);
            }

            ProcessBlood(uid, comp, blood, own, scaled);
            TickReaction(uid, comp, blood, scaled);
        }
    }

    private void AssignMissing()
    {
        _assign.Clear();
        var query = EntityQueryEnumerator<HumanoidAppearanceComponent, BloodstreamComponent>();
        while (query.MoveNext(out var uid, out var humanoid, out var blood))
        {
            var species = humanoid.Species.Id;
            if (TryComp<BloodGroupComponent>(uid, out var comp) && comp.Species == species)
                continue;

            if (!_bySpecies.TryGetValue(species, out var system))
            {
                if (comp != null)
                    RemCompDeferred<BloodGroupComponent>(uid);
                continue;
            }

            // Особую кровь (зомби и т.п.) не перетираем.
            var normal = false;
            foreach (var quantity in blood.BloodReferenceSolution.Contents)
            {
                var id = quantity.Reagent.Prototype.Id;
                normal = id == system.DefaultReagent.Id || _byReagent.ContainsKey(id);
                break;
            }

            if (normal)
                _assign.Add((uid, system.ID));
        }

        foreach (var (uid, system) in _assign)
        {
            if (Roll(system) is { } group)
                SetGroup(uid, group);
        }
    }

    private void ProcessBlood(EntityUid uid, BloodGroupComponent comp, BloodstreamComponent blood, BloodGroupPrototype own, float dt)
    {
        ReagentId? ownReagent = null;
        foreach (var quantity in blood.BloodReferenceSolution.Contents)
        {
            if (quantity.Reagent.Prototype == own.Reagent)
                ownReagent = quantity.Reagent;
        }

        // Кровь подменили извне (зомби, способности): не вмешиваемся.
        if (ownReagent is not { } mine
            || !_solutions.TryGetSolution(uid, blood.BloodSolutionName, out var soln, out var solution))
            return;

        _foreign.Clear();
        foreach (var quantity in solution.Contents)
        {
            if (quantity.Reagent.Prototype != own.Reagent && _allBlood.Contains(quantity.Reagent.Prototype.Id))
                _foreign.Add(quantity);
        }

        if (_foreign.Count == 0)
            return;

        var system = _proto.Index(own.BloodSystem);
        foreach (var quantity in _foreign)
        {
            var severity = Evaluate(comp, own, system, quantity.Reagent.Prototype.Id);
            var rate = severity <= 0f ? CompatibleRate : HemolysisRate;
            var amount = FixedPoint2.Min(quantity.Quantity, FixedPoint2.New(MathF.Max(0.01f, rate * dt)));
            var removed = _solutions.RemoveReagent(soln.Value, quantity.Reagent, amount);

            if (severity <= 0f)
            {
                _solutions.TryAddReagent(soln.Value, mine, removed, out _);
                continue;
            }

            if (comp.Reaction <= 0f)
                comp.NextPopup = TimeSpan.Zero;

            comp.Reaction = MathF.Min(MaxReaction, comp.Reaction + severity * removed.Float() / 10f);
        }
    }

    private void TickReaction(EntityUid uid, BloodGroupComponent comp, BloodstreamComponent blood, float dt)
    {
        if (_solutions.TryGetSolution(uid, blood.BloodSolutionName, out var soln, out var solution))
        {
            var antidote = FixedPoint2.Min(solution.GetTotalPrototypeQuantity(Antidote),
                FixedPoint2.New(MathF.Max(0.01f, AntidoteRate * dt)));
            if (antidote > 0)
            {
                var used = _solutions.RemoveReagent(soln.Value, Antidote, antidote);
                comp.Reaction = MathF.Max(0f, comp.Reaction - used.Float() * AntidotePower);
            }
        }

        if (comp.Reaction <= 0f)
            return;

        var r = comp.Reaction;
        var damage = new DamageSpecifier();
        damage.DamageDict["Poison"] = FixedPoint2.New(r * PoisonPerPoint * dt);
        damage.DamageDict["Asphyxiation"] = FixedPoint2.New(r * AirlossPerPoint * dt);
        _damageable.TryChangeDamage(uid, damage, ignoreResistances: true, interruptsDoAfters: false,
            targetPart: TargetBodyPart.All, splitDamage: SplitDamageBehavior.SplitEnsureAll);

        comp.Reaction = MathF.Max(0f, r - Decay * dt);

        if (_timing.CurTime < comp.NextPopup)
            return;

        comp.NextPopup = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(8f, 14f));
        var severe = r > 4f;
        _popup.PopupEntity(Loc.GetString(severe ? "blood-group-reaction-severe" : "blood-group-reaction-mild"),
            uid, uid, severe ? PopupType.LargeCaution : PopupType.SmallCaution);
    }
}