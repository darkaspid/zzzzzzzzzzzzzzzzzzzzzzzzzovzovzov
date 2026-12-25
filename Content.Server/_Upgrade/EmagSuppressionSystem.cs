// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Stunnable.Components;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Emag.Components;
using Content.Shared.Emag.Systems;
using Content.Shared.Flash;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Popups;
using Content.Shared.Projectiles;
using Content.Shared.Stunnable;
using Content.Shared.Tag;
using Content.Shared.Throwing;
using Content.Shared.Weapons.Ranged.Systems;
using Content.Shared._Shitcode.Weapons.Misc;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Upgrade;

/// <summary>
/// Подавляющие средства СБ при взломе емагом.
/// Предметы с <see cref="EmagSuppressionComponent"/> можно взломать емагом:
/// они получают <see cref="EmaggedComponent"/> и усиленные эффекты —
/// дополнительный стан/нокдаун/урон/замедление, цепная молния и «электризация» баррикад.
/// Для оружия метка передаётся на снаряд через стрелка (<see cref="EmagSuppressedShotComponent"/>).
/// </summary>
public sealed partial class EmagSuppressionSystem : EntitySystem
{
    [Dependency] IGameTiming _timing = default!;
    [Dependency] IRobustRandom _rng = default!;
    [Dependency] EntityLookupSystem _lookup = default!;
    [Dependency] SharedAudioSystem _audio = default!;
    [Dependency] SharedPopupSystem _popup = default!;
    [Dependency] SharedStunSystem _stun = default!;
    [Dependency] DamageableSystem _damage = default!;
    [Dependency] TagSystem _tag = default!;
    [Dependency] MovementModStatusSystem _movementMod = default!;

    public override void Initialize()
    {
        base.Initialize();

        // взлом предмета емагом
        SubscribeLocalEvent<EmagSuppressionComponent, GotEmaggedEvent>(OnGotEmagged);

        // вспышки: граната/пейлоад/пуля-вспышка и ручная вспышка (в руках)
        SubscribeLocalEvent<EmagSuppressionComponent, AreaFlashEvent>(OnAreaFlash);
        SubscribeLocalEvent<EmagSuppressionComponent, AfterFlashedEvent>(OnAfterFlashed);

        // метательное и миликонтактное применение
        SubscribeLocalEvent<EmagSuppressionComponent, ThrowDoHitEvent>(OnThrowHit);
        SubscribeLocalEvent<EmagSuppressionComponent, ProjectileHitEvent>(OnProjectileHit);
        SubscribeLocalEvent<EmagSuppressionComponent, StaminaDamageMeleeHitEvent>(OnMeleeHit);

        // оружие: метка на стрелке -> бонусы снаряду при попадании
        SubscribeLocalEvent<EmagSuppressionComponent, GunShotEvent>(OnGunShot);
        SubscribeLocalEvent<ProjectileHitEvent>(OnAnyProjectileHit);
    }

    private bool IsEmagged(EntityUid uid)
    {
        return TryComp<EmaggedComponent>(uid, out var ec) && ec.EmagType != EmagType.None;
    }

    private void OnGotEmagged(Entity<EmagSuppressionComponent> ent, ref GotEmaggedEvent args)
    {
        args.Handled = true;

        // взломанная вспышка игнорирует всю защиту от вспышек (беруши, визоры, импланты)
        _tag.AddTag(ent.Owner, SharedFlashSystem.IgnoreResistancesTag);

        if (ent.Comp.ElectrifyOnEmag)
            Electrify(ent.Owner);

        _popup.PopupEntity(Loc.GetString("upgrade-emag-suppression-success"), args.UserUid, args.UserUid);
        _audio.PlayPvs(new SoundPathSpecifier("/Audio/Effects/sparks2.ogg"), ent.Owner);
    }

    /// <summary>Баррикада становится «электрической»: станит и замедляет всех, кто в неё врезается.</summary>
    private void Electrify(EntityUid barricade)
    {
        var soc = EnsureComp<StunOnCollideComponent>(barricade);
        soc.FixtureID = "fix1";
        soc.StunAmount = TimeSpan.FromSeconds(2);
        soc.KnockdownAmount = TimeSpan.FromSeconds(1);
        soc.SlowdownAmount = TimeSpan.FromSeconds(6);
        soc.WalkSpeedModifier = 0.4f;
        soc.SprintSpeedModifier = 0.4f;
        soc.Refresh = true;
        soc.AutoStand = true;
        soc.Drop = false;
        Dirty(barricade, soc);

        _popup.PopupEntity(Loc.GetString("upgrade-emag-barricade-electrified"), barricade, barricade, PopupType.MediumCaution);
    }

    // ---------- Вспышки ----------

    private void OnAreaFlash(Entity<EmagSuppressionComponent> ent, ref AreaFlashEvent args)
    {
        if (!IsEmagged(ent.Owner))
            return;

        // масштабируем бонусы дистанцией, как обычная вспышка
        var factor = Math.Clamp(1f - args.Distance / MathF.Max(args.Range, 0.01f), 0.2f, 1f);
        ApplyBonuses(args.Target, ent.Comp, factor, ent.Owner);
        ChainLightning(args.Target, ent.Comp, ent.Owner);
    }

