using System.Numerics;
using System.Linq;
using Content.Server.Power.EntitySystems;
using Content.Shared._Upgrade;
using Content.Shared.Camera;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Emag.Systems;
using Content.Shared.Examine;
using Content.Shared.Interaction;
using Content.Shared.Item;
using Content.Shared.Maps;
using Content.Shared.Popups;
using Content.Shared.Explosion;
using Content.Shared.Explosion.EntitySystems;
using Content.Server.Explosion.EntitySystems;
using Content.Shared.Stunnable;
using Content.Shared.Tag;
using Content.Shared.Throwing;
using Content.Goobstation.Maths.FixedPoint;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Components;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Random;
using Robust.Shared.Timing;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._Upgrade;

/// <summary>
/// Звуковая пушка. Включил -> ствол доворачивается на ближайшую цель -> 5 с зарядки -> залп.
/// Радиус бесконечен, стены (до 5) глушат, в вакууме звука нет. Цели в переднем секторе ствола получают полный удар,
/// остальные — «обратную волну» (четверть эффекта). Без целей ствол медленно обводит горизонт.
/// Емаг: максимальная мощность, всё вокруг считается передним сектором, бьёт по всем кроме агентов Синдиката.
/// </summary>
public sealed partial class SonicCannonSystem : EntitySystem
{
    [Dependency] CrewTargetingSystem _crew = default!;
    [Dependency] UpgradableMachineSystem _upg = default!;
    [Dependency] IGameTiming _timing = default!;
    [Dependency] SharedAudioSystem _audio = default!;
    [Dependency] SharedPopupSystem _popup = default!;
    [Dependency] SharedAppearanceSystem _appearance = default!;
    [Dependency] PowerReceiverSystem _power = default!;
    [Dependency] SharedStunSystem _stun = default!;
    [Dependency] DamageableSystem _damage = default!;
    [Dependency] ThrowingSystem _throw = default!;
    [Dependency] SharedCameraRecoilSystem _recoil = default!;
    [Dependency] TagSystem _tag = default!;
    [Dependency] SharedTransformSystem _xform = default!;
    [Dependency] IRobustRandom _rng = default!;
    [Dependency] TurfSystem _turf = default!;
    [Dependency] SharedMapSystem _map = default!;
    [Dependency] ExplosionSystem _explosion = default!;
    [Dependency] IPrototypeManager _prototypes = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<SonicCannonComponent, ActivateInWorldEvent>(OnActivate);
        SubscribeLocalEvent<SonicCannonComponent, GotEmaggedEvent>(OnEmagged);
        SubscribeLocalEvent<SonicCannonComponent, ExaminedEvent>(OnExamined);
    }

    private int Budget(Entity<SonicCannonComponent> ent)
        => ent.Comp.AdminMode || _upg.Stats(ent).Has(UpgradeFlags.Piercing)
            ? int.MaxValue
            : (ent.Comp.Emagged ? ent.Comp.EmagWallBudget : ent.Comp.WallBudget);

    private void SetMode(EntityUid uid, UpgradeMachineMode m) => _appearance.SetData(uid, UpgradeMachineVisuals.Mode, m);
    private static UpgradeMachineMode IdleMode(SonicCannonComponent c) => c.Emagged ? UpgradeMachineMode.EmagIdle : UpgradeMachineMode.Idle;
    private float Efficiency(EntityUid uid) => _upg.Tempo(uid);

    private void OnActivate(Entity<SonicCannonComponent> ent, ref ActivateInWorldEvent args)
    {
        if (args.Handled || !args.Complex) return;
        args.Handled = true;

        if (ent.Comp.State != SonicState.Off)
        {
            ent.Comp.ManualOff = true;
            Shutdown(ent);
            _popup.PopupEntity("Звуковая пушка выключена.", ent, args.User);
            return;
        }
        if (!ent.Comp.AdminMode && !_upg.IsPowered(ent)) { _popup.PopupEntity("Нет питания.", ent, args.User); return; }
        ent.Comp.ManualOff = false;
        StartCharge(ent);
        _popup.PopupEntity("Звуковая пушка включена. Ствол наводится, заряд пошёл…", ent, args.User, PopupType.MediumCaution);
    }

    private void OnEmagged(Entity<SonicCannonComponent> ent, ref GotEmaggedEvent args)
    {
        if (ent.Comp.Emagged) return;
        ent.Comp.Emagged = true;
        args.Handled = true;
        Spawn("EffectSparks", Transform(ent).Coordinates);
        if (ent.Comp.State == SonicState.Cooldown) SetMode(ent, UpgradeMachineMode.EmagIdle);
        else if (ent.Comp.State == SonicState.Charging) SetMode(ent, UpgradeMachineMode.EmagCharging);
        _popup.PopupEntity("Ограничители мощности сожжены!", ent, PopupType.LargeCaution);
    }

    private void Shutdown(Entity<SonicCannonComponent> ent)
    {
        ent.Comp.State = SonicState.Off;
        ent.Comp.FlashUntil = null;
        ent.Comp.Locked = null;
        SetMode(ent, UpgradeMachineMode.Off);
    }

    private void StartCharge(Entity<SonicCannonComponent> ent)
    {
        var c = ent.Comp;
        c.State = SonicState.Charging;
        c.TurnWait = 0f;
        c.NextScan = TimeSpan.Zero;
        var secs = c.Emagged ? c.EmagChargeSeconds : c.ChargeSeconds;
        c.NextState = _timing.CurTime + TimeSpan.FromSeconds(secs);
        _audio.PlayPvs(UpgradeSounds.SonicCharge, ent);
        SetMode(ent, c.Emagged ? UpgradeMachineMode.EmagCharging : UpgradeMachineMode.Charging);
        if (!c.AdminMode)
            Warn(ent);
    }

    /// <summary>Предупреждение тем, кто стоит на прямой видимости: бегите за стену.</summary>
    private void Warn(Entity<SonicCannonComponent> ent)
    {
        var c = ent.Comp;
        if (!_crew.HasAir(ent, c.MinPressure)) return;
        var targets = _crew.GetAllTargets();
        foreach (var t in targets)
        {
            if (_crew.CountObstacles(ent.Owner, t) != 0) continue;
            _popup.PopupEntity("Нарастающий вой! Звуковая пушка заряжается — спрячьтесь за стену!", t, t, PopupType.MediumCaution);
        }
    }

    /// <summary>Наведение: ствол ступенями по 45° доворачивается на ближайшую досягаемую цель, без целей — обзор по кругу.</summary>
    private bool Track(Entity<SonicCannonComponent> ent, TimeSpan now)
    {
        var c = ent.Comp;
        if (now >= c.NextScan)
        {
            c.NextScan = now + TimeSpan.FromSeconds(0.5);
            var targets = _crew.GetTargets(ent.Owner, c.Emagged ? Array.Empty<string>() : c.SparedDepartments, c.Emagged ? c.SyndicateFaction : null);
            c.Locked = _crew.Nearest(ent.Owner, targets, 1000f, Budget(ent));
        }

        if (c.Locked is { } t && !Deleted(t))
        {
            var d = _xform.GetWorldPosition(t) - _xform.GetWorldPosition(ent.Owner);
            if (d.LengthSquared() < 0.01f) return true;
            return _crew.StepToward(ent.Owner, CrewTargetingSystem.AngleOf(d), now, ref c.NextTurn, c.TurnInterval);
        }

        c.Locked = null;
        if (now >= c.NextSweep)
        {
            c.NextSweep = now + TimeSpan.FromSeconds(1.2);
            _crew.SweepStep(ent.Owner);
        }
        return true;
    }

    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;
        var q = EntityQueryEnumerator<SonicCannonComponent>();
        while (q.MoveNext(out var uid, out var c))
        {
            var ent = (uid, c);
            if (c.State == SonicState.Off)
            {
                // микросхема-артефакт: пушка включается сама
                if (!c.ManualOff && _upg.Stats(uid).Has(UpgradeFlags.AutoRun) && _upg.IsPowered(uid)) StartCharge(ent);
                continue;
            }

            if (!c.AdminMode && !_upg.IsPowered(uid)) { Shutdown(ent); continue; }

            if (c.SalvoAt is { } sv && now >= sv)
            {
                c.SalvoAt = null;
                Fire(ent);   // тиристор-артефакт: второй залп
            }

            if (c.FlashUntil is { } f && now >= f)
            {
                c.FlashUntil = null;
                SetMode(uid, IdleMode(c));
            }

            if (!c.AdminMode)
                Track(ent, now);
            if (now < c.NextState) continue;

            if (c.State == SonicState.Charging)
            {
                Fire(ent);
                var us = _upg.Stats(uid);
                if (us.Has(UpgradeFlags.Salvo)) c.SalvoAt = now + TimeSpan.FromSeconds(1.2);
                c.State = SonicState.Cooldown;
                c.NextState = now + TimeSpan.FromSeconds((c.Emagged ? c.EmagCooldownSeconds : c.CooldownSeconds) / Efficiency(uid) * us.Cooldown);
                c.FlashUntil = now + TimeSpan.FromSeconds(1.5);
                SetMode(uid, c.Emagged ? UpgradeMachineMode.EmagWorking : UpgradeMachineMode.Working);
            }
            else
            {
                StartCharge(ent);
            }
        }

        UpdateAfflicted(now, frameTime);
    }

    private void Fire(Entity<SonicCannonComponent> ent)
    {
        var c = ent.Comp;
        var emag = c.Emagged || c.AdminMode;
        var budget = Budget(ent);

        var fireParams = Robust.Shared.Audio.AudioParams.Default
            .WithMaxDistance(float.MaxValue)
            .WithRolloffFactor(0f);
        if (_audio.PlayPvs(UpgradeSounds.SonicFire, ent, fireParams) is { } fireSound)
        {
            fireSound.Component.Flags |= AudioFlags.NoOcclusion;
            EnsureComp<SonicFireAudioComponent>(fireSound.Entity);
        }
        if (!c.AdminMode && !_crew.HasAir(ent, c.MinPressure)) return; // штатная пушка в вакууме — звука нет

        var fwd = _crew.ForwardOf(ent.Owner);
        var origin = _xform.GetWorldPosition(ent.Owner);
        PushItems(ent, origin, budget);
        DamageFloor(ent);
        // как турель: бьём по ВСЕМ мобам, «щадимые» (СБ/командование, на взломе — синдикат) получают лишь ослабленный удар
        var targets = _crew.GetAllTargets();
        var us = _upg.Stats(ent.Owner);
        var volleys = us.Has(UpgradeFlags.Duplicate) ? 2 : 1; // «дублирует выход»: второй, вдвое более слабый залп
        var blasted = new HashSet<EntityUid>();
        for (var v = 0; v < volleys; v++)
        {
            var power = v == 0 ? 1f : 0.5f;
            foreach (var target in targets)
            {
                if (!c.AdminMode && !_crew.HasAir(target, c.MinPressure)) continue; // в вакууме не работает
                var walls = c.AdminMode ? 0 : _crew.CountObstacles(ent.Owner, target);
                if (walls > budget) continue;                       // дальше предела стен не проходит

                var delta = _xform.GetWorldPosition(target) - origin;
                var front = c.AdminMode || emag || delta.LengthSquared() < 1f || Vector2.Dot(fwd, Vector2.Normalize(delta)) >= c.FrontCone;
                var exempt = _crew.IsExempt(target, c.SparedDepartments, c.SyndicateFaction, emag);
                Hit(ent, target, emag || walls == 0, emag, front && !exempt, power * (exempt ? 0.35f : 1f));

                // структурный урон луча: на взломе — по всем преградам, штатно — только по окнам
                if (v == 0 && !c.AdminMode)
                    BlastObstacles(ent, target, emag, us, blasted);
            }
        }

        if (c.AdminMode)
        {
            // The admin pulse has no spatial falloff: saturate every damageable entity in the world.
            // Applying lethal damage can remove DamageableComponent (or delete the entity), so do not
            // mutate the queried archetype while its EntityQueryEnumerator is active.
            var damageableEntities = new List<EntityUid>();
            var damageables = EntityQueryEnumerator<DamageableComponent>();
            while (damageables.MoveNext(out var uid, out _))
            {
                // Let the pulse throw loose items instead of instantly deleting them.
                if (uid == ent.Owner || HasComp<ItemComponent>(uid))
                    continue;

                damageableEntities.Add(uid);
            }

            foreach (var uid in damageableEntities)
            {
                if (TryComp<DamageableComponent>(uid, out var damageable))
                    ApplyMaximumDamage(uid, ent.Owner, damageable);
            }
        }
        else
        {
            // «сплеш»-волна вперёд по стволу: крушит всё на пути, даже если ни во что не попала
            BlastForward(ent, emag, us, blasted);
        }
    }

    /// <summary>Sound pressure throws loose items away from the cannon.</summary>
    private void PushItems(Entity<SonicCannonComponent> ent, Vector2 origin, int wallBudget)
    {
        var cannonXform = Transform(ent.Owner);
        var items = EntityQueryEnumerator<ItemComponent, TransformComponent>();
        while (items.MoveNext(out var uid, out _, out var xform))
        {
            if (uid == ent.Owner || xform.Anchored || xform.MapID != cannonXform.MapID)
                continue;

            var delta = _xform.GetWorldPosition(uid) - origin;
            var distance = delta.Length();
            if (!ent.Comp.AdminMode && (distance > 14f * MathF.Sqrt(Efficiency(ent.Owner)) * _upg.Stats(ent.Owner).Reach
                || _crew.CountObstacles(ent.Owner, uid) > wallBudget))
                continue;

            if (delta.LengthSquared() < 0.01f)
                delta = _crew.ForwardOf(ent.Owner);
            _throw.TryThrow(uid, Vector2.Normalize(delta) * 16f, 30f, ent.Owner);
        }
    }

    /// <summary>Breaks floor tiles in a compact patch around each cannon blast.</summary>
    private void DamageFloor(Entity<SonicCannonComponent> ent)
    {
        if (!_turf.TryGetTileRef(Transform(ent.Owner).Coordinates, out var center)
            || center == null
            || !TryComp<MapGridComponent>(center.Value.GridUid, out var grid))
            return;

        var explosionType = _prototypes.Index(SharedExplosionSystem.DefaultExplosionPrototypeId);
        var updates = new List<(Vector2i GridIndices, Tile Tile)>();
        for (var x = -1; x <= 1; x++)
        for (var y = -1; y <= 1; y++)
        {
            var indices = center.Value.GridIndices + new Vector2i(x, y);
            if (!_map.TryGetTileRef(center.Value.GridUid, grid, indices, out var tileRef) || tileRef.Tile.IsEmpty)
                continue;

            _explosion.DamageFloorTile(tileRef, 30f, 1, false, updates, explosionType);
        }

        if (updates.Count > 0)
            _map.SetTiles(center.Value.GridUid, grid, updates);
    }

    /// <summary>Урон одной преграде, если она ещё не пострадала в этом залпе.</summary>
    private void DamageObstacle(Entity<SonicCannonComponent> ent, EntityUid obs, bool emag, float mult, HashSet<EntityUid> blasted)
    {
        if (!blasted.Add(obs)) return;
        if (!TryComp<DamageableComponent>(obs, out var od)) return;
        if (ent.Comp.AdminMode)
        {
            ApplyMaximumDamage(obs, ent.Owner, od);
            return;
        }
        var isWindow = _tag.HasTag(obs, "Window");
        if (!emag && !isWindow) return;
        var dmg = new DamageSpecifier();
        dmg.DamageDict["Structural"] = (int) Math.Round((emag ? 30f : 15f) * mult);
        _damage.TryChangeDamage(obs, dmg, origin: ent.Owner);
        if (od.TotalDamage > 0 && _rng.Prob(0.3f))
            Spawn("EffectSparks", Transform(obs).Coordinates);
    }

    /// <summary>
    /// Звуковой удар долбит преграды на пути к цели. Взломанная емагом пушка крушит всё
    /// (стены, окна, двери), штатная — только стекло.
    /// </summary>
    private void BlastObstacles(Entity<SonicCannonComponent> ent, EntityUid target, bool emag, UpgradeStats us, HashSet<EntityUid> blasted)
    {
        var mult = us.Magnitude * us.Yield;
        foreach (var obs in _crew.GetObstacles(ent.Owner, target))
            DamageObstacle(ent, obs, emag, mult, blasted);
    }

    /// <summary>
    /// Фронтальная «сплеш»-волна: три параллельных луча от ствола вперёд.
    /// Крушит все преграды на пути (на взломе) или только окна (штатно) — цели не нужны.
    /// </summary>
    private void BlastForward(Entity<SonicCannonComponent> ent, bool emag, UpgradeStats us, HashSet<EntityUid> blasted)
    {
        var range = 14f * MathF.Sqrt(Efficiency(ent.Owner)) * us.Reach;
        var mult = us.Magnitude * us.Yield;
        foreach (var obs in _crew.SweepObstacles(ent.Owner, _crew.ForwardOf(ent.Owner), range))
            DamageObstacle(ent, obs, emag, mult, blasted);
    }

    private void Hit(Entity<SonicCannonComponent> cannon, EntityUid target, bool full, bool emag, bool front, float power = 1f)
    {
        var now = _timing.CurTime;
        var aff = EnsureComp<SonicAfflictedComponent>(target);

        if (cannon.Comp.AdminMode)
        {
            aff.MuteUntil = now + TimeSpan.FromSeconds(30);
            aff.FisheyeUntil = aff.MuteUntil;
            aff.BreathStopUntil = aff.MuteUntil;
            aff.ShakeUntil = now + TimeSpan.FromSeconds(4);
            Dirty(target, aff);

            if (TryComp<DamageableComponent>(target, out var damageable))
                ApplyMaximumDamage(target, cannon.Owner, damageable);
            return;
        }

        if (!full)
        {
            aff.MuteUntil = now + TimeSpan.FromSeconds(2);
            aff.ShakeUntil = now + TimeSpan.FromSeconds(2);
            Dirty(target, aff);
            // даже сквозь стены гул бьёт по ушам и давит на череп
            var muffled = new DamageSpecifier();
            muffled.DamageDict["Blunt"] = 5;
            muffled.DamageDict["Heat"] = 4;
            _damage.TryChangeDamage(target, muffled, origin: cannon.Owner);
            _popup.PopupEntity("Сквозь стены доносится глухой гул. Всё вокруг тряпичное и тихое…", target, target, PopupType.MediumCaution);
            return;
        }

        var us = _upg.Stats(cannon.Owner);
        // повторный удар по уже оглушённой жертве бьёт больнее: уши уже «пробиты»
        var stacking = aff.MuteUntil > now ? 1.5f : 1f;
        var mult = (emag ? 2f : 1f) * us.Magnitude * us.Yield * power * stacking;
        var k = front ? 1f : cannon.Comp.SideFactor;   // «обратная волна» — слабее

        aff.MuteUntil = now + TimeSpan.FromSeconds(120 * mult * k);
        aff.FisheyeUntil = now + TimeSpan.FromSeconds(60 * mult * k);
        aff.BreathStopUntil = front ? now + TimeSpan.FromSeconds(20 * mult) : TimeSpan.Zero;
        aff.ShakeUntil = now + TimeSpan.FromSeconds(4);
        Dirty(target, aff);

        var dmg = new DamageSpecifier();
        dmg.DamageDict["Blunt"] = (int) Math.Round(_rng.Next(35, 51) * mult * k);   // 35-50 «синяков»
        dmg.DamageDict["Heat"] = (int) Math.Round(10 * mult * k);                  // баротравма: скачок давления
        if (front) dmg.DamageDict["Bloodloss"] = (int) Math.Round(45 * mult);       // внутреннее кровотечение
        _damage.TryChangeDamage(target, dmg, origin: cannon.Owner);

        _stun.TryAddParalyzeDuration(target, TimeSpan.FromSeconds(70 * mult * k)); // очень длинный стан

        if (front)
        {
            var away = _xform.GetWorldPosition(target) - _xform.GetWorldPosition(cannon.Owner);
            if (away.LengthSquared() < 0.01f) away = _rng.NextVector2();
            _throw.TryThrow(target, Vector2.Normalize(away) * 16f, 30f, cannon.Owner);
        }

        _popup.PopupEntity(front
            ? "ЗВУКОВОЙ УДАР! Мир схлопывается в рыбий глаз, в ушах — пустота, воздуха нет."
            : "Вас накрыло обратной волной: звон, муть перед глазами, ноги не держат.", target, target, PopupType.LargeCaution);
    }

    /// <summary>Applies the largest safely representable damage total, bypassing resistances and global modifiers.</summary>
    private void ApplyMaximumDamage(EntityUid target, EntityUid origin, DamageableComponent damageable)
    {
        if (damageable.Damage.DamageDict.Count == 0 || damageable.TotalDamage >= FixedPoint2.MaxValue)
            return;

        var type = damageable.Damage.DamageDict.ContainsKey("Blunt")
            ? "Blunt"
            : damageable.Damage.DamageDict.Keys.First();
        var damage = new DamageSpecifier();
        damage.DamageDict[type] = FixedPoint2.MaxValue - damageable.TotalDamage;
        _damage.TryChangeDamage(target, damage,
            ignoreResistances: true,
            origin: origin,
            ignoreGlobalModifiers: true,
            ignoreBlockers: true,
            canMiss: false);
    }

    private void UpdateAfflicted(TimeSpan now, float frameTime)
    {
        var q = EntityQueryEnumerator<SonicAfflictedComponent>();
        while (q.MoveNext(out var uid, out var a))
        {
            if (now < a.BreathStopUntil && now >= a.NextBreath)
            {
                // дыхание на нуле: раз в секунду душит
                a.NextBreath = now + TimeSpan.FromSeconds(1);
                var d = new DamageSpecifier();
                d.DamageDict["Asphyxiation"] = 5;
                _damage.TryChangeDamage(uid, d);
            }

            if (now < a.ShakeUntil && now >= a.NextShake)
            {
                a.NextShake = now + TimeSpan.FromSeconds(0.15);
                _recoil.KickCamera(uid, _rng.NextVector2() * 0.7f);
            }

            var last = a.MuteUntil;
            if (a.FisheyeUntil > last) last = a.FisheyeUntil;
            if (a.BreathStopUntil > last) last = a.BreathStopUntil;
            if (a.ShakeUntil > last) last = a.ShakeUntil;
            if (now >= last) RemCompDeferred<SonicAfflictedComponent>(uid);
        }
    }

    private void OnExamined(Entity<SonicCannonComponent> ent, ref ExaminedEvent args)
    {
        var c = ent.Comp;
        args.PushMarkup(c.Emagged
            ? "[color=red]Ограничители сожжены: максимальная мощность, бьёт по всем, кроме агентов Синдиката.[/color]"
            : "Штатный режим: не трогает СБ и командование. Стены (до 5) глушат, в вакууме не работает. Полный удар — только по линии ствола.");
        args.PushMarkup(c.State switch
        {
            SonicState.Off => "Состояние: [color=gray]выключена[/color].",
            SonicState.Charging => "Состояние: [color=orange]заряжается, ствол наводится[/color].",
            _ => $"Состояние: [color=yellow]перезарядка[/color] ({Math.Max(0, (c.NextState - _timing.CurTime).TotalSeconds):0} с).",
        });
        args.PushMarkup(c.Emagged
            ? "[color=red]Взлом: луч крушит любые преграды структурным уроном.[/color]"
            : "Штатно луч наносит структурный урон только окнам.");
    }
}
