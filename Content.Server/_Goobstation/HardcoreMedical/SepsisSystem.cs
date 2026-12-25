using Content.Shared._Goobstation.HardcoreMedical;
using Content.Server.Body.Systems;
using Content.Server.Damage.Systems;
using Content.Shared.Body.Components;
using Content.Shared.Body.Part;
using Content.Shared.Chemistry.Components;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.DoAfter;
using Content.Shared.Drunk;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Systems;
using Content.Shared.Nutrition.Components;
using Content.Shared.Nutrition.EntitySystems;
using Content.Shared.Popups;
using Content.Shared.Stunnable;
using Content.Shared.Tools.Components;
using Robust.Shared.Configuration;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Goobstation.HardcoreMedical;

public sealed partial class SepsisSystem : EntitySystem
{
    [Dependency] IConfigurationManager _cfg = default!;
    [Dependency] IGameTiming _timing = default!;
    [Dependency] IRobustRandom _random = default!;
    [Dependency] DamageableSystem _damageable = default!;
    [Dependency] BloodstreamSystem _blood = default!;
    [Dependency] BodySystem _body = default!;
    [Dependency] SharedPopupSystem _popup = default!;
    [Dependency] SharedDoAfterSystem _doAfter = default!;
    [Dependency] SharedStunSystem _stun = default!;
    [Dependency] MobStateSystem _mob = default!;
    [Dependency] SharedHandsSystem _hands = default!;
    [Dependency] SharedDrunkSystem _drunk = default!;
    [Dependency] ThirstSystem _thirst = default!;
    [Dependency] MovementSpeedModifierSystem _speed = default!;

    private static readonly string[] InfectiousAttackers = { "Xeno", "Rat", "Mouse", "Spider", "Snake", "Dragon", "Lizard" };
    private static readonly string[] DirtyDressings = { "Rag", "Towel", "Cloth", "Bedsheet" };
    private static readonly string[] CuttingTools = { "Saw", "Axe", "Cleaver", "Chainsaw" };
    private static readonly string[] CauteryTools = { "Soldering", "Cautery", "Welder" };

    private TimeSpan _next;

    public override void Initialize()
    {
        SubscribeLocalEvent<BloodstreamComponent, InteractUsingEvent>(OnDirtyDressing);
        SubscribeLocalEvent<SepsisComponent, InteractUsingEvent>(OnTreat);
        SubscribeLocalEvent<SepsisComponent, AmputationDoAfterEvent>(OnAmputated);
        SubscribeLocalEvent<SepsisComponent, CauterizeDoAfterEvent>(OnCauterized);
        SubscribeLocalEvent<SepsisComponent, RefreshMovementSpeedModifiersEvent>(OnSpeed);
        SubscribeLocalEvent<SepsisComponent, ComponentShutdown>((u, _, _) => _speed.RefreshMovementSpeedModifiers(u));
    }

    private string IdOf(EntityUid e) => MetaData(e).EntityPrototype?.ID ?? string.Empty;

    // ---- sources of infection ----
    public void OnDamageDealt(EntityUid uid, DamageChangedEvent args)
    {
        if (!_cfg.GetCVar(HardMedCVars.Enabled) || !args.DamageIncreased || args.Origin is not { } origin || args.DamageDelta is not { } d) return;
        if (!HardMedHelpers.TryGetDamageBody(EntityManager, uid, out var body, out _, out var aggregate)) return;
        if (aggregate || HasComp<SepsisComponent>(body)) return; // per-part events cover complex bodies
        if (d.DamageDict.GetValueOrDefault("Slash").Float() + d.DamageDict.GetValueOrDefault("Piercing").Float() < 3f) return;
        if (HardMedHelpers.IdHas(IdOf(origin), InfectiousAttackers) && _random.Prob(0.5f))
            Infect(body);
    }

    private void OnDirtyDressing(EntityUid uid, BloodstreamComponent blood, InteractUsingEvent args)
    {
        if (args.Handled || blood.BleedAmount <= 0f || !HardMedHelpers.IdHas(IdOf(args.Used), DirtyDressings)) return;
        args.Handled = true;
        _blood.TryModifyBleedAmount(uid, -0.5f);
        _popup.PopupEntity(Loc.GetString("hardmed-sepsis-rag"), uid, args.User);
        if (_random.Prob(0.7f)) Infect(uid, silent: true);
    }