    private void OnAfterFlashed(Entity<EmagSuppressionComponent> ent, ref AfterFlashedEvent args)
    {
        if (!IsEmagged(ent.Owner) || args.Used != ent.Owner)
            return;

        ApplyBonuses(args.Target, ent.Comp, 1f, ent.Owner);
        ChainLightning(args.Target, ent.Comp, ent.Owner);
    }

    // ---------- Метательное / контактное применение ----------

    private void OnThrowHit(Entity<EmagSuppressionComponent> ent, ref ThrowDoHitEvent args)
    {
        if (!IsEmagged(ent.Owner))
            return;

        ApplyBonuses(args.Target, ent.Comp, 1f, ent.Owner);
        ChainLightning(args.Target, ent.Comp, ent.Owner);
    }

    private void OnProjectileHit(Entity<EmagSuppressionComponent> ent, ref ProjectileHitEvent args)
    {
        if (!IsEmagged(ent.Owner))
            return;

        ApplyBonuses(args.Target, ent.Comp, 1f, ent.Owner);
        ChainLightning(args.Target, ent.Comp, ent.Owner);
    }

    private void OnMeleeHit(Entity<EmagSuppressionComponent> ent, ref StaminaDamageMeleeHitEvent args)
    {
        if (!IsEmagged(ent.Owner) || args.HitEntities.Count == 0)
            return;

        foreach (var (hit, _) in args.HitEntities)
        {
            ApplyBonuses(hit, ent.Comp, 1f, ent.Owner);
            ChainLightning(hit, ent.Comp, ent.Owner);
        }
    }

    // ---------- Оружие: метка на стрелка ----------

    private void OnGunShot(Entity<EmagSuppressionComponent> ent, ref GunShotEvent args)
    {
        if (!IsEmagged(ent.Owner))
            return;

        var mark = EnsureComp<EmagSuppressedShotComponent>(args.User);
        mark.Gun = ent.Owner;
        mark.Until = _timing.CurTime + TimeSpan.FromSeconds(1.5f);
        Dirty(args.User, mark);
    }

    private void OnAnyProjectileHit(ref ProjectileHitEvent args)
    {
        var shooter = args.Shooter;
        if (shooter == null || !TryComp(shooter.Value, out EmagSuppressedShotComponent? mark))
            return;

        if (_timing.CurTime > mark.Until || !Exists(mark.Gun)
            || !TryComp(mark.Gun, out EmagSuppressionComponent? gunComp))
        {
            RemCompDeferred(shooter.Value, mark);
            return;
        }

        ApplyBonuses(args.Target, gunComp, 1f, mark.Gun);
        ChainLightning(args.Target, gunComp, mark.Gun);
    }

    // ---------- Общие эффекты ----------

    private void ApplyBonuses(EntityUid target, EmagSuppressionComponent comp, float scale, EntityUid source)
    {
        if (!TryComp<MobStateComponent>(target, out var mob) || mob.CurrentState is MobState.Dead or MobState.Invalid)
            return;

        if (comp.StunBonus > 0)
            _stun.TryUpdateStunDuration(target, TimeSpan.FromSeconds(comp.StunBonus * scale));

        if (comp.ParalyzeBonus > 0)
            _stun.TryUpdateParalyzeDuration(target, TimeSpan.FromSeconds(comp.ParalyzeBonus * scale));

        if (comp.KnockdownBonus > 0)
            _stun.TryKnockdown(target, TimeSpan.FromSeconds(comp.KnockdownBonus * scale), true);

        if (comp.DamageBonus > 0)
        {
            var dmg = new DamageSpecifier();
            dmg.DamageDict[comp.DamageType] = (int) Math.Round(comp.DamageBonus * scale);
            _damage.TryChangeDamage(target, dmg, origin: source);
        }

        if (comp.SlowTo >= 0)
        {
            _movementMod.TryUpdateMovementSpeedModDuration(
                target,
                MovementModStatusSystem.TaserSlowdown,
                TimeSpan.FromSeconds(comp.SlowDuration),
                comp.SlowTo,
                comp.SlowTo);
        }
    }

    /// <summary>Цепная молния: разряд перескакивает на ближайших живых мобов вокруг жертвы.</summary>
    private void ChainLightning(EntityUid target, EmagSuppressionComponent comp, EntityUid source)
    {
        if (comp.ChainRange <= 0 || comp.ChainDamage <= 0)
            return;

        var coords = Transform(target).Coordinates;
        var set = new HashSet<EntityUid>();
        _lookup.GetEntitiesInRange(coords, comp.ChainRange, set);

        var count = 0;
        foreach (var other in set)
        {
            if (other == target || count >= 2)
                continue;
            if (!TryComp<MobStateComponent>(other, out var mob) || mob.CurrentState is MobState.Dead or MobState.Invalid)
                continue;

            var dmg = new DamageSpecifier();
            dmg.DamageDict["Shock"] = (int) comp.ChainDamage;
            _damage.TryChangeDamage(other, dmg, origin: source);
            _stun.TryAddStunDuration(other, TimeSpan.FromSeconds(1.5));

            count++;
            if (_rng.Prob(0.5f))
                _audio.PlayPvs(new SoundPathSpecifier("/Audio/Effects/sparks2.ogg"), coords);
        }
    }
}
