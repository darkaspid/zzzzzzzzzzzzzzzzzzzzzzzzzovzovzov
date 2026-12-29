using Content.Server.Medical.Components;
using Content.Shared._Rim.Medical;
using Content.Shared._Shitmed.Medical.Surgery.Tools;
using Content.Shared.Damage.Components;
using Content.Shared.Medical.Healing;
using Content.Shared.Body.Components;
using Content.Shared.DoAfter;
using Content.Shared.Interaction;
using Content.Shared.Inventory;
using Content.Shared.Item.ItemToggle.Components;
using Content.Shared.Popups;
using Content.Shared.Stacks;
using Content.Shared.Verbs;
using Robust.Shared.Audio;
using Robust.Shared.Player;

namespace Content.Server._Rim.Medical;

public sealed partial class RimMedicalSystem
{
    [Dependency] private SharedDoAfterSystem _doAfter = default!;
    [Dependency] private SharedStackSystem _stack = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private InventorySystem _inventory = default!;

    private static readonly SoundSpecifier ZapSound = new SoundPathSpecifier("/Audio/Items/Defib/defib_zap.ogg");

    private readonly Dictionary<ICommonSession, (EntityUid Patient, bool Full)> _viewers = new();

    private void InitializeTreatment()
    {
        SubscribeLocalEvent<RimBodyComponent, InteractUsingEvent>(OnInteractUsing);
        SubscribeLocalEvent<RimBodyComponent, RimTreatDoAfterEvent>(OnTreated);
        SubscribeLocalEvent<RimBodyComponent, RimCprEvent>(OnCpr);
        SubscribeLocalEvent<RimBodyComponent, RimUseMedicineEvent>(OnUseMedicine);
        SubscribeLocalEvent<RimBodyComponent, GetVerbsEvent<Verb>>(OnVerbs);
        SubscribeNetworkEvent<RimPriorityEvent>(OnPriority);
        SubscribeNetworkEvent<RimPlanEvent>(OnPlan);
        SubscribeNetworkEvent<RimTourniquetOffEvent>(OnTourniquetOff);
        SubscribeNetworkEvent<RimCloseEvent>((_, args) => _viewers.Remove(args.SenderSession));
    }

    /// <summary>
    /// Сначала явный список из items.yml, потом распознавание по компонентам,
    /// чтобы ни один старый медицинский предмет не лечил в обход модели.
    /// </summary>
    private bool TryGetItem(EntityUid item, Entity<RimBodyComponent> patient, out RimItemPrototype profile)
    {
        profile = default!;
        var id = MetaData(item).EntityPrototype?.ID;
        RimItemPrototype? found = null;
        if (id != null)
            _proto.TryIndex(id, out found);

        // идёт операция: подходит любой инструмент с нужной функцией, включая мультиинструменты
        if (patient.Comp.State is { Operation: not null } state && IsSurgeryTool(item))
        {
            if (found?.Tool != state.NextTool && HasTool(item, state.NextTool))
                return _proto.TryIndex($"RimTool{state.NextTool}", out profile!);
            if (found == null)
                return _proto.TryIndex("RimToolWrong", out profile!);
        }

        if (found != null)
        {
            profile = found;
            return profile.Materials.Count == 0 || profile.Materials.Contains(_proto.Index(patient.Comp.Body).Material);
        }

        if (HasComp<HealthAnalyzerComponent>(item))
            return _proto.TryIndex("RimFallbackAnalyzer", out profile!);

        if (!TryComp<HealingComponent>(item, out var healing))
            return false;

        if (healing.DamageContainers != null && TryComp<DamageableComponent>(patient, out var damageable)
            && damageable.DamageContainerID is { } container && !healing.DamageContainers.Contains(container))
            return false;

        return _proto.TryIndex(healing.ModifyBloodLevel > 0 ? "RimFallbackBlood" : "RimFallbackDressing", out profile!);
    }

