using System.Numerics;
using Content.Server.Chat.Systems;
using Content.Shared.Body.Events;
using Content.Shared.Camera;
using Content.Shared.Medical.Cryogenics;
using Content.Shared.Zombies;
using Content.Shared._Rim.Medical;
using Content.Shared._Shitmed.Medical.Surgery.Wounds.Components;
using Content.Shared._Shitmed.Medical.Surgery.Wounds.Systems;
using Content.Shared._Shitmed.Targeting;
using Content.Shared.Body.Part;
using Content.Shared.Body.Systems;
using Content.Shared.Body.Components;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Jittering;
using Content.Shared.Nutrition.Components;
using Content.Shared.Nutrition.EntitySystems;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Systems;
using Content.Shared.Popups;
using Content.Shared.Rejuvenate;
using Content.Shared.Speech;
using Content.Shared.Standing;
using Content.Shared.Stunnable;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Rim.Medical;

public sealed partial class RimMedicalSystem : EntitySystem
{
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private DamageableSystem _damageable = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private SharedBloodstreamSystem _blood = default!;
    [Dependency] private SharedBodySystem _body = default!;
    [Dependency] private SharedCameraRecoilSystem _recoil = default!;
    [Dependency] private WoundSystem _wounds = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedStunSystem _stun = default!;
    [Dependency] private StandingStateSystem _standing = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private MovementSpeedModifierSystem _movement = default!;
    [Dependency] private ChatSystem _chat = default!;
    [Dependency] private HungerSystem _hunger = default!;
    [Dependency] private SharedJitteringSystem _jitter = default!;

    private static readonly SoundSpecifier CrackSound =
        new SoundPathSpecifier("/Audio/_Shitmed/ReBELL/Woundables/WoundableDestroyed1.ogg");
    private static readonly SoundSpecifier SeverSound =
        new SoundPathSpecifier("/Audio/_Shitmed/ReBELL/Woundables/WoundableAmputated1.ogg");
    private static readonly SoundSpecifier CollapseSound =
        new SoundPathSpecifier("/Audio/Effects/bodyfall1.ogg");

    private readonly Dictionary<ProtoId<RimBodyPrototype>, RimPart[]> _cache = new();
    private readonly Dictionary<EntityUid, TimeSpan> _nextScream = new();
    private float _accumulator;
    private bool _syncingMobState;

