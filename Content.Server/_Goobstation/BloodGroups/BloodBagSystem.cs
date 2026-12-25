using Content.Server.Body.Systems;
using Content.Shared._Goobstation.BloodGroups;
using Content.Shared.Body.Components;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.DoAfter;
using Content.Shared.Examine;
using Content.Goobstation.Maths.FixedPoint;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Robust.Shared.Prototypes;

namespace Content.Server._Goobstation.BloodGroups;

/// <summary>Пакеты крови (донорство и переливание) и набор определения группы.</summary>
public sealed partial class BloodBagSystem : EntitySystem
{
    [Dependency] SharedAppearanceSystem _appearance = default!;
    [Dependency] BloodstreamSystem _bloodstream = default!;
    [Dependency] SharedDoAfterSystem _doAfter = default!;
    [Dependency] BloodGroupSystem _groups = default!;
    [Dependency] MobStateSystem _mobState = default!;
    [Dependency] SharedPopupSystem _popup = default!;
    [Dependency] IPrototypeManager _proto = default!;
    [Dependency] SharedSolutionContainerSystem _solutions = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<BloodBagComponent, UseInHandEvent>(OnUse);
        SubscribeLocalEvent<BloodBagComponent, AfterInteractEvent>(OnInteract);
        SubscribeLocalEvent<BloodBagComponent, BloodBagDoAfterEvent>(OnDoAfter);
        SubscribeLocalEvent<BloodBagComponent, SolutionContainerChangedEvent>(OnSolutionChanged);
        SubscribeLocalEvent<BloodBagComponent, ExaminedEvent>(OnExamined);
        SubscribeLocalEvent<BloodTestKitComponent, AfterInteractEvent>(OnTest);
        SubscribeLocalEvent<BloodTestKitComponent, BloodTestDoAfterEvent>(OnTestDone);
    }

    private void OnUse(Entity<BloodBagComponent> ent, ref UseInHandEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;
        ent.Comp.Drawing = !ent.Comp.Drawing;
        _popup.PopupEntity(Loc.GetString(ent.Comp.Drawing ? "blood-bag-mode-draw" : "blood-bag-mode-inject"), ent, args.User);
    }

    private void OnInteract(Entity<BloodBagComponent> ent, ref AfterInteractEvent args)
    {
        if (args.Handled || !args.CanReach || args.Target is not { } target || !HasComp<BloodstreamComponent>(target))
            return;

        args.Handled = true;
        if (!CanTransfer(ent, target, args.User))
            return;

        _doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, args.User, ent.Comp.Delay,
            new BloodBagDoAfterEvent(), ent.Owner, target: target, used: ent.Owner)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            NeedHand = true,
        });

        if (args.User != target)
        {
            _popup.PopupEntity(Loc.GetString(ent.Comp.Drawing ? "blood-bag-start-draw" : "blood-bag-start-inject"),
                target, target, PopupType.MediumCaution);
        }
    }

    private bool CanTransfer(Entity<BloodBagComponent> ent, EntityUid target, EntityUid user)
    {
        if (!_solutions.TryGetSolution(ent.Owner, ent.Comp.Solution, out _, out var bag))
            return false;

        string? problem = null;
        if (ent.Comp.Drawing)
        {
            if (bag.AvailableVolume <= 0)
                problem = "blood-bag-full";
            else if (_mobState.IsDead(target))
                problem = "blood-bag-donor-dead";
            else if (_bloodstream.GetBloodLevel(target) < ent.Comp.MinDonorLevel)
                problem = "blood-bag-donor-low";
        }
        else if (bag.Volume <= 0)
        {
            problem = "blood-bag-empty";
        }

        if (problem == null)
            return true;

        _popup.PopupEntity(Loc.GetString(problem), target, user);
        return false;
    }

    private void OnDoAfter(Entity<BloodBagComponent> ent, ref BloodBagDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled || args.Target is not { } target || !CanTransfer(ent, target, args.User))
            return;

        args.Handled = true;
        var moved = ent.Comp.Drawing ? Draw(ent, target) : Inject(ent, target);
        if (!moved)
        {
            _popup.PopupEntity(Loc.GetString("blood-bag-cannot"), target, args.User);
            return;
        }

        if (_solutions.TryGetSolution(ent.Owner, ent.Comp.Solution, out _, out var bag))
        {
            args.Repeat = ent.Comp.Drawing
                ? bag.AvailableVolume > 0 && _bloodstream.GetBloodLevel(target) >= ent.Comp.MinDonorLevel
                : bag.Volume > 0;
        }
    }

    private bool Draw(Entity<BloodBagComponent> ent, EntityUid target)
    {
        if (!TryComp<BloodstreamComponent>(target, out var blood)
            || !_solutions.TryGetSolution(ent.Owner, ent.Comp.Solution, out var bagSoln, out var bag)
            || !_solutions.TryGetSolution(target, blood.BloodSolutionName, out var donorSoln, out var donor))
            return false;

        foreach (var reference in blood.BloodReferenceSolution.Contents)
        {
            foreach (var quantity in donor.Contents)
            {
                if (quantity.Reagent.Prototype != reference.Reagent.Prototype)
                    continue;

                var amount = FixedPoint2.Min(FixedPoint2.New(ent.Comp.Chunk), quantity.Quantity, bag.AvailableVolume);
                var removed = _solutions.RemoveReagent(donorSoln.Value, quantity.Reagent, amount);
                _solutions.TryAddReagent(bagSoln.Value, quantity.Reagent, removed, out _);
                return removed > 0;
            }
        }

        return false;
    }

    private bool Inject(Entity<BloodBagComponent> ent, EntityUid target)
    {
        if (!_solutions.TryGetSolution(ent.Owner, ent.Comp.Solution, out var bagSoln, out _))
            return false;

        var split = _solutions.SplitSolution(bagSoln.Value, FixedPoint2.New(ent.Comp.Chunk));
        if (_bloodstream.TryAddToBloodstream(target, split))
            return true;

        _solutions.TryAddSolution(bagSoln.Value, split); // не влезло: возвращаем
        return false;
    }

    private void OnSolutionChanged(Entity<BloodBagComponent> ent, ref SolutionContainerChangedEvent args)
    {
        if (args.SolutionId != ent.Comp.Solution)
            return;

        _appearance.SetData(ent.Owner, BloodBagVisuals.Label, LabelFor(args.Solution));
    }

    private string LabelFor(Solution solution)
    {
        if (solution.Volume <= 0)
            return "Empty";

        string? found = null;
        foreach (var quantity in solution.Contents)
        {
            var id = quantity.Reagent.Prototype.Id;
            if (!_groups.IsBlood(id))
                continue;

            var code = _groups.TryGetGroup(id, out var group) ? group.LabelCode : "Raw";
            // Разные реагенты крови в одном пакете, даже с одной этикеткой, это смесь.
            if (found != null)
                return "Mixed";

            found = code;
        }

        return found ?? "Raw";
    }

    private void OnExamined(Entity<BloodBagComponent> ent, ref ExaminedEvent args)
    {
        args.PushMarkup(Loc.GetString(ent.Comp.Drawing ? "blood-bag-mode-draw" : "blood-bag-mode-inject"));

        if (!_solutions.TryGetSolution(ent.Owner, ent.Comp.Solution, out _, out var solution))
            return;

        foreach (var quantity in solution.Contents)
        {
            if (!_groups.TryGetGroup(quantity.Reagent.Prototype.Id, out var group))
                continue;

            args.PushMarkup(Loc.GetString("blood-bag-examine-group",
                ("system", Loc.GetString($"blood-system-{group.BloodSystem.Id}")),
                ("group", group.DisplayName),
                ("amount", quantity.Quantity.Int())));
        }
    }

    private void OnTest(Entity<BloodTestKitComponent> ent, ref AfterInteractEvent args)
    {
        if (args.Handled || !args.CanReach || args.Target is not { } target || !HasComp<BloodstreamComponent>(target))
            return;

        args.Handled = true;
        _doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, args.User, ent.Comp.Delay,
            new BloodTestDoAfterEvent(), ent.Owner, target: target, used: ent.Owner)
        {
            BreakOnMove = true,
            NeedHand = true,
        });
    }

    private void OnTestDone(Entity<BloodTestKitComponent> ent, ref BloodTestDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled || args.Target is not { } target)
            return;

        args.Handled = true;
        if (!TryComp<BloodGroupComponent>(target, out var comp) || !_proto.TryIndex(comp.Group, out var group))
        {
            _popup.PopupEntity(Loc.GetString("blood-test-unknown"), target, args.User);
            return;
        }

        var antibodies = new List<string>();
        foreach (var id in comp.Sensitized)
        {
            if (_proto.TryIndex(id, out var antigen))
                antibodies.Add(antigen.DisplayName);
        }

        _popup.PopupEntity(Loc.GetString("blood-test-result",
            ("system", Loc.GetString($"blood-system-{group.BloodSystem.Id}")),
            ("group", group.DisplayName),
            ("antibodies", antibodies.Count == 0 ? "-" : string.Join(", ", antibodies)),
            ("reaction", (int) MathF.Ceiling(comp.Reaction))), target, args.User, PopupType.Large);
    }
}