    private bool HasTool(EntityUid item, RimTool tool) => tool switch
    {
        RimTool.Incise => HasComp<ScalpelComponent>(item),
        RimTool.Clamp => HasComp<HemostatComponent>(item) || HasComp<TweezersComponent>(item),
        RimTool.Retract => HasComp<RetractorComponent>(item),
        RimTool.Suture => HasComp<StitchesComponent>(item),
        RimTool.Cauterize => HasComp<CauteryComponent>(item),
        RimTool.Saw => HasComp<BoneSawComponent>(item),
        RimTool.Drill => HasComp<DrillComponent>(item),
        RimTool.SetBone => HasComp<BoneSetterComponent>(item),
        RimTool.BoneGel => HasComp<BoneGelComponent>(item),
        _ => false,
    };

    private bool IsSurgeryTool(EntityUid item)
    {
        foreach (var tool in Enum.GetValues<RimTool>())
        {
            if (HasTool(item, tool))
                return true;
        }
        return false;
    }

    private void Say(string key, EntityUid target, EntityUid user, params (string, object)[] args)
    {
        _popup.PopupEntity(Loc.GetString(key, args), target, user);
    }

    // InteractUsing идёт раньше AfterInteract: Handled не даёт старой системе лечения забрать предмет.
    // Всё, что нам не подходит, пропускаем дальше - обычная хирургия и дефибриллятор продолжают работать.
    private void OnInteractUsing(Entity<RimBodyComponent> ent, ref InteractUsingEvent args)
    {
        if (!args.Handled)
            args.Handled = TryUse(args.User, ent, args.Used);
    }

    // сюда приходит всё, что старая система лечения пыталась применить сама
    private void OnUseMedicine(Entity<RimBodyComponent> ent, ref RimUseMedicineEvent args)
    {
        if (!TryUse(args.User, ent, args.Item))
            _popup.PopupEntity(Loc.GetString("rim-popup-nothing"), ent, args.User);
    }

    private bool TryUse(EntityUid user, Entity<RimBodyComponent> ent, EntityUid used)
    {
        if (ent.Comp.State is not { } state || !TryGetItem(used, ent, out var item))
            return false;

        switch (item.Action)
        {
            case RimAction.Diagnose:
                Open(user, ent, true);
                return true;

            case RimAction.Surgical:
                if (state.Operation == null)
                    return false;
                if (state.NextTool != item.Tool)
                {
                    Say("rim-popup-need-tool", ent, user, ("tool", Loc.GetString($"rim-tool-{state.NextTool.ToString().ToLowerInvariant()}")));
                    return true;
                }
                break;

            case RimAction.Defibrillate:
                if (!state.Arrest && !state.Dead)
                    return false;
                if (TryComp<ItemToggleComponent>(used, out var toggle) && !toggle.Activated)
                {
                    Say("rim-popup-defib-off", ent, user);
                    return true;
                }
                break;

            default:
                if (state.Dead || NeedsWound(item.Action) && state.Select(item.Action, ent.Comp.Priority) == null
                    || !NeedsWound(item.Action) && !state.CanTreat(item.Action, null))
                {
                    Say("rim-popup-nothing", ent, user);
                    return true;
                }
                break;
        }

        // дрожащими или покалеченными руками всё делается дольше
        var hands = TryComp<RimBodyComponent>(user, out var medic) && medic.State != null
            ? Math.Max(0.3f, medic.State.Manipulation)
            : 1f;
        var time = item.Time * (user == ent.Owner ? 1.6f : 1f) / hands;

        var doAfter = new DoAfterArgs(EntityManager, user, TimeSpan.FromSeconds(time), new RimTreatDoAfterEvent(),
            ent, target: ent, used: used)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            NeedHand = true,
            BlockDuplicate = true,
        };