    /// <summary>Недолитые капли: кровоток не любит микроскопические порции.</summary>
    private const float MlPerUnit = 5000f / 300f;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<RimBodyComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<RimBodyComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<RimBodyComponent, RimDamageEvent>(OnDamage);
        SubscribeLocalEvent<RimBodyComponent, RejuvenateEvent>(OnRejuvenate);
        SubscribeLocalEvent<RimBodyComponent, MobStateChangedEvent>(OnMobStateChanged);
        SubscribeLocalEvent<RimBodyComponent, SpeakAttemptEvent>(OnSpeak);
        SubscribeLocalEvent<RimBodyComponent, BodyPartAddedEvent>(OnPartAdded);
        SubscribeLocalEvent<RimBodyComponent, EntityZombifiedEvent>(OnZombified);
        SubscribeLocalEvent<PrototypesReloadedEventArgs>(_ => _cache.Clear());
        InitializeTreatment();
    }

    private void OnStartup(Entity<RimBodyComponent> ent, ref ComponentStartup args)
    {
        ent.Comp.State = CreateState(ent);
    }

    private void OnShutdown(Entity<RimBodyComponent> ent, ref ComponentShutdown args)
    {
        _nextScream.Remove(ent);
        if (!TerminatingOrDeleted(ent))
        {
            ent.Comp.Speed = 1;
            _movement.RefreshMovementSpeedModifiers(ent);
        }
    }

    private RimBodyState CreateState(Entity<RimBodyComponent> ent)
    {
        var proto = _proto.Index(ent.Comp.Body);
        if (!_cache.TryGetValue(ent.Comp.Body, out var parts))
        {
            parts = new RimPart[proto.Parts.Count];
            for (var i = 0; i < parts.Length; i++)
                parts[i] = RimPart.Parse(proto.Parts[i]);
            _cache[ent.Comp.Body] = parts;
        }

        var species = new RimSpecies
        {
            HpScale = proto.HpScale, Pain = proto.Pain, Bleed = proto.Bleed, Infection = proto.Infection,
            Heal = proto.Heal, Regrow = proto.Regrow, Blood = proto.Blood, Breathes = proto.Breathes,
            Systemic = proto.Systemic, Natural = proto.Natural, Heart = proto.Heart, Machine = proto.Machine,
        };

        return new RimBodyState(parts, species, (uint) _random.Next(1, int.MaxValue));
    }

    private static List<string>? Regions(TargetBodyPart? target)
    {
        if (target is not { } t || t == TargetBodyPart.All)
            return null;

        var list = new List<string>();
        void Check(TargetBodyPart flag, params string[] names)
        {
            if ((t & flag) != 0)
                list.AddRange(names);
        }

        Check(TargetBodyPart.Head, "Head", "Head", "Head", "Neck");
        Check(TargetBodyPart.Chest, "Chest", "Chest", "Chest", "Wings");
        Check(TargetBodyPart.Groin, "Groin", "Groin", "Groin", "Tail");
        Check(TargetBodyPart.LeftArm, "LArm");
        Check(TargetBodyPart.LeftHand, "LHand");
        Check(TargetBodyPart.RightArm, "RArm");
        Check(TargetBodyPart.RightHand, "RHand");
        Check(TargetBodyPart.LeftLeg, "LLeg");
        Check(TargetBodyPart.LeftFoot, "LFoot");
        Check(TargetBodyPart.RightLeg, "RLeg");
        Check(TargetBodyPart.RightFoot, "RFoot");
        return list.Count == 0 ? null : list;
    }

    private RimSide Side(EntityUid patient, EntityUid? origin)
    {
        if (origin is not { } from || from == patient || !Exists(from))
            return (RimSide) _random.Next(4);

        var offset = _transform.GetWorldPosition(from) - _transform.GetWorldPosition(patient);
        if (offset.LengthSquared() < 0.01f)
            return (RimSide) _random.Next(4);

        var direction = Vector2.Normalize(offset);
        var facing = _transform.GetWorldRotation(patient).ToWorldVec();
        var dot = Vector2.Dot(facing, direction);
        if (dot > 0.5f)
            return RimSide.Front;
        if (dot < -0.5f)
            return RimSide.Back;
        return facing.X * direction.Y - facing.Y * direction.X < 0 ? RimSide.Right : RimSide.Left;
    }

    private void OnDamage(Entity<RimBodyComponent> ent, ref RimDamageEvent args)
    {
        if (ent.Comp.State is not { } state)
            return;

        var regions = Regions(args.Target);
        var side = Side(ent, args.Origin);
        var hits = new List<RimHit>();
        var totalPositive = 0f;

        foreach (var (type, value) in args.Damage.DamageDict)
        {
            var amount = value.Float();
            if (amount > 0)
            {
                totalPositive += amount;
                hits.AddRange(state.Apply(type == "Structural" ? "Blunt" : type, amount, regions, side));
            }
            else if (amount < 0)
            {
                state.Heal(type, -amount);
            }
        }

        // Резкая травма запускает естественный выброс адреналина (смягчает первый болевой шок)
        if (totalPositive >= 12f && state.TriggerAcuteAdrenaline(totalPositive))
        {
            ent.Comp.SurgeCount++;
            _popup.PopupEntity(Loc.GetString("rim-popup-adrenaline-surge"), ent, ent, PopupType.Small);
        }

        React(ent, state, hits);
        state.CheckDeath();
        state.EvaluateDowned(0f);
        Sync(ent, state, args.Origin, args.Interrupts);
    }

    private void React(Entity<RimBodyComponent> ent, RimBodyState state, List<RimHit> hits)
    {
        var painful = 0f;
        var cracked = false;
        var lungs = false;
        string? broken = null;

        foreach (var hit in hits)
        {
            var part = state.Parts[hit.Part];
            painful = Math.Max(painful, hit.Severity);
            lungs |= part.Cavity is RimCavity.ThoraxRight or RimCavity.ThoraxLeft && part.Kind == RimKind.Organ;

            if (hit.Type == RimInjuryType.Fracture && !cracked)
            {
                cracked = true;
                broken = part.Name;
                if (part.Region is "LLeg" or "RLeg")
                    _stun.TryUpdateParalyzeDuration(ent.Owner, TimeSpan.FromSeconds(1.5));
            }

            if (part.Region is "LHand" or "RHand" or "LArm" or "RArm" && hit.Severity > 8
                && _random.Prob(Math.Min(0.4f, hit.Severity / 60f))
                && _hands.TryGetActiveItem(ent.Owner, out var held))
            {
                _hands.TryDrop(ent.Owner, held.Value);
            }

            if (part.Cavity == RimCavity.Skull && hit.Severity > 6)
            {
                _stun.TryUpdateStunDuration(ent.Owner, TimeSpan.FromSeconds(1.6));
                _recoil.KickCamera(ent, new Vector2(_random.NextFloat(-0.6f, 0.6f), _random.NextFloat(-0.6f, 0.6f)));
            }
        }

        if (broken != null)
            _audio.PlayPvs(CrackSound, ent);

        // В отключке / при остановке сердца персонаж не спамит крики и кашель
        var canReact = !_mobState.IsIncapacitated(ent) && !state.IsDowned && !state.Arrest && state.Consciousness >= 0.35f;
        if (lungs && canReact && (!_nextScream.TryGetValue(ent, out var nextCough) || _timing.CurTime >= nextCough))
        {
            _nextScream[ent] = _timing.CurTime + TimeSpan.FromSeconds(5);
            _chat.TryEmoteWithChat(ent, "Cough");
        }

        if (painful >= 8 && state.Species.Pain > 0.3f && canReact
            && (!_nextScream.TryGetValue(ent, out var next) || _timing.CurTime >= next))
        {
            _nextScream[ent] = _timing.CurTime + TimeSpan.FromSeconds(6);
            _chat.TryEmoteWithChat(ent, "Scream");
        }
    }

    private void Amputate(EntityUid uid, string region)
    {
        _audio.PlayPvs(SeverSound, uid);

        (BodyPartType, BodyPartSymmetry)? part = region switch
        {
            "LArm" => (BodyPartType.Arm, BodyPartSymmetry.Left),
            "RArm" => (BodyPartType.Arm, BodyPartSymmetry.Right),
            "LHand" => (BodyPartType.Hand, BodyPartSymmetry.Left),
            "RHand" => (BodyPartType.Hand, BodyPartSymmetry.Right),
            "LLeg" => (BodyPartType.Leg, BodyPartSymmetry.Left),
            "RLeg" => (BodyPartType.Leg, BodyPartSymmetry.Right),
            "LFoot" => (BodyPartType.Foot, BodyPartSymmetry.Left),
            "RFoot" => (BodyPartType.Foot, BodyPartSymmetry.Right),
            "Tail" => (BodyPartType.Tail, BodyPartSymmetry.None),
            _ => null,
        };

        if (part is not var (type, symmetry) || !TryComp<BodyComponent>(uid, out var body))
            return;

        var found = new List<EntityUid>();
        foreach (var (id, _) in _body.GetBodyChildrenOfType(uid, type, body, symmetry: symmetry))
            found.Add(id);

        foreach (var id in found)
        {
            if (TryComp<WoundableComponent>(id, out var woundable) && woundable.ParentWoundable is { } parent)
                _wounds.AmputateWoundable(parent, id, woundable);
        }
    }

    private void OnPartAdded(Entity<RimBodyComponent> ent, ref BodyPartAddedEvent args)
    {
        if (ent.Comp.State is not { } state)
            return;

        var side = args.Part.Comp.Symmetry == BodyPartSymmetry.Left ? "L" : "R";
        var region = args.Part.Comp.PartType switch
        {
            BodyPartType.Arm => side + "Arm",
            BodyPartType.Hand => side + "Hand",
            BodyPartType.Leg => side + "Leg",
            BodyPartType.Foot => side + "Foot",
            BodyPartType.Tail => "Tail",
            _ => null,
        };

        if (region == null)
            return;

        state.RestoreRegion(region);
        ent.Comp.Severed.Remove(region);
        Sync(ent, state);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        _accumulator += frameTime;
        if (_accumulator < 0.5f)
            return;
        var dt = _accumulator;
        _accumulator = 0;

        var query = EntityQueryEnumerator<RimBodyComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (comp.State is not { } state || state.Dead)
                continue;

            ReadBlood(uid, state);
            Nutrition(uid, state, dt);

            var rhythm = state.Rhythm;
            var shock = state.Shock;
            state.Tick(TimeFor(uid, dt));
            WriteBlood(uid, state);
            Symptoms((uid, comp), state, rhythm, shock);
            Sync((uid, comp), state);
        }

        UpdateViewers();
    }

    private float TimeFor(EntityUid uid, float dt)
    {
        var metabolism = new GetMetabolicMultiplierEvent();
        RaiseLocalEvent(uid, ref metabolism);
        var step = Math.Min(dt / Math.Max(0.01f, metabolism.Multiplier), dt * 3);
        return HasComp<InsideCryoPodComponent>(uid) ? step * 0.25f : step;
    }

    private void OnZombified(Entity<RimBodyComponent> ent, ref EntityZombifiedEvent args)
    {
        RemCompDeferred<RimBodyComponent>(ent);
    }

    private void ReadBlood(EntityUid uid, RimBodyState state)
    {
        if (state.Species.Blood && TryComp<BloodstreamComponent>(uid, out var blood))
            state.BloodLevel = Math.Clamp(_blood.GetBloodLevel((uid, blood)) - state.InternalBlood, 0, 1);
    }

    private void WriteBlood(EntityUid uid, RimBodyState state)
    {
        if (state.PendingLossMl < MlPerUnit * 0.5f || !TryComp<BloodstreamComponent>(uid, out var blood))
            return;

        _blood.TryModifyBloodLevel((uid, blood), Content.Goobstation.Maths.FixedPoint.FixedPoint2.New(-state.PendingLossMl / MlPerUnit));
        state.PendingLossMl = 0;
    }

    private void Nutrition(EntityUid uid, RimBodyState state, float dt)
    {
        if (!TryComp<HungerComponent>(uid, out var hunger))
            return;

        var gut = state.Capacity(RimCap.Digestion) * (0.4f + 0.6f * state.Capacity(RimCap.Eating));
        state.Nutrition = Math.Clamp(_hunger.GetHunger(hunger) / 100f, 0, 1) * (0.3f + 0.7f * gut);
        if (gut < 0.95f)
            _hunger.ModifyHunger(uid, -(1 - gut) * 0.25f * dt, hunger);
    }

    private void Symptoms(Entity<RimBodyComponent> ent, RimBodyState state, RimRhythm rhythm, RimShock shock)
    {
        if (rhythm == RimRhythm.Sinus && state.Rhythm != RimRhythm.Sinus)
            _popup.PopupEntity(Loc.GetString("rim-popup-arrest"), ent, PopupType.LargeCaution);
        if (shock == RimShock.None && state.Shock != RimShock.None && !state.Arrest)
            _popup.PopupEntity(Loc.GetString("rim-popup-shock"), ent, PopupType.MediumCaution);
        if (state.Arrest)
            return;

        // Дрожь при переохлаждении, ВЧД или тяжёлом болевом предкрите
        if ((state.Temperature < 35 && !state.Species.Machine || state.IntracranialPressure > 40 || state.Pain > 0.72f)
            && _random.Prob(0.14f))
        {
            _jitter.DoJitter(ent, TimeSpan.FromSeconds(1.2), true, 6f, 4f);
        }

        if (state.SpO2 < 0.85f && _random.Prob(0.06f)
            && (!_nextScream.TryGetValue(ent, out var nextGasp) || _timing.CurTime >= nextGasp))
        {
            _nextScream[ent] = _timing.CurTime + TimeSpan.FromSeconds(7);
            _chat.TryEmoteWithChat(ent, "Gasp");
        }

        var grip = state.Manipulation;
        if (!state.IsDowned && grip < 0.45f && _random.Prob((0.45f - grip) * 0.08f) && _hands.TryGetActiveItem(ent.Owner, out var held))
        {
            _hands.TryDrop(ent.Owner, held.Value);
            _popup.PopupEntity(Loc.GetString("rim-popup-grip"), ent, ent);
        }
    }

    private void Sync(Entity<RimBodyComponent> ent, RimBodyState state, EntityUid? origin = null, bool interrupts = false)
    {
        var comp = ent.Comp;
        state.EvaluateDowned(0f);

        var desired = state.Dead ? MobState.Dead : state.Downed || state.Arrest ? MobState.Critical : MobState.Alive;

        for (var p = 0; p < state.Parts.Length; p++)
        {
            var part = state.Parts[p];
            if (part.Sever && part.Seg == 0 && state.IsMissing(p) && comp.Severed.Add(part.Region))
                Amputate(ent, part.Region);
        }

        var collapsedNow = false;

        if (!_mobState.IsDead(ent) || state.Dead)
        {
            if (desired == MobState.Critical && !_mobState.IsCritical(ent))
            {
                collapsedNow = true;
                comp.CollapseCount++;

                // Физичный момент падения: тяжёлый удар камеры, звук падения и выпадение предмета при обмороке
                _recoil.KickCamera(ent, new Vector2(_random.NextFloat(-0.55f, 0.55f), -1.15f));
                _audio.PlayPvs(
                    CollapseSound,
                    ent,
                    AudioParams.Default.WithVolume(-0.5f).WithPitchScale(_random.NextFloat(0.90f, 1.08f)));

                if ((state.Consciousness < 0.28f || state.Arrest) && _hands.TryGetActiveItem(ent.Owner, out var activeItem))
                    _hands.TryDrop(ent.Owner, activeItem.Value);

                var msgKey = state.Arrest
                    ? "rim-popup-arrest"
                    : state.DownedByPain
                        ? "rim-popup-pain-downed"
                        : "rim-popup-downed";

                _popup.PopupEntity(Loc.GetString(msgKey), ent, PopupType.LargeCaution);
            }

            _syncingMobState = true;
            try
            {
                _mobState.ChangeMobState(ent, desired, origin: origin);
            }
            finally
            {
                _syncingMobState = false;
            }
        }

        var moving = state.Moving;
        var speed = Math.Clamp(moving, 0.2f, 1f);
        if (moving < 0.15f && desired == MobState.Alive)
            _standing.Down(ent, dropHeldItems: false);

        var speedChanged = MathF.Abs(speed - comp.Speed) > 0.02f;
        var pain = state.Pain;
        var consciousness = state.Consciousness;
        var sight = state.Capacity(RimCap.Sight);
        var hearing = state.Capacity(RimCap.Hearing);
        var blood = state.EffectiveBlood;
        var spo2 = state.SpO2;
        var hr = state.HeartRate;
        var adrenaline = state.Adrenaline;
        var shock = state.Shock;
        var arrest = state.Arrest;
        var downedByPain = state.DownedByPain;

        if (collapsedNow || speedChanged
            || MathF.Abs(pain - comp.Pain) > 0.015f
            || MathF.Abs(hearing - comp.Hearing) > 0.02f
            || MathF.Abs(consciousness - comp.Consciousness) > 0.015f
            || MathF.Abs(sight - comp.Sight) > 0.02f
            || MathF.Abs(blood - comp.Blood) > 0.02f
            || MathF.Abs(spo2 - comp.SpO2) > 0.02f
            || MathF.Abs(hr - comp.HeartRate) > 3f
            || MathF.Abs(adrenaline - comp.Adrenaline) > 0.02f
            || shock != comp.Shock
            || arrest != comp.Arrest
            || downedByPain != comp.DownedByPain)
        {
            comp.Speed = speed;
            comp.Pain = pain;
            comp.Consciousness = consciousness;
            comp.Sight = sight;
            comp.Hearing = hearing;
            comp.Blood = blood;
            comp.SpO2 = spo2;
            comp.HeartRate = hr;
            comp.Adrenaline = adrenaline;
            comp.Shock = shock;
            comp.Arrest = arrest;
            comp.DownedByPain = downedByPain;
            Dirty(ent);

            if (speedChanged)
                _movement.RefreshMovementSpeedModifiers(ent);
        }

        if (TryComp<DamageableComponent>(ent, out var damageable))
            _damageable.RimMirror((ent, damageable), Totals(state), origin, interrupts);
    }

    private static Dictionary<string, float> Totals(RimBodyState state)
    {
        var totals = new Dictionary<string, float>
        {
            ["Asphyxiation"] = Math.Max(state.AirDeficit * 60, state.BrainHypoxia * 100),
            ["Poison"] = state.Toxin * 100,
            ["Radiation"] = state.Radiation * 100,
            ["Cellular"] = state.Cellular * 100,
            ["Bloodloss"] = state.Species.Blood ? Math.Clamp(1 - state.BloodLevel, 0, 1) * 100 : 0,
        };

        foreach (var injury in state.Injuries)
        {
            var type = injury.Type switch
            {
                RimInjuryType.Cut or RimInjuryType.Incision => "Slash",
                RimInjuryType.Stab => "Piercing",
                RimInjuryType.Burn => "Heat",
                RimInjuryType.Frostbite => "Cold",
                RimInjuryType.Electric => "Shock",
                RimInjuryType.Chemical => "Caustic",
                _ => "Blunt",
            };
            totals.TryGetValue(type, out var sum);
            totals[type] = sum + injury.Severity * injury.Weight;
        }

        return totals;
    }

    private void OnRejuvenate(Entity<RimBodyComponent> ent, ref RejuvenateEvent args)
    {
        if (ent.Comp.State is not { } state)
            return;

        state.Reset();
        ent.Comp.Severed.Clear();
        _syncingMobState = true;
        try
        {
            _mobState.ChangeMobState(ent, MobState.Alive);
        }
        finally
        {
            _syncingMobState = false;
        }
        Sync(ent, state);
    }

    private void OnMobStateChanged(Entity<RimBodyComponent> ent, ref MobStateChangedEvent args)
    {
        if (_syncingMobState || ent.Comp.State is not { } state)
            return;

        if (args.OldMobState == MobState.Dead && args.NewMobState != MobState.Dead)
        {
            state.Revive();
            return;
        }

        // Совместимость с «Волевым рывком» / Second Wind: если внешняя система подняла моба из крита,
        // даём ему окно воли и всплеск адреналина, чтобы _Rim не уронил его обратно на следующем тике!
        if (args.OldMobState == MobState.Critical && args.NewMobState == MobState.Alive && !state.Dead && !state.Arrest)
        {
            state.GrantWillpowerSurge(8f);
            ent.Comp.SurgeCount++;
            ent.Comp.Adrenaline = state.Adrenaline;
            Dirty(ent);
            _recoil.KickCamera(ent, new Vector2(0f, 0.45f));
            _popup.PopupEntity(Loc.GetString("rim-popup-willpower-surge"), ent, ent, PopupType.Medium);
        }
    }

    private void OnSpeak(Entity<RimBodyComponent> ent, ref SpeakAttemptEvent args)
    {
        if (ent.Comp.State is { } state && state.Capacity(RimCap.Speech) < 0.15f)
            args.Cancel();
    }
}