    public void Infect(EntityUid uid, bool silent = false)
    {
        if (HasComp<SepsisComponent>(uid)) return;
        var c = EnsureComp<SepsisComponent>(uid);
        c.Start = _timing.CurTime;
        c.DeathSeconds = _cfg.GetCVar(HardMedCVars.SepsisSeconds);
        c.Limb = _random.Prob(0.5f) ? BodyPartType.Arm : BodyPartType.Leg;
        if (!silent) _popup.PopupEntity(Loc.GetString("hardmed-sepsis-start"), uid, uid, PopupType.MediumCaution);
    }

    // ---- field amputation + cautery ----
    private void OnTreat(EntityUid uid, SepsisComponent c, InteractUsingEvent args)
    {
        if (args.Handled) return;
        var id = IdOf(args.Used);

        if (!c.Amputated && !c.LimbLost && HardMedHelpers.IdHas(id, CuttingTools))
        {
            args.Handled = true;
            _popup.PopupEntity(Loc.GetString("hardmed-sepsis-saw-begin"), uid, args.User, PopupType.MediumCaution);
            _doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, args.User, 8f, new AmputationDoAfterEvent(), uid, uid, args.Used)
            { BreakOnMove = true, BreakOnDamage = true, NeedHand = true });
        }
        else if (c.Amputated && HardMedHelpers.IdHas(id, CauteryTools))
        {
            if (TryComp<WelderComponent>(args.Used, out var w) && !w.Enabled)
            {
                _popup.PopupEntity(Loc.GetString("hardmed-sepsis-light-welder"), uid, args.User);
                return;
            }
            args.Handled = true;
            _popup.PopupEntity(Loc.GetString("hardmed-sepsis-cautery-begin"), uid, args.User, PopupType.MediumCaution);
            _doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, args.User, 4f, new CauterizeDoAfterEvent(), uid, uid, args.Used)
            { BreakOnMove = true, BreakOnDamage = true, NeedHand = true });
        }
    }

    private void OnAmputated(EntityUid uid, SepsisComponent c, AmputationDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled) return;
        args.Handled = true;

        if (c.Stage >= 2)
        {
            _popup.PopupEntity(Loc.GetString("hardmed-sepsis-too-late"), uid, args.User, PopupType.MediumCaution);
            return;
        }

        RemoveLimb(uid, c.Limb);
        c.Amputated = true;
        c.StumpDeadline = _timing.CurTime + TimeSpan.FromSeconds(75);
        _blood.TryModifyBleedAmount(uid, 4f);
        _stun.TryAddParalyzeDuration(uid, TimeSpan.FromSeconds(6));
        _popup.PopupEntity(Loc.GetString("hardmed-sepsis-amputated"), uid, args.User, PopupType.LargeCaution);
    }

    private void OnCauterized(EntityUid uid, SepsisComponent c, CauterizeDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled) return;
        args.Handled = true;
        var burn = new DamageSpecifier();
        burn.DamageDict["Heat"] = 10;
        _damageable.TryChangeDamage(uid, burn, true);
        _blood.TryModifyBleedAmount(uid, -10f);
        RemComp<SepsisComponent>(uid);
        _popup.PopupEntity(Loc.GetString("hardmed-sepsis-cured-stump"), uid, args.User, PopupType.Medium);
    }

    private void RemoveLimb(EntityUid uid, BodyPartType type)
    {
        foreach (var (part, _) in _body.GetBodyChildrenOfType(uid, type))
        {
            _body.TryDetachPart(part);
            return;
        }
        var fallback = new DamageSpecifier();
        fallback.DamageDict["Slash"] = 25;
        _damageable.TryChangeDamage(uid, fallback, true);
    }

    private void OnSpeed(EntityUid uid, SepsisComponent c, RefreshMovementSpeedModifiersEvent args)
    {
        if (c.Stage == 1) args.ModifySpeed(0.7f);
        else if (c.Stage >= 2) args.ModifySpeed(0.5f);
    }

    // ---- progression ----
    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;
        if (now < _next) return;
        _next = now + TimeSpan.FromSeconds(1);

        var q = EntityQueryEnumerator<SepsisComponent>();
        while (q.MoveNext(out var uid, out var c))
        {
            if (!_mob.IsAlive(uid)) continue;

            // Stage boundaries scale with the configured total time (default 300s: 90 / 210 / 300).
            var necrosisAt = c.DeathSeconds * 0.30f;
            var shockAt = c.DeathSeconds * 0.70f;

            // Medicine (Lacerinol): slows the infection, cures it outright before shock.
            var abx = TryComp<BloodstreamComponent>(uid, out var bs) && bs.BloodSolution is { } bloodSol
                ? bloodSol.Comp.Solution.GetTotalPrototypeQuantity("Lacerinol").Float()
                : 0f;
            if (abx >= 5f && c.Stage < 2)
            {
                RemComp<SepsisComponent>(uid);
                _popup.PopupEntity(Loc.GetString("hardmed-sepsis-cured-abx"), uid, uid);
                continue;
            }
            if (abx > 0f) c.Start += TimeSpan.FromSeconds(0.6);

            // Un-cauterized stump bleeds; if left too long the infection climbs higher.
            if (c.Amputated)
            {
                _blood.TryModifyBleedAmount(uid, 0.3f);
                if (now > c.StumpDeadline)
                {
                    c.Amputated = false;
                    c.Start -= TimeSpan.FromSeconds(shockAt);
                    _popup.PopupEntity(Loc.GetString("hardmed-sepsis-climbed"), uid, uid, PopupType.LargeCaution);
                }
            }

            var t = (float) (now - c.Start).TotalSeconds;
            var stage = t < necrosisAt ? 0 : t < shockAt ? 1 : 2;
            if (stage != c.Stage) { c.Stage = stage; _speed.RefreshMovementSpeedModifiers(uid); }

            switch (stage)
            {
                case 0: // fever
                    if (_random.Prob(0.12f))
                    {
                        _drunk.TryApplyDrunkenness(uid, TimeSpan.FromSeconds(3));
                        if (TryComp<ThirstComponent>(uid, out var th)) _thirst.ModifyThirst(uid, th, -3f);
                        _popup.PopupEntity(Loc.GetString("hardmed-sepsis-fever"), uid, uid);
                    }
                    break;

                case 1: // necrosis
                    if (_random.Prob(0.07f))
                    {
                        var held = _hands.GetActiveItem(uid);
                        if (held != null && _hands.TryDrop(uid, held.Value, checkActionBlocker: false))
                            _popup.PopupEntity(Loc.GetString("hardmed-sepsis-drop"), uid, uid, PopupType.MediumCaution);
                    }
                    if (_random.Prob(0.10f)) _drunk.TryApplyDrunkenness(uid, TimeSpan.FromSeconds(4));
                    break;

                default: // septic shock
                    if (!c.LimbLost && !c.Amputated)
                    {
                        c.LimbLost = true;
                        RemoveLimb(uid, c.Limb);
                        _blood.TryModifyBleedAmount(uid, 3f);
                        _stun.TryAddParalyzeDuration(uid, TimeSpan.FromSeconds(5));
                        _popup.PopupEntity(Loc.GetString("hardmed-sepsis-limb-fell"), uid, uid, PopupType.LargeCaution);
                    }
                    _drunk.TryApplyDrunkenness(uid, TimeSpan.FromSeconds(6)); // delirium
                    var tox = new DamageSpecifier();
                    tox.DamageDict["Poison"] = 0.5f;
                    _damageable.TryChangeDamage(uid, tox, true);
                    if (_random.Prob(0.12f)) _popup.PopupEntity(Loc.GetString("hardmed-sepsis-delirium"), uid, uid, PopupType.MediumCaution);
                    break;
            }

            if (t >= c.DeathSeconds)
            {
                var heart = new DamageSpecifier();
                heart.DamageDict["Asphyxiation"] = 400;
                _damageable.TryChangeDamage(uid, heart, true);
                _popup.PopupEntity(Loc.GetString("hardmed-sepsis-heart"), uid, uid, PopupType.LargeCaution);
            }
        }
    }
}