        if (_doAfter.TryStartDoAfter(doAfter))
            _popup.PopupEntity(Loc.GetString("rim-popup-treating", ("user", Name(user))), ent, PopupType.Medium);
        return true;
    }

    private static bool NeedsWound(RimAction action) => action is RimAction.Dressing or RimAction.Pack
        or RimAction.Splint or RimAction.Antiseptic or RimAction.Tourniquet;

    private void OnTreated(Entity<RimBodyComponent> ent, ref RimTreatDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled || args.Used is not { } used || ent.Comp.State is not { } state
            || !TryGetItem(used, ent, out var item))
            return;

        args.Handled = true;
        var self = args.User == ent.Owner;
        var quality = Math.Clamp(item.Quality + _random.NextFloat(-0.1f, 0.1f) - (self ? 0.2f : 0f), 0.05f, 1f);

        ReadBlood(ent, state);
        switch (item.Action)
        {
            case RimAction.Surgical:
                Surgery(ent, state, args.User, item, quality);
                break;

            case RimAction.Defibrillate:
                _audio.PlayPvs(ZapSound, ent);
                _jitter.DoJitter(ent, TimeSpan.FromSeconds(1), true, 30f, 12f);
                Say(state.Defibrillate() ? "rim-popup-defib-ok" : state.Dead ? "rim-popup-defib-dead"
                    : state.Rhythm == RimRhythm.Asystole ? "rim-popup-defib-flat" : "rim-popup-defib-fail", ent, args.User);
                break;

            case RimAction.Transfuse:
                _blood.TryModifyBloodLevel(ent.Owner, 50);
                ReadBlood(ent, state);
                break;

            default:
                var wound = NeedsWound(item.Action) ? state.Select(item.Action, ent.Comp.Priority) : null;
                if (NeedsWound(item.Action) && wound == null || !NeedsWound(item.Action) && !state.CanTreat(item.Action, null))
                    return;
                state.Treat(item.Action, wound, quality);
                if (wound != null)
                    Say("rim-popup-treated", ent, args.User, ("part", state.Parts[wound.Part].Name));
                break;
        }

        if (item.Consume)
        {
            if (HasComp<StackComponent>(used))
                _stack.ReduceCount(used, 1);
            else if (MetaData(used).EntityPrototype?.ID == item.ID)
                QueueDel(used); // распознанные по компонентам многоразовые предметы не удаляем
        }

        Sync(ent, state);
    }

    private void Surgery(Entity<RimBodyComponent> ent, RimBodyState state, EntityUid user, RimItemPrototype item, float quality)
    {
        if (state.Operation is not { } operation || state.NextTool != item.Tool)
            return;

        var lying = _standing.IsDown(ent.Owner);
        var gloves = _inventory.TryGetSlotEntity(user, "gloves", out _);
        var mask = _inventory.TryGetSlotEntity(user, "mask", out _);
        var sterility = (lying ? 0.3f : 0) + (gloves ? 0.4f : 0) + (mask ? 0.3f : 0);
        var chance = quality + (lying ? 0.2f : -0.25f) - (user == ent.Owner ? 0.25f : 0);

        // резать по живому без наркоза больно и пациент дёргается
        var felt = !_mobState.IsIncapacitated(ent) && state.Species.Pain > 0 && state.Painkiller + state.Anesthesia < 0.4f;
        if (felt && item.Tool is RimTool.Incise or RimTool.Saw or RimTool.Drill or RimTool.SetBone)
        {
            chance -= 0.25f;
            state.Painkiller = Math.Max(0, state.Painkiller - 0.05f);
            _chat.TryEmoteWithChat(ent, "Scream");
            _stun.TryUpdateStunDuration(ent.Owner, TimeSpan.FromSeconds(2));
        }

        var before = operation.Step;
        state.Operate(item.Tool, Math.Clamp(chance, 0.05f, 0.98f), sterility);
        WriteBlood(ent, state);

        if (state.Operation == null)
            Say("rim-popup-surgery-done", ent, user);
        else if (state.Operation.Step == before)
            _popup.PopupEntity(Loc.GetString("rim-popup-surgery-fail"), ent, user, PopupType.MediumCaution);
        else
            Say("rim-popup-need-tool", ent, user, ("tool", Loc.GetString($"rim-tool-{state.NextTool.ToString().ToLowerInvariant()}")));
    }

    // массаж сердца - штатный, игровой: снять верхнюю одежду, свободный рот, тренировка
    private void OnCpr(Entity<RimBodyComponent> ent, ref RimCprEvent args)
    {
        if (ent.Comp.State is not { Arrest: true, Dead: false } state)
            return;

        state.Treat(RimAction.Cpr, null, 1);
        args.Repeat = true;
        Sync(ent, state);
    }

    private void OnVerbs(Entity<RimBodyComponent> ent, ref GetVerbsEvent<Verb> args)
    {
        if (!args.CanAccess || !args.CanInteract)
            return;

        var user = args.User;
        args.Verbs.Add(new Verb { Text = Loc.GetString("rim-verb-examine"), Act = () => Open(user, ent, false) });
    }

    private void Open(EntityUid user, Entity<RimBodyComponent> patient, bool full)
    {
        if (!TryComp<ActorComponent>(user, out var actor))
            return;

        _viewers[actor.PlayerSession] = (patient, full);
        SendState(actor.PlayerSession, patient, full, true);
    }

    private bool CanSee(EntityUid user, EntityUid patient)
    {
        return user == patient || _interaction.InRangeUnobstructed(user, patient, 2.5f);
    }

    private void UpdateViewers()
    {
        foreach (var (session, view) in new List<KeyValuePair<ICommonSession, (EntityUid Patient, bool Full)>>(_viewers))
        {
            if (session.AttachedEntity is not { } user || !TryComp<RimBodyComponent>(view.Patient, out var comp)
                || !CanSee(user, view.Patient))
            {
                _viewers.Remove(session);
                continue;
            }

            SendState(session, (view.Patient, comp), view.Full, false);
        }
    }

    /// <summary>Доверяем только тому, кто сейчас реально смотрит на этого пациента и стоит рядом.</summary>
    private bool Verify(NetEntity net, ICommonSession session, out Entity<RimBodyComponent> patient, out bool full)
    {
        patient = default;
        full = false;
        if (!TryGetEntity(net, out var uid) || !_viewers.TryGetValue(session, out var view) || view.Patient != uid
            || session.AttachedEntity is not { } user || _mobState.IsIncapacitated(user) || !CanSee(user, uid.Value)
            || !TryComp<RimBodyComponent>(uid, out var comp))
            return false;

        patient = (uid.Value, comp);
        full = view.Full;
        return true;
    }

    private void OnPriority(RimPriorityEvent msg, EntitySessionEventArgs args)
    {
        if (!Verify(msg.Patient, args.SenderSession, out var patient, out var full))
            return;

        patient.Comp.Priority = msg.Injury;
        SendState(args.SenderSession, patient, full, false);
    }

    private void OnPlan(RimPlanEvent msg, EntitySessionEventArgs args)
    {
        if (!Verify(msg.Patient, args.SenderSession, out var patient, out var full) || patient.Comp.State is not { } state)
            return;

        if (state.Plan(msg.Procedure, msg.Injury) && args.SenderSession.AttachedEntity is { } user)
            Say("rim-popup-need-tool", patient, user, ("tool", Loc.GetString($"rim-tool-{state.NextTool.ToString().ToLowerInvariant()}")));
        SendState(args.SenderSession, patient, full, false);
    }

    private void OnTourniquetOff(RimTourniquetOffEvent msg, EntitySessionEventArgs args)
    {
        if (!Verify(msg.Patient, args.SenderSession, out var patient, out var full) || patient.Comp.State is not { } state)
            return;

        state.Tourniquets.Remove(msg.Region);
        SendState(args.SenderSession, patient, full, false);
    }

    /// <summary>Без анализатора видно только то, что видно глазами и что можно прощупать.</summary>
    private void SendState(ICommonSession session, Entity<RimBodyComponent> ent, bool full, bool open)
    {
        if (ent.Comp.State is not { } state)
            return;

        var msg = new RimHealthStateEvent
        {
            Patient = GetNetEntity(ent),
            Open = open,
            Full = full,
            Material = _proto.Index(ent.Comp.Body).Material,
            HasHeart = state.Species.Heart,
            HasBlood = state.Species.Blood,
            Machine = state.Species.Machine,
            Consciousness = state.Consciousness,
            Pain = state.Pain,
            Bleed = state.BleedRate,
            HeartRate = state.HeartRate, // пульс можно посчитать и без приборов
            Operation = state.Operation?.Procedure,
            NextTool = state.NextTool,
            Step = state.Operation?.Step ?? 0,
            Steps = state.Operation is { } op ? RimBodyState.StepCount(op.Procedure) : 0,
            Tourniquets = new List<string>(state.Tourniquets.Keys),
        };

        if (full)
        {
            msg.Blood = state.EffectiveBlood;
            msg.Pressure = state.Pressure;
            msg.SpO2 = state.SpO2;
            msg.Temperature = state.Temperature;
            msg.Rhythm = state.Rhythm;
            msg.Shock = state.Shock;
            msg.Toxin = state.Toxin;
            msg.Radiation = state.Radiation;
            msg.Sepsis = state.Sepsis;
            msg.Skull = state.PoolSkull;
            msg.Pericardium = state.PoolPericardium;
            msg.Hemothorax = state.PoolThoraxR + state.PoolThoraxL;
            msg.Abdomen = state.PoolAbdomen;
            msg.AirRight = state.AirRight;
            msg.AirLeft = state.AirLeft;
            msg.BrainDamage = state.BrainDamage;
            msg.DeathCause = state.DeathCause;

            foreach (var cap in Enum.GetValues<RimCap>())
                msg.Capacities.Add((cap, state.Capacity(cap)));
            foreach (var procedure in new[] { RimProcedure.Craniotomy, RimProcedure.Pericardiocentesis, RimProcedure.ChestDrain })
            {
                if (state.Available(procedure, null))
                    msg.CavityProcedures.Add(procedure);
            }
        }

        for (var p = 0; p < state.Parts.Length; p++)
        {
            var part = state.Parts[p];
            var missing = state.IsMissing(p);
            var view = new RimPartView
            {
                Name = part.Name,
                Region = part.Region,
                X = part.X,
                Y = part.Y,
                Missing = missing,
                Health = state.Efficiency(p),
            };

            foreach (var i in state.Injuries)
            {
                if (i.Part != p)
                    continue;

                var injury = new RimInjuryView
                {
                    Id = i.Id, Type = i.Type, Severity = i.Severity, Bleed = state.Bleeding(i),
                    Bacteria = i.Bacteria, Dressing = i.Dressing, Soak = i.Soak, Packed = i.Packed,
                    Repaired = i.Repaired, Splinted = i.Splinted, Fixed = i.Fixed, Foreign = full && i.Foreign,
                };

                foreach (var procedure in Enum.GetValues<RimProcedure>())
                {
                    if (procedure is RimProcedure.Craniotomy or RimProcedure.Pericardiocentesis or RimProcedure.ChestDrain)
                        continue;
                    // пулю и внутренности без анализатора не найти
                    if (!full && procedure is RimProcedure.ForeignBody or RimProcedure.Organ)
                        continue;
                    if (state.Available(procedure, i))
                        injury.Procedures.Add(procedure);
                }
                view.Injuries.Add(injury);
            }

            var surface = part.Kind is RimKind.Skin or RimKind.Muscle || missing && part.Sever;
            if (full || surface)
                msg.Parts.Add(view);
        }

        RaiseNetworkEvent(msg, session);
    }
}
