using Content.Shared._Goobstation.HardcoreMedical;
using Content.Server.Body.Systems;
using Content.Server.Damage.Systems;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Popups;
using Content.Shared.Stunnable;
using Robust.Shared.Configuration;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Goobstation.HardcoreMedical;

public sealed partial class FractureSystem : EntitySystem
{
    [Dependency] IConfigurationManager _cfg = default!;
    [Dependency] IGameTiming _timing = default!;
    [Dependency] IRobustRandom _random = default!;
    [Dependency] DamageableSystem _damageable = default!;
    [Dependency] StaminaSystem _stamina = default!;
    [Dependency] BloodstreamSystem _blood = default!;
    [Dependency] SharedPopupSystem _popup = default!;
    [Dependency] SharedStunSystem _stun = default!;
    [Dependency] MobStateSystem _mob = default!;
    [Dependency] MovementSpeedModifierSystem _speed = default!;

    private static readonly string[] SplintIds = { "BoneGel", "Splint" };
    private TimeSpan _next;

    public override void Initialize()
    {
        SubscribeLocalEvent<FracturedLegComponent, ComponentStartup>((u, _, _) => _speed.RefreshMovementSpeedModifiers(u));
        SubscribeLocalEvent<FracturedLegComponent, ComponentShutdown>((u, _, _) => _speed.RefreshMovementSpeedModifiers(u));
        SubscribeLocalEvent<FracturedLegComponent, RefreshMovementSpeedModifiersEvent>((_, c, a) => a.ModifySpeed(c.SpeedMultiplier));
        SubscribeLocalEvent<FracturedLegComponent, InteractUsingEvent>(OnSplint);
    }

    public void OnDamageDealt(EntityUid uid, DamageChangedEvent args)
    {
        if (!_cfg.GetCVar(HardMedCVars.Enabled) || !args.DamageIncreased || args.DamageDelta is not { } d) return;
        if (!HardMedHelpers.TryGetDamageBody(EntityManager, uid, out var body, out var part, out var aggregate)) return;
        if (aggregate || HasComp<FracturedLegComponent>(body)) return; // whole-body deltas can't be attributed to a leg
        if (!HardMedHelpers.HitsLeg(part)) return;

        if (d.DamageDict.GetValueOrDefault("Blunt").Float() >= 25f && _random.Prob(_cfg.GetCVar(HardMedCVars.FractureChance)))
            Break(body);
    }

    public void Break(EntityUid uid)
    {
        if (HasComp<FracturedLegComponent>(uid)) return;
        EnsureComp<FracturedLegComponent>(uid);
        _popup.PopupEntity(Loc.GetString("hardmed-frac-break"), uid, uid, PopupType.LargeCaution);
    }

    private void OnSplint(EntityUid uid, FracturedLegComponent c, InteractUsingEvent args)
    {
        if (args.Handled || !HardMedHelpers.IdHas(MetaData(args.Used).EntityPrototype?.ID ?? "", SplintIds)) return;
        args.Handled = true;
        RemComp<FracturedLegComponent>(uid);
        _popup.PopupEntity(Loc.GetString("hardmed-frac-fixed"), uid, args.User);
    }

    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;
        if (now < _next) return;
        _next = now + TimeSpan.FromMilliseconds(250);

        var q = EntityQueryEnumerator<FracturedLegComponent, InputMoverComponent>();
        while (q.MoveNext(out var uid, out var c, out var mover))
        {
            if (now < c.NextBurst || !_mob.IsAlive(uid)) continue;
            if (mover.HeldMoveButtons == default || !mover.Sprinting) continue; // only when actually running

            c.NextBurst = now + TimeSpan.FromSeconds(c.BurstCooldownSeconds);

            var dmg = new DamageSpecifier();
            dmg.DamageDict["Piercing"] = 6;
            dmg.DamageDict["Blunt"] = 6;
            _damageable.TryChangeDamage(uid, dmg, true);
            _blood.TryModifyBleedAmount(uid, 3f);                  // blood fountain
            _stamina.TakeStaminaDamage(uid, 60f, visual: false);
            _stun.TryAddParalyzeDuration(uid, TimeSpan.FromSeconds(3)); // pain shock
            _popup.PopupEntity(Loc.GetString("hardmed-frac-burst"), uid, uid, PopupType.LargeCaution);
        }
    }
}
