using Content.Shared._Goobstation.HardcoreMedical;
using Content.Server.Body.Systems;
using Content.Server.Damage.Systems;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.DoAfter;
using Content.Shared.Interaction;
using Content.Shared.Kitchen.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Robust.Shared.Configuration;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Goobstation.HardcoreMedical;

public sealed partial class PneumothoraxSystem : EntitySystem
{
    [Dependency] IConfigurationManager _cfg = default!;
    [Dependency] IGameTiming _timing = default!;
    [Dependency] IRobustRandom _random = default!;
    [Dependency] DamageableSystem _damageable = default!;
    [Dependency] StaminaSystem _stamina = default!;
    [Dependency] BloodstreamSystem _blood = default!;
    [Dependency] SharedPopupSystem _popup = default!;
    [Dependency] SharedDoAfterSystem _doAfter = default!;
    [Dependency] MobStateSystem _mob = default!;

    private static readonly string[] TubeIds = { "Syringe", "Hypospray", "Straw", "Tube", "Pipe" };
    private TimeSpan _next;

    public override void Initialize()
    {
        SubscribeLocalEvent<PneumothoraxComponent, InteractUsingEvent>(OnInteractUsing);
        SubscribeLocalEvent<PneumothoraxComponent, PneumoIncisionDoAfterEvent>(OnIncision);
        SubscribeLocalEvent<PneumothoraxComponent, PneumoDrainDoAfterEvent>(OnDrain);
    }

    public void OnDamageDealt(EntityUid uid, DamageChangedEvent args)
    {
        if (!_cfg.GetCVar(HardMedCVars.Enabled) || !args.DamageIncreased || args.DamageDelta is not { } d) return;
        if (!HardMedHelpers.TryGetDamageBody(EntityManager, uid, out var body, out var part, out var aggregate)) return;
        if (HasComp<PneumothoraxComponent>(body) || !_mob.IsAlive(body)) return;

        var pierce = d.DamageDict.GetValueOrDefault("Piercing").Float();
        var blunt = d.DamageDict.GetValueOrDefault("Blunt").Float();
        var heat = d.DamageDict.GetValueOrDefault("Heat").Float();

        var chance = 0f;
        if (!aggregate && pierce >= 8f && HardMedHelpers.HitsChest(part))
            chance = _cfg.GetCVar(HardMedCVars.PneumoChance);                                        // bullet / shrapnel / stab to the chest
        else if ((aggregate || part is null) && args.Origin == null && blunt + heat >= 35f)
            chance = _cfg.GetCVar(HardMedCVars.BlastChance);                                         // blast wave (whole body)

        if (chance > 0f && _random.Prob(chance)) Start(body);
    }

    public void Start(EntityUid uid)
    {
        if (HasComp<PneumothoraxComponent>(uid)) return;
        var c = EnsureComp<PneumothoraxComponent>(uid);
        c.DeathSeconds = _cfg.GetCVar(HardMedCVars.PneumoSeconds);
        c.Deadline = _timing.CurTime + TimeSpan.FromSeconds(c.DeathSeconds);
        _popup.PopupEntity(Loc.GetString("hardmed-pneumo-start"), uid, uid, PopupType.LargeCaution);
    }

    private bool IsTube(EntityUid used) => HardMedHelpers.IdHas(MetaData(used).EntityPrototype?.ID ?? "", TubeIds);

    private void OnInteractUsing(EntityUid uid, PneumothoraxComponent c, InteractUsingEvent args)
    {
        if (args.Handled) return;

        if (!c.Incised && HasComp<SharpComponent>(args.Used))
        {
            args.Handled = true;
            _popup.PopupEntity(Loc.GetString("hardmed-pneumo-cut-begin"), uid, args.User);
            _doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, args.User, 5f, new PneumoIncisionDoAfterEvent(), uid, uid, args.Used)
            { BreakOnMove = true, BreakOnDamage = true, NeedHand = true });
        }
        else if (IsTube(args.Used))
        {
            args.Handled = true;
            if (!c.Incised)
            {
                _popup.PopupEntity(Loc.GetString("hardmed-pneumo-need-incision"), uid, args.User);
                return;
            }
            _popup.PopupEntity(Loc.GetString("hardmed-pneumo-tube-begin"), uid, args.User);
            _doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, args.User, 4f, new PneumoDrainDoAfterEvent(), uid, uid, args.Used)
            { BreakOnMove = true, BreakOnDamage = true, NeedHand = true });
        }
    }

    private void OnIncision(EntityUid uid, PneumothoraxComponent c, PneumoIncisionDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled) return;
        args.Handled = true;
        c.Incised = true;
        var dmg = new DamageSpecifier();
        dmg.DamageDict["Slash"] = 6;
        _damageable.TryChangeDamage(uid, dmg, true);
        _blood.TryModifyBleedAmount(uid, 1f);
        _popup.PopupEntity(Loc.GetString("hardmed-pneumo-incised"), uid, args.User);
    }

    private void OnDrain(EntityUid uid, PneumothoraxComponent c, PneumoDrainDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled) return;
        args.Handled = true;
        var heal = new DamageSpecifier();
        heal.DamageDict["Asphyxiation"] = -40;
        _damageable.TryChangeDamage(uid, heal, true);
        RemComp<PneumothoraxComponent>(uid);
        _popup.PopupEntity(Loc.GetString("hardmed-pneumo-drained"), uid, uid, PopupType.Medium);
    }

    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;
        if (now < _next) return;
        _next = now + TimeSpan.FromSeconds(1);

        var q = EntityQueryEnumerator<PneumothoraxComponent>();
        while (q.MoveNext(out var uid, out var c))
        {
            if (!_mob.IsAlive(uid)) continue;

            var left = (c.Deadline - now).TotalSeconds;
            var frac = (float) Math.Clamp(1.0 - left / c.DeathSeconds, 0.0, 1.0);

            _stamina.TakeStaminaDamage(uid, 100f, visual: false); // stamina pinned to zero

            var asph = new DamageSpecifier();
            asph.DamageDict["Asphyxiation"] = 0.6f + 1.6f * frac; // gets worse as time runs out
            _damageable.TryChangeDamage(uid, asph, true);

            if (_random.Prob(0.25f))
            {
                _blood.TryModifyBleedAmount(uid, 0.4f);
                _popup.PopupEntity(Loc.GetString(_random.Prob(0.5f) ? "hardmed-pneumo-cough-blood" : "hardmed-pneumo-gasp"), uid, uid, PopupType.MediumCaution);
            }

            if (left <= 0)
            {
                var kill = new DamageSpecifier();
                kill.DamageDict["Asphyxiation"] = 400;
                _damageable.TryChangeDamage(uid, kill, true);
            }
        }
    }
}
