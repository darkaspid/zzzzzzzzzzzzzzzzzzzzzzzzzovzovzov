using System.Linq;
using System.Numerics;
using Content.Server.Construction.Components;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Shared._Upgrade;
using Content.Shared.Construction.Components;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.DoAfter;
using Content.Shared.Examine;
using Content.Shared.Interaction;
using Content.Shared.Lathe;
using Content.Shared.Popups;
using Content.Shared.Power.Components;
using Content.Shared.Tools.Systems;
using Content.Shared.Wires;
using Robust.Server.GameObjects;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Upgrade;

/// <summary>
/// Любая машина (MachineComponent) получает слоты улучшений. Комплектующие (13 типов, тиры 1-20) ставятся при открытой
/// панели и питании, калибровка долгая (6 + 4 с на тир) со значительным шансом провала (растёт с тиром и числом модулей).
/// Один тип — один раз. Снять последний — кусачками.
/// Тиры 1-5 — хлам XVIII-XXI вв. (слабые или вредные), 6-14 — технологии, 15-20 — артефакты с новыми функциями.
/// </summary>
public sealed partial class UpgradableMachineSystem : EntitySystem
{
    [Dependency] SharedDoAfterSystem _doAfter = default!;
    [Dependency] SharedPopupSystem _popup = default!;
    [Dependency] DamageableSystem _damage = default!;
    [Dependency] PowerReceiverSystem _power = default!;
    [Dependency] SharedToolSystem _tool = default!;
    [Dependency] SharedPointLightSystem _light = default!;
    [Dependency] SharedTransformSystem _xform = default!;
    [Dependency] IRobustRandom _rng = default!;
    [Dependency] IGameTiming _timing = default!;
    [Dependency] SharedAudioSystem _audio = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<UpgradableMachineComponent, InteractUsingEvent>(OnInteractUsing);
        SubscribeLocalEvent<UpgradableMachineComponent, UpgradeInstallDoAfterEvent>(OnInstalled);
        SubscribeLocalEvent<UpgradableMachineComponent, UpgradeRemoveDoAfterEvent>(OnRemoved);
        SubscribeLocalEvent<UpgradableMachineComponent, ExaminedEvent>(OnExamined);
        SubscribeLocalEvent<UpgradePartComponent, ExaminedEvent>(OnPartExamined);
        SubscribeLocalEvent<LatheComponent, MachineUpgradeRefreshEvent>(OnLatheRefresh);
    }

    // ---- API для остальных систем мода ----------------------------------------------------------------------
    public UpgradeStats Stats(EntityUid uid) => TryComp<UpgradableMachineComponent>(uid, out var u) ? u.Stats : UpgradeStats.Default;

    /// <summary>Есть ли питание (или сверхпроводящий контур, делающий питание ненужным).</summary>
    public bool IsPowered(EntityUid uid) => _power.IsPowered(uid) || Stats(uid).Has(UpgradeFlags.NoPower);

    /// <summary>
    /// Темп технологических процессов (зарядка, печать, циклы): Speed, а при «искажении времени» — ещё ×1.5.
    /// Используйте вместо Stats.Speed там, где статистика влияет на длительность, а не на силу эффекта.
    /// </summary>
    public float Tempo(EntityUid uid)
    {
        var s = Stats(uid);
        return s.Speed * (s.Has(UpgradeFlags.TimeWarp) ? 1.5f : 1f);
    }

    // ---------------------------------------------------------------------------------------------------------
    private static string ProtoId(PartKind k, int tier) => $"UpgPart{k}{tier:D2}";

    private void OnInteractUsing(Entity<UpgradableMachineComponent> ent, ref InteractUsingEvent args)
    {
        if (args.Handled) return;

        if (TryComp<UpgradePartComponent>(args.Used, out var part))
        {
            args.Handled = true;
            TryInstall(ent, args.User, args.Used, part);
            return;
        }

        if (_tool.HasQuality(args.Used, "Cutting") && PanelOpen(ent) && ent.Comp.Installed.Count > 0)
        {
            args.Handled = true;
            var v = ent.Comp.Installed[^1];
            var delay = 3f + UpgradeMath.TierOf(v) * 1.5f;
            _popup.PopupEntity($"Вы начинаете извлекать: {UpgradeMath.KindNames[(int) UpgradeMath.KindOf(v)]} (ур. {UpgradeMath.TierOf(v)})…", ent, args.User);
            _doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, args.User, delay, new UpgradeRemoveDoAfterEvent(), ent, ent, args.Used)
            {
                BreakOnMove = true,
                NeedHand = true,
            });
        }
    }

    private bool PanelOpen(EntityUid uid) => TryComp<WiresPanelComponent>(uid, out var p) && p.Open;

    private void TryInstall(Entity<UpgradableMachineComponent> ent, EntityUid user, EntityUid part, UpgradePartComponent pc)
    {
        var comp = ent.Comp;
        if (!PanelOpen(ent)) { _popup.PopupEntity("Сначала откройте панель обслуживания (отвёрткой).", ent, user); return; }
        if (comp.Installed.Any(v => UpgradeMath.KindOf(v) == pc.Kind))
        {
            _popup.PopupEntity($"Тип «{UpgradeMath.KindNames[(int) pc.Kind]}» уже установлен. Сначала извлеките прежний (кусачками, последним идёт первым).", ent, user);
            return;
        }
        if (comp.Installed.Count >= comp.SlotCount) { _popup.PopupEntity($"Все {comp.SlotCount} слотов улучшений заняты. Разъёмы расширяют их число.", ent, user); return; }

        // Калибровка требует питания: без него разряд может убить и техника, и монтажника.
        if (!IsPowered(ent)) { _popup.PopupEntity("Калибровка требует питания. Без него установка почти гарантированно сорвётся.", ent, user, PopupType.MediumCaution); return; }

        var delay = 6f + pc.Tier * 4f;
        _popup.PopupEntity($"Калибровка «{Name(part)}»: {delay:0} с без движения. Любой сбой — разряд и перегрев!", ent, user, PopupType.MediumCaution);
        _doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, user, delay, new UpgradeInstallDoAfterEvent(), ent, ent, part)
        {
            BreakOnMove = true,
            NeedHand = true,
        });
    }

    private void OnInstalled(Entity<UpgradableMachineComponent> ent, ref UpgradeInstallDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled || args.Args.Used is not { } part || !TryComp<UpgradePartComponent>(part, out var pc))
            return;
        args.Handled = true;

        var user = args.Args.User;
        var tier = pc.Tier;
        var kind = pc.Kind;
        var st = ent.Comp.Stats;
        // Чем выше тир и чем больше уже стоит модулей, тем вероятнее срыв: tier/8 + 4% за каждый занятый слот.
        var chance = Math.Clamp(tier / 8f, 0f, 0.9f) * st.FailMult + ent.Comp.Installed.Count * 0.04f;
        if (st.Has(UpgradeFlags.Unbound) || st.Has(UpgradeFlags.ZeroHeat)) chance = 0f;
        var name = Name(part);
        QueueDel(part);

        if (_rng.Prob(chance))
        {
            var shock = new DamageSpecifier();
            shock.DamageDict["Shock"] = Math.Min(100, tier * 4);
            _damage.TryChangeDamage(user, shock, origin: ent);
            var heat = new DamageSpecifier();
            heat.DamageDict["Heat"] = tier * 3;
            _damage.TryChangeDamage(ent.Owner, heat);
            Spawn("EffectSparks", Transform(ent).Coordinates);
            Spawn("EffectTeslaSparks", Transform(ent).Coordinates);
            _audio.PlayPvs(UpgradeSounds.MachineFail, ent);
            _popup.PopupEntity($"Калибровка сорвалась! «{name}» испепелён, машину бьёт дугой, вас — разрядом.", ent, user, PopupType.LargeCaution);
            return;
        }

        ent.Comp.Installed.Add(UpgradeMath.Encode(kind, tier));
        Refresh(ent);
        _audio.PlayPvs(UpgradeSounds.MachineWork, ent);
        _popup.PopupEntity($"«{name}» установлен. Суммарный уровень: {ent.Comp.Total()}.", ent, user);
        if (tier >= 15) _popup.PopupEntity("Машина вздрагивает: в ней проснулось нечто древнее.", ent, PopupType.Medium);
    }

    private void OnRemoved(Entity<UpgradableMachineComponent> ent, ref UpgradeRemoveDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled || ent.Comp.Installed.Count == 0) return;
        args.Handled = true;
        var v = ent.Comp.Installed[^1];
        ent.Comp.Installed.RemoveAt(ent.Comp.Installed.Count - 1);
        Spawn(ProtoId(UpgradeMath.KindOf(v), UpgradeMath.TierOf(v)), Transform(ent).Coordinates);
        Refresh(ent);
        _audio.PlayPvs(UpgradeSounds.MachineRemove, ent);
        _popup.PopupEntity($"Компонент извлечён: {UpgradeMath.KindNames[(int) UpgradeMath.KindOf(v)]} (ур. {UpgradeMath.TierOf(v)}).", ent, args.Args.User);
    }

    public void Refresh(Entity<UpgradableMachineComponent> ent)
    {
        var comp = ent.Comp;
        var total = comp.Total();

        var s = new UpgradeStats();
        foreach (var v in comp.Installed) UpgradeMath.Apply(UpgradeMath.KindOf(v), UpgradeMath.TierOf(v), s);
        foreach (var v in comp.Installed) UpgradeMath.ApplyGod(UpgradeMath.KindOf(v), UpgradeMath.TierOf(v), s);

        // Пороговые функции суммарного уровня: разгон и квантовое охлаждение.
        if (total >= UpgradeFeatures.Overclock) s.Speed *= 1.25f;
        if (total >= UpgradeFeatures.Quantum) { s.Power *= 0.5f; s.Stability += 0.5f; }

        UpgradeMath.Finish(s);
        comp.Stats = s;

        if (TryComp<ApcPowerReceiverComponent>(ent, out var rec))
        {
            if (comp.BaseLoad < 0) comp.BaseLoad = rec.Load;
            var load = comp.BaseLoad * s.Power * (1f + (s.Speed - 1f) * 0.5f);
            if (s.Has(UpgradeFlags.Overdrive)) load = comp.BaseLoad * s.Power; // форсаж без доплаты
            _power.SetLoad(rec, Math.Max(0f, load));
        }

        if (TryComp<SayThreeMachineComponent>(ent, out var st3))
        {
            if (st3.BasePrice == 0) st3.BasePrice = st3.Price;
            st3.Price = Math.Max(1, (long) (st3.BasePrice * s.Resource));
        }

        if (total >= UpgradeFeatures.Glow)
        {
            if (!comp.GlowOn) { comp.GlowOwned = !HasComp<PointLightComponent>(ent); comp.GlowOn = true; }
            var l = EnsureComp<PointLightComponent>(ent);
            _light.SetEnabled(ent, true, l);
            _light.SetRadius(ent, 1.5f + total / 30f, l);
            _light.SetEnergy(ent, 0.8f, l);
            _light.SetColor(ent, Color.FromHsv(new Vector4(comp.Highest() / 20f * 0.75f, 0.8f, 1f, 1f)), l);
        }
        else if (comp.GlowOn)
        {
            comp.GlowOn = false;
            if (comp.GlowOwned) RemComp<PointLightComponent>(ent); // убрали модули — гаснем (чужой свет не трогаем)
        }

        RaiseLocalEvent(ent, new MachineUpgradeRefreshEvent(s.Speed, total));
    }

    private void OnLatheRefresh(Entity<LatheComponent> ent, ref MachineUpgradeRefreshEvent args)
    {
        // Если в вашем форке поля называются иначе — поправьте здесь.
        ent.Comp.TimeMultiplier = 1f / args.Efficiency;
        ent.Comp.MaterialUseMultiplier = 1f / (1f + (args.Efficiency - 1f) * 0.5f);
    }

    private TimeSpan _nextMachineScan;

    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;

        // ConstructionSystem уже занимает подписку MachineComponent+MapInitEvent, поэтому машины
        // получают UpgradableMachineComponent периодическим сканированием (задержка < 1 с).
        if (now >= _nextMachineScan)
        {
            _nextMachineScan = now + TimeSpan.FromSeconds(1);
            List<EntityUid>? missing = null;
            var mq = EntityQueryEnumerator<MachineComponent>();
            while (mq.MoveNext(out var muid, out _))
            {
                if (!HasComp<UpgradableMachineComponent>(muid))
                    (missing ??= new()).Add(muid);
            }
            if (missing != null)
                foreach (var m in missing)
                    EnsureComp<UpgradableMachineComponent>(m);
        }

        var q = EntityQueryEnumerator<UpgradableMachineComponent>();
        while (q.MoveNext(out var uid, out var comp))
        {
            if (now < comp.NextTick) continue;
            comp.NextTick = now + TimeSpan.FromSeconds(1);

            var total = comp.Total();
            if (total <= 0) continue;
            var s = comp.Stats;
            var powered = IsPowered(uid);

            if (TryComp<DamageableComponent>(uid, out var dmg) && dmg.TotalDamage > 0)
            {
                if (s.Has(UpgradeFlags.Invulnerable))
                    _damage.TryChangeDamage(uid, dmg.Damage * -1f, true);   // диод-артефакт: корпус не ломается
                else if (powered)
                {
                    var heal = s.Repair + (total >= UpgradeFeatures.AutoRepair ? 0.04f : 0f);
                    if (heal > 0) _damage.TryChangeDamage(uid, dmg.Damage * -heal, true);
                }
            }

            // искрение: чем хуже стабильность и больше суммарный уровень, тем чаще; разгон усиливает, квантовое охлаждение снимает
            var quantum = total >= UpgradeFeatures.Quantum;
            if (powered && !quantum && !s.Has(UpgradeFlags.ZeroHeat) && (total >= 40 || s.Stability < 0f))
            {
                var overclocked = total >= UpgradeFeatures.Overclock ? 2.5f : 1f;
                var chance = 0.012f * (1f + total / 60f) * overclocked / (1f + Math.Max(-0.7f, s.Stability));
                if (_rng.Prob(Math.Min(0.5f, chance)))
                {
                    Spawn("EffectSparks", Transform(uid).Coordinates);
                    var burn = new DamageSpecifier();
                    burn.DamageDict["Heat"] = 2;
                    _damage.TryChangeDamage(uid, burn);
                }
            }

            // катушка-артефакт: магнитное поле чинит соседние машины
            if (s.Has(UpgradeFlags.Aura) && s.AuraRange > 0)
            {
                var here = _xform.GetMapCoordinates(uid);
                var other = EntityQueryEnumerator<UpgradableMachineComponent, DamageableComponent>();
                while (other.MoveNext(out var ouid, out _, out var odmg))
                {
                    if (ouid == uid || odmg.TotalDamage <= 0) continue;
                    var there = _xform.GetMapCoordinates(ouid);
                    if (there.MapId != here.MapId || (there.Position - here.Position).Length() > s.AuraRange) continue;
                    _damage.TryChangeDamage(ouid, odmg.Damage * -0.05f, true);
                }
            }
        }
    }

    private static string Flag(UpgradeFlags f) => f switch
    {
        UpgradeFlags.NoPower => "работает без питания",
        UpgradeFlags.Invulnerable => "корпус не ломается",
        UpgradeFlags.Duplicate => "дублирует выход",
        UpgradeFlags.Salvo => "второй залп подряд",
        UpgradeFlags.AutoRun => "работает сама",
        UpgradeFlags.Unbound => "калибровка не срывается",
        UpgradeFlags.TimeWarp => "искажает время",
        UpgradeFlags.Aura => "чинит соседние машины",
        UpgradeFlags.Overdrive => "форсаж без доплаты энергией",
        UpgradeFlags.ZeroHeat => "не искрит, калибровка не срывается",
        UpgradeFlags.Piercing => "ослабляет преграды",
        UpgradeFlags.Infinite => "почти бесконечный расход",
        _ => "",
    };

    private void OnExamined(Entity<UpgradableMachineComponent> ent, ref ExaminedEvent args)
    {
        var c = ent.Comp;
        var s = c.Stats;
        args.PushMarkup($"Комплектующих: [color=yellow]{c.Installed.Count}/{c.SlotCount}[/color], суммарный уровень {c.Total()}.");
        foreach (var v in c.Installed)
            args.PushMarkup($"  • {UpgradeMath.KindNames[(int) UpgradeMath.KindOf(v)]} — ур. {UpgradeMath.TierOf(v)}");
        args.PushMarkup($"Скорость ×{s.Speed:0.00} · темп ×{Tempo(ent.Owner):0.00} · энергия ×{s.Power:0.00} · выход ×{s.Yield:0.00} · стабильность {s.Stability:+0.00;-0.00;0}");
        args.PushMarkup($"Питание: {(IsPowered(ent.Owner) ? "[color=green]есть[/color]" : "[color=red]нет[/color]")} · износ: {(c.Total() >= UpgradeFeatures.Quantum ? "[color=cyan]квантовое охлаждение[/color]" : c.Total() >= UpgradeFeatures.Overclock ? "[color=orange]разгон[/color]" : "штатный")}");
        foreach (UpgradeFlags f in Enum.GetValues(typeof(UpgradeFlags)))
            if (f != UpgradeFlags.None && s.Has(f)) args.PushMarkup($"  [color=violet]✦ {Flag(f)}[/color]");
        if (c.Total() >= UpgradeFeatures.Glow) args.PushMarkup("  [color=cyan]• Подсветка корпуса[/color]");
    }

    private void OnPartExamined(Entity<UpgradePartComponent> ent, ref ExaminedEvent args)
        => args.PushMarkup($"Тип: [color=yellow]{UpgradeMath.KindNames[(int) ent.Comp.Kind]}[/color], уровень {ent.Comp.Tier} из {UpgradableMachineComponent.MaxTier}.");
}
