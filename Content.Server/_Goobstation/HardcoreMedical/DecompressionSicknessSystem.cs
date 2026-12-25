using Content.Shared._Goobstation.HardcoreMedical;
using Content.Server.Atmos.Components;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Body.Systems;
using Content.Server.Damage.Systems;
using Content.Shared.Body.Components;
using Content.Shared.Chemistry.Components;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Drunk;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Humanoid;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Systems;
using Content.Shared.Popups;
using Content.Shared.Stunnable;
using Robust.Shared.Configuration;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Goobstation.HardcoreMedical;

public sealed partial class DecompressionSicknessSystem : EntitySystem
{
    [Dependency] IConfigurationManager _cfg = default!;
    [Dependency] IGameTiming _timing = default!;
    [Dependency] IRobustRandom _random = default!;
    [Dependency] DamageableSystem _damageable = default!;
    [Dependency] StaminaSystem _stamina = default!;
    [Dependency] SharedPopupSystem _popup = default!;
    [Dependency] SharedStunSystem _stun = default!;
    [Dependency] MobStateSystem _mob = default!;
    [Dependency] AtmosphereSystem _atmos = default!;
    [Dependency] SharedHandsSystem _hands = default!;
    [Dependency] SharedDrunkSystem _drunk = default!;
    [Dependency] MovementSpeedModifierSystem _speed = default!;

    private const float VacuumKpa = 20f;
    private const float WarmKpa = 60f;
    private const float HyperbaricKpa = 180f;
    private const float StrokeAt = 150f;     // strokes may begin
    private const float StrokeForced = 300f; // guaranteed if untreated

    private TimeSpan _next;

    public override void Initialize()
    {
        SubscribeLocalEvent<HumanoidAppearanceComponent, ComponentStartup>((u, _, _) => EnsureComp<DecompressionTrackerComponent>(u));
        SubscribeLocalEvent<DecompressionTrackerComponent, RefreshMovementSpeedModifiersEvent>(OnSpeed);
    }

    private void OnSpeed(EntityUid uid, DecompressionTrackerComponent c, RefreshMovementSpeedModifiersEvent args)
    {
        if (!c.Sick) return;
        var t = (float) Math.Clamp((_timing.CurTime - c.SickSince).TotalSeconds / 180.0, 0.0, 1.0);
        args.ModifySpeed(1f - 0.65f * t); // creeping limb paralysis
    }

    // BarotraumaComponent caches the wearer's pressure resistance from equipped gear
    // (updated by BarotraumaSystem on equip/unequip), so a low multiplier means sealed.
    private bool IsProtected(EntityUid uid) =>
        TryComp<BarotraumaComponent>(uid, out var b)
        && (b.HasImmunity || b.LowPressureMultiplier <= 0.5f);

    public void MakeSick(EntityUid uid)
    {
        var c = EnsureComp<DecompressionTrackerComponent>(uid);
        c.Sick = true;
        c.SickSince = _timing.CurTime;
        c.HyperbaricSeconds = 0;
        _popup.PopupEntity(Loc.GetString("hardmed-dcs-onset"), uid, uid, PopupType.LargeCaution);
    }

    public void Cure(EntityUid uid)
    {
        if (!TryComp<DecompressionTrackerComponent>(uid, out var c)) return;
        c.Sick = false;
        c.ExposedSeconds = 0;
        _speed.RefreshMovementSpeedModifiers(uid);
    }

    private float Dexalin(EntityUid uid) =>
        TryComp<BloodstreamComponent>(uid, out var bs) && bs.BloodSolution is { } sol
            ? sol.Comp.Solution.GetTotalPrototypeQuantity("DexalinPlus").Float()
            : 0f;

    public override void Update(float frameTime)
    {
        if (!_cfg.GetCVar(HardMedCVars.Enabled)) return;
        var now = _timing.CurTime;
        if (now < _next) return;
        _next = now + TimeSpan.FromSeconds(1);

        var minExposure = _cfg.GetCVar(HardMedCVars.DcsMinExposure);

        var q = EntityQueryEnumerator<DecompressionTrackerComponent>();
        while (q.MoveNext(out var uid, out var c))
        {
            if (!_mob.IsAlive(uid)) continue;

            var pressure = _atmos.GetContainingMixture(uid)?.Pressure ?? 0f;
            var prot = IsProtected(uid);

            if (!c.Sick)
            {
                if (!prot && pressure < VacuumKpa) c.ExposedSeconds++;
                else if (prot) c.ExposedSeconds = Math.Max(0, c.ExposedSeconds - 1);
                else if (pressure >= WarmKpa)
                {
                    if (c.ExposedSeconds >= minExposure) MakeSick(uid);
                    else c.ExposedSeconds = 0;
                }
                continue;
            }

            // Only a hyperbaric chamber re-dissolves the nitrogen.
            if (pressure >= HyperbaricKpa && ++c.HyperbaricSeconds >= 10)
            {
                Cure(uid);
                _popup.PopupEntity(Loc.GetString("hardmed-dcs-relief"), uid, uid, PopupType.Medium);
                continue;
            }

            // Dexalin Plus in the blood slows the progression (does not cure).
            if (Dexalin(uid) >= 3f) c.SickSince += TimeSpan.FromSeconds(0.5);

            var t = (float) (now - c.SickSince).TotalSeconds;

            if (_random.Prob(0.2f))
            {
                _stamina.TakeStaminaDamage(uid, 25f, visual: false);
                _popup.PopupEntity(Loc.GetString("hardmed-dcs-pain"), uid, uid, PopupType.MediumCaution);
            }
            if (_random.Prob(0.25f)) _drunk.TryApplyDrunkenness(uid, TimeSpan.FromSeconds(4)); // blur / disorientation
            if (t > 45f && _random.Prob(0.10f))
            {
                var held = _hands.GetActiveItem(uid);
                if (held != null && _hands.TryDrop(uid, held.Value, checkActionBlocker: false))
                    _popup.PopupEntity(Loc.GetString("hardmed-dcs-drop"), uid, uid);
            }
            if (t > 90f && _random.Prob(0.06f)) _stun.TryAddParalyzeDuration(uid, TimeSpan.FromSeconds(4));
            if (((int) t) % 5 == 0) _speed.RefreshMovementSpeedModifiers(uid);

            if (t >= StrokeAt && (t >= StrokeForced || _random.Prob((t - StrokeAt) / 600f)))
                Stroke(uid, c);
        }
    }

    private void Stroke(EntityUid uid, DecompressionTrackerComponent c)
    {
        Cure(uid);
        _popup.PopupEntity(Loc.GetString("hardmed-dcs-stroke"), uid, uid, PopupType.LargeCaution);
        _stun.TryAddParalyzeDuration(uid, TimeSpan.FromSeconds(45));
        var dmg = new DamageSpecifier();
        dmg.DamageDict["Asphyxiation"] = _random.Prob(_cfg.GetCVar(HardMedCVars.DcsStrokeFatal)) ? 300 : 70;
        dmg.DamageDict["Cellular"] = 40;
        _damageable.TryChangeDamage(uid, dmg, true);
    }
}
