using System.Linq;
using System.Numerics;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Fluids.EntitySystems;
using Content.Server.Power.EntitySystems;
using Content.Shared._Upgrade;
using Content.Shared.Atmos.Components;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Emag.Systems;
using Content.Shared.Examine;
using Content.Shared.IgnitionSource;
using Content.Shared.Interaction;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Mobs;
using Content.Shared.Popups;
using Content.Shared.Stunnable;
using Content.Shared.Throwing;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map.Components;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Upgrade;

/// <summary>
/// Водяная пушка. Мензурка внутри — боезапас (любая жидкость). Зажигалка/сварка в слоте поджигает горючее
/// (Napalm, WeldingFuel, Fuel). Включённая, наводит ствол на ближайшего человека в прямой видимости, 1 с «раскручивает»
/// насос (предупреждение) и поливает всех в переднем секторе ствола, ближних первыми (кроме СБ и командования).
/// Дальность и число целей растут с улучшениями. Пустой бак — пушка выключается.
/// Емаг: бьёт по ВСЕМ, кроме агентов Синдиката.
/// </summary>
public sealed partial class WaterCannonSystem : EntitySystem
{
    [Dependency] CrewTargetingSystem _crew = default!;
    [Dependency] UpgradableMachineSystem _upg = default!;
    [Dependency] IGameTiming _timing = default!;
    [Dependency] SharedAudioSystem _audio = default!;
    [Dependency] SharedPopupSystem _popup = default!;
    [Dependency] SharedAppearanceSystem _appearance = default!;
    [Dependency] PowerReceiverSystem _power = default!;
    [Dependency] ItemSlotsSystem _slots = default!;
    [Dependency] SharedSolutionContainerSystem _solutions = default!;
    [Dependency] PuddleSystem _puddle = default!;
    [Dependency] FlammableSystem _flammable = default!;
    [Dependency] AtmosphereSystem _atmos = default!;
    [Dependency] SharedMapSystem _map = default!;
    [Dependency] SharedTransformSystem _xform = default!;
    [Dependency] DamageableSystem _damage = default!;
    [Dependency] SharedStunSystem _stun = default!;
    [Dependency] ThrowingSystem _throw = default!;
    [Dependency] IRobustRandom _rng = default!;

    /// <summary>«Метка» облитой/насаженной жертвы: из combo-смерти (шампур + напалм) получаются рёбрышки BBQ.</summary>
    private sealed partial class VictimMark
    {
        public EntityUid Cannon;
        public TimeSpan Until;
        public bool Skewer;
        public bool Fire;
    }

    /// <summary>Недавно облитые/насаженные жертвы пушки (метка живёт 90 секунд).</summary>
    private readonly Dictionary<EntityUid, VictimMark> _marked = new();
    private TimeSpan _nextPurge = TimeSpan.Zero;

    public override void Initialize()
    {
        SubscribeLocalEvent<WaterCannonComponent, ActivateInWorldEvent>(OnActivate);
        SubscribeLocalEvent<WaterCannonComponent, GotEmaggedEvent>(OnEmagged);
        SubscribeLocalEvent<WaterCannonComponent, ExaminedEvent>(OnExamined);
        SubscribeLocalEvent<MobStateChangedEvent>(OnMobStateChanged);
    }

    private void SetMode(EntityUid uid, UpgradeMachineMode m) => _appearance.SetData(uid, UpgradeMachineVisuals.Mode, m);
    private static UpgradeMachineMode IdleMode(WaterCannonComponent c) => c.Emagged ? UpgradeMachineMode.EmagIdle : UpgradeMachineMode.Idle;
    private float Efficiency(EntityUid uid) => _upg.Tempo(uid);

    /// <summary>Блок боеприпасов в служебном слоте (шампур / электрошок / катушка Теслы).</summary>
    private WaterCannonPayloadKind? Payload(Entity<WaterCannonComponent> ent)
    {
        if (_slots.GetItemOrNull(ent, ent.Comp.PayloadSlot) is not { } item) return null;
        return TryComp<WaterCannonPayloadComponent>(item, out var p) ? p.Payload : null;
    }

    /// <summary>Взломанная емагом пушка с шампуром стреляет бесконечными шампурами вместо жидкости.</summary>
    private bool SkewerMode(Entity<WaterCannonComponent> ent)
        => Payload(ent) == WaterCannonPayloadKind.Skewer && ent.Comp.Emagged;

    private void OnActivate(Entity<WaterCannonComponent> ent, ref ActivateInWorldEvent args)
    {
        if (args.Handled || !args.Complex) return;
        args.Handled = true;
        var c = ent.Comp;

        if (c.On)
        {
            c.ManualOff = true;
            TurnOff(ent);
            _popup.PopupEntity("Водяная пушка выключена.", ent, args.User);
            return;
        }
        if (!_upg.IsPowered(ent)) { _popup.PopupEntity("Нет питания.", ent, args.User); return; }
        if (_slots.GetItemOrNull(ent, c.BeakerSlot) == null) { _popup.PopupEntity("Вставьте ёмкость с жидкостью.", ent, args.User); return; }

        c.ManualOff = false;
        c.On = true;
        c.SpoolUntil = null;
        c.NextFire = _timing.CurTime + TimeSpan.FromSeconds(2);
        SetMode(ent, IdleMode(c));
        _popup.PopupEntity("Водяная пушка включена.", ent, args.User, PopupType.MediumCaution);
    }

    private void TurnOff(Entity<WaterCannonComponent> ent)
    {
        var c = ent.Comp;
        c.On = false;
        c.SpoolUntil = null;
        c.Locked = null;
        c.FlashUntil = null;
        SetMode(ent, UpgradeMachineMode.Off);
    }

    private void OnEmagged(Entity<WaterCannonComponent> ent, ref GotEmaggedEvent args)
    {
        if (ent.Comp.Emagged) return;
        ent.Comp.Emagged = true;
        args.Handled = true;
        Spawn("EffectSparks", Transform(ent).Coordinates);
        if (ent.Comp.On) SetMode(ent, UpgradeMachineMode.EmagIdle);
        _popup.PopupEntity("Фильтр целей выжжен! Теперь — ВСЕ.", ent, PopupType.LargeCaution);
    }

    private bool HasLiquid(Entity<WaterCannonComponent> ent)
    {
        if (_slots.GetItemOrNull(ent, ent.Comp.BeakerSlot) is not { } beaker) return false;
        foreach (var (_, s) in _solutions.EnumerateSolutions(beaker))
            if (s.Comp.Solution.Volume > 0) return true;
        return false;
    }

    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;

        if (now >= _nextPurge)
        {
            _nextPurge = now + TimeSpan.FromSeconds(5);
            List<EntityUid>? dead = null;
            foreach (var (uid, mark) in _marked)
                if (now >= mark.Until || Deleted(uid) || Deleted(mark.Cannon)) (dead ??= new()).Add(uid);
            if (dead != null) foreach (var d in dead) _marked.Remove(d);
        }

        var q = EntityQueryEnumerator<WaterCannonComponent>();
        while (q.MoveNext(out var uid, out var c))
        {
            var ent = (uid, c);

            if (c.FlashUntil is { } f && now >= f)
            {
                c.FlashUntil = null;
                SetMode(uid, c.On ? IdleMode(c) : UpgradeMachineMode.Off);
            }
            if (!c.On)
            {
                if (!c.ManualOff && _upg.Stats(uid).Has(UpgradeFlags.AutoRun) && _upg.IsPowered(uid) && (HasLiquid(ent) || SkewerMode(ent)))
                {
                    c.On = true;
                    c.NextFire = now + TimeSpan.FromSeconds(2);
                    SetMode(uid, IdleMode(c));
                }
                continue;
            }

            if (c.SalvoAt is { } sv && now >= sv)
            {
                c.SalvoAt = null;
                Fire(ent, Efficiency(uid));   // тиристор-артефакт: второй залп
            }

            if (!_upg.IsPowered(uid))
            {
                TurnOff(ent);
                continue;
            }
            if (!HasLiquid(ent) && !SkewerMode(ent))
            {
                TurnOff(ent);
                _popup.PopupEntity("Бак пушки пуст — насос встал.", uid, PopupType.SmallCaution);
                continue;
            }

            var eff = Efficiency(uid);
            var target = Acquire(ent, now, eff);
            var aligned = Aim(ent, target, now);
            if (now < c.NextFire) continue;

            if (target == null || !aligned)
            {
                if (c.SpoolUntil != null)
                {
                    c.SpoolUntil = null;
                    if (c.FlashUntil == null) SetMode(uid, IdleMode(c));
                }
                continue;
            }

            if (c.SpoolUntil == null)
            {
                // раскрутка насоса — это и есть предупреждение
                c.SpoolUntil = now + TimeSpan.FromSeconds(c.SpoolSeconds / eff * _upg.Stats(uid).Charge);
                SetMode(uid, c.Emagged ? UpgradeMachineMode.EmagCharging : UpgradeMachineMode.Charging);
                _audio.PlayPvs(new SoundPathSpecifier("/Audio/Machines/machine_switch.ogg"), uid);
                continue;
            }
            if (now < c.SpoolUntil) continue;

            c.SpoolUntil = null;
            var us = _upg.Stats(uid);
            c.NextFire = now + TimeSpan.FromSeconds(c.Interval / eff * us.Cooldown);
            if (us.Has(UpgradeFlags.Salvo)) c.SalvoAt = now + TimeSpan.FromSeconds(0.8);
            Fire(ent, eff);
        }
    }

    private EntityUid? Acquire(Entity<WaterCannonComponent> ent, TimeSpan now, float eff)
    {
        var c = ent.Comp;
        if (now >= c.NextScan)
        {
            c.NextScan = now + TimeSpan.FromSeconds(0.5);
            // прицел — по любой твари, как у турели
            var targets = _crew.GetAllTargets();
            var us = _upg.Stats(ent.Owner);
            c.Locked = _crew.Nearest(ent.Owner, targets, c.Range * MathF.Sqrt(eff) * us.Reach, us.Has(UpgradeFlags.Piercing) ? 2 : 0);
        }
        if (c.Locked is { } t && !Deleted(t)) return t;
        c.Locked = null;
        return null;
    }

    private bool Aim(Entity<WaterCannonComponent> ent, EntityUid? target, TimeSpan now)
    {
        var c = ent.Comp;
        if (target is { } t)
        {
            var d = _xform.GetWorldPosition(t) - _xform.GetWorldPosition(ent.Owner);
            if (d.LengthSquared() < 0.01f) return true;
            return _crew.StepToward(ent.Owner, CrewTargetingSystem.AngleOf(d), now, ref c.NextTurn, c.TurnInterval);
        }
        if (now >= c.NextSweep)
        {
            c.NextSweep = now + TimeSpan.FromSeconds(1.2);
            _crew.SweepStep(ent.Owner);
        }
        return false;
    }

    private void Fire(Entity<WaterCannonComponent> ent, float eff)
    {
        var c = ent.Comp;
        if (_slots.GetItemOrNull(ent, c.BeakerSlot) is not { } beaker) return;

        var lit = _slots.GetItemOrNull(ent, c.IgniterSlot) is { } ig && TryComp<IgnitionSourceComponent>(ig, out var src) && src.Ignited;

        var us = _upg.Stats(ent.Owner);
        var range = c.Range * MathF.Sqrt(eff) * us.Reach;
        var max = Math.Max(1, (int) Math.Round((c.MaxTargets + (eff - 1f) * 2f) * us.Yield));
        var wallLimit = us.Has(UpgradeFlags.Piercing) ? 2 : 0;
        var fwd = _crew.ForwardOf(ent.Owner);
        var here = _xform.GetMapCoordinates(ent.Owner);

        var picked = new List<(float Dist, EntityUid Uid)>();
        // по любой твари, как у турели; «щадимые» цели всё равно получают обливание, но без урона/стона/метки
        var targets = _crew.GetAllTargets();
        foreach (var t in targets)
        {
            var there = _xform.GetMapCoordinates(t);
            if (there.MapId != here.MapId) continue;
            var delta = there.Position - here.Position;
            var dist = delta.Length();
            if (dist > range) continue;
            if (dist > 0.6f && Vector2.Dot(fwd, delta / dist) < c.ConeCos) continue; // только передний сектор ствола
            if (_crew.CountObstacles(ent.Owner, t) > wallLimit) continue;                     // вода стены не пробивает
            picked.Add((dist, t));
        }
        picked.Sort((a, b) => a.Dist.CompareTo(b.Dist));

        var payload = Payload(ent);
        var skewerMode = payload == WaterCannonPayloadKind.Skewer && c.Emagged;
        var teslaZapped = new List<EntityUid>();

        if (skewerMode)
            FireSkewers(ent, picked, max, us);

        var sprayed = false;
        var shots = us.Has(UpgradeFlags.Duplicate) ? 2 : 1; // «дублирует выход»: два цикла полива
        // в режиме шампуров без жидкости пушка просто не поливает — работают только шампуры
        for (var shot = 0; shot < shots && picked.Count > 0 && (!skewerMode || HasLiquid(ent)); shot++)
        foreach (var (_, target) in picked.Take(max))
        {
            // берём первый непустой раствор в ёмкости
            Entity<SolutionComponent>? soln = null;
            foreach (var (_, s) in _solutions.EnumerateSolutions(beaker))
            {
                if (s.Comp.Solution.Volume > 0) { soln = s; break; }
            }
            if (soln == null)
            {
                _popup.PopupEntity("Бак пушки пуст.", ent, PopupType.SmallCaution);
                break;
            }

            var take = soln.Value.Comp.Solution.Volume;
            var want = us.Has(UpgradeFlags.Infinite) ? 1 : Math.Max(1, (int) Math.Round(c.UnitsPerTarget * us.Resource));
            if (take > want) take = want;
            var taken = _solutions.SplitSolution(soln.Value, take);
            var flammable = taken.Contents.Any(r => c.Flammable.Contains(r.Reagent.Prototype));
            var wet = taken.Contents.Any(r => r.Reagent.Prototype == "Water");

            var exempt = _crew.IsExempt(target, c.SparedDepartments, c.SyndicateFaction, c.Emagged);

            if (wet) _flammable.Extinguish(target);

            if (lit && flammable)
            {
                _flammable.AdjustFireStacks(target, 4f);
                _flammable.Ignite(target, ent);
                if (!exempt) Mark(target, ent.Owner).Fire = true;

                var xform = Transform(target);
                if (xform.GridUid is { } grid && TryComp<MapGridComponent>(grid, out var gridComp))
                {
                    var tile = _map.CoordinatesToTile(grid, gridComp, xform.Coordinates);
                    _atmos.HotspotExpose(grid, tile, 1000f, 100f, ent, true);
                }
            }

            _puddle.TrySpillAt(Transform(target).Coordinates, taken, out _, false);

            // ужесточение: облитая цель получает урон, оглушение и «метку» — шампур + напалм = рёбрышки BBQ
            var pm = MathF.Max(0.5f, MathF.Sqrt(eff) * us.Magnitude);
            if (!exempt)
            {
                var drench = new DamageSpecifier();
                drench.DamageDict["Blunt"] = (int) Math.Round(6 * pm);
                drench.DamageDict["Cold"] = (int) Math.Round(8 * pm);
                _damage.TryChangeDamage(target, drench, origin: ent.Owner);
                _stun.TryAddStunDuration(target, TimeSpan.FromSeconds(1.2));

                // отдача струи: облитую цель отбрасывает от пушки
                var away = _xform.GetWorldPosition(target) - _xform.GetWorldPosition(ent.Owner);
                if (away.LengthSquared() < 0.01f) away = fwd;
                _throw.TryThrow(target, Vector2.Normalize(away) * 7f, 16f, ent.Owner);
                Mark(target, ent.Owner);
            }

            // шипение: вода встречает открытое пламя
            if (wet && TryComp<FlammableComponent>(target, out var fl) && fl.FireStacks > 0)
                _popup.PopupEntity("Шипит! Вода встречает пламя.", target, target, PopupType.SmallCaution);

            if (!exempt && payload == WaterCannonPayloadKind.Taser)
            {
                var zap = new DamageSpecifier();
                zap.DamageDict["Shock"] = (int) Math.Round(15 * pm);
                _damage.TryChangeDamage(target, zap, origin: ent.Owner);
                _stun.TryAddStunDuration(target, TimeSpan.FromSeconds(2));
                _popup.PopupEntity("Вас прожарило током!", target, target, PopupType.SmallCaution);
            }
            else if (!exempt && payload == WaterCannonPayloadKind.Tesla)
            {
                teslaZapped.Add(target);
            }

            _popup.PopupEntity(flammable && lit ? "ВАС ОБЛИЛИ ГОРЮЧЕЙ ЖИДКОСТЬЮ И ПОДЖИГАЮТ!" : "Вас окатило из водяной пушки!", target, target, PopupType.LargeCaution);
            sprayed = true;
        }

        if (payload == WaterCannonPayloadKind.Tesla && teslaZapped.Count > 0)
            ChainTesla(ent, targets, teslaZapped, us);

        if (sprayed)
        {
            _audio.PlayPvs(UpgradeSounds.WaterSplash, ent);
            c.FlashUntil = _timing.CurTime + TimeSpan.FromSeconds(1.5);
            SetMode(ent, c.Emagged ? UpgradeMachineMode.EmagWorking : UpgradeMachineMode.Working);
        }
        else
        {
            SetMode(ent, IdleMode(c));
        }
    }

    /// <summary>
    /// Режим шампура (только на взломанной емагом пушке): каждый залп — веер острых шампуров
    /// по целям в секторе. Боезапас бесконечный, жидкость не тратится.
    /// </summary>
    private void FireSkewers(Entity<WaterCannonComponent> ent, List<(float Dist, EntityUid Uid)> picked, int max, UpgradeStats us)
    {
        var c = ent.Comp;
        var fwd = _crew.ForwardOf(ent.Owner);
        var origin = _xform.GetMapCoordinates(ent.Owner);
        var count = Math.Clamp((int) Math.Round((2 + us.Yield) * (c.Emagged ? 1.5f : 1f)), 1, 10);
        var thrown = 0;

        foreach (var (_, target) in picked.Take(max * 2))
        {
            var tp = _xform.GetWorldPosition(target);
            var dir = tp - _xform.GetWorldPosition(ent.Owner);
            if (dir.LengthSquared() < 0.01f) dir = fwd;
            dir = Vector2.Normalize(dir);
            var mark = Mark(target, ent.Owner);
            mark.Skewer = true; // шампур + напалм = рёбрышки BBQ

            // шампур по горящей цели — «на вертеле»: двойной веер
            var onFire = TryComp<FlammableComponent>(target, out var fl) && fl.FireStacks > 0;
            var per = onFire ? count * 2 : count;
            for (var i = 0; i < per && thrown < 30; i++, thrown++)
            {
                var spread = _rng.NextVector2() * 0.35f;
                var skewer = Spawn(c.SkewerProto, origin.Offset(fwd * 0.8f + spread));
                _throw.TryThrow(skewer, dir + _rng.NextVector2() * 0.12f, 18f, ent.Owner, playSound: false);
            }
            if (onFire) _popup.PopupEntity("Цель уже горит — шампуры жарят её как на вертеле!", target, target, PopupType.MediumCaution);
        }
        if (thrown > 0) _audio.PlayPvs(UpgradeSounds.SkewerThrow, ent);
    }

    /// <summary>Катушка Теслы: разряд перескакивает с облитой цели на ближайшую другую цель в 4 тайлах.</summary>
    private void ChainTesla(Entity<WaterCannonComponent> ent, List<EntityUid> crewTargets, List<EntityUid> zapped, UpgradeStats us)
    {
        var zap = new DamageSpecifier();
        zap.DamageDict["Shock"] = (int) Math.Round(12 * MathF.Max(0.5f, us.Magnitude));
        foreach (var t in zapped)
        {
            EntityUid? best = null;
            var bestDist = 16f;
            foreach (var o in crewTargets)
            {
                if (o == t || Deleted(o)) continue;
                var d = (_xform.GetWorldPosition(o) - _xform.GetWorldPosition(t)).LengthSquared();
                if (d < bestDist) { bestDist = d; best = o; }
            }
            if (best is not { } b) continue;
            _damage.TryChangeDamage(b, zap, origin: ent.Owner);
            _stun.TryAddStunDuration(b, TimeSpan.FromSeconds(1.5));
            Mark(b, ent.Owner);
            Spawn("EffectTeslaSparks", Transform(b).Coordinates);
            _popup.PopupEntity("Дуговой разряд перескакивает на вас!", b, b, PopupType.SmallCaution);
        }
        _audio.PlayPvs(UpgradeSounds.TeslaZap, ent);
    }

    /// <summary>Получить или создать метку жертвы (продлевает срок до 90 с).</summary>
    private VictimMark Mark(EntityUid target, EntityUid cannon)
    {
        if (!_marked.TryGetValue(target, out var m) || m.Cannon != cannon || Deleted(m.Cannon))
        {
            m = new VictimMark { Cannon = cannon };
            _marked[target] = m;
        }
        m.Until = _timing.CurTime + TimeSpan.FromSeconds(90);
        return m;
    }

    /// <summary>
    /// Жертва, убитая водяной пушкой, оставляет рёбрышки BBQ только если её убило
    /// комбо «шампур + напалм» (метка Skewer + Fire) или если смерть произошла от самой пушки.
    /// </summary>
    private void OnMobStateChanged(MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Dead) return;

        VictimMark? mark = null;
        if (_marked.TryGetValue(args.Target, out var m)) mark = m;

        var byCannon = mark != null
            ? !Deleted(mark.Cannon)
            : args.Origin is { } o && HasComp<WaterCannonComponent>(o);
        if (!byCannon) return;

        var cannon = mark?.Cannon ?? args.Origin!.Value;
        _marked.Remove(args.Target);
        if (Deleted(cannon) || Deleted(args.Target)) return;
        if (!TryComp<WaterCannonComponent>(cannon, out var wc)) return;

        // рёбрышки — только за комбо-убийство: шампур и напалм одновременно
        if (mark is not { Skewer: true, Fire: true }) return;

        var coords = Transform(args.Target).Coordinates;
        var ribs = 1 + _rng.Next(0, 3);
        for (var i = 0; i < ribs; i++)
        {
            Spawn(wc.RibsProto, coords.Offset(new Vector2(_rng.NextFloat(-0.5f, 0.5f), _rng.NextFloat(-0.5f, 0.5f))));
        }

        // на память об ужине — шампур, если пушка заряжена им
        if (_slots.GetItemOrNull(cannon, wc.PayloadSlot) is { } payload
            && TryComp<WaterCannonPayloadComponent>(payload, out var p)
            && p.Payload == WaterCannonPayloadKind.Skewer)
            Spawn(wc.SkewerProto, coords);

        _audio.PlayPvs(UpgradeSounds.RibsSizzle, coords);
    }

    private void OnExamined(Entity<WaterCannonComponent> ent, ref ExaminedEvent args)
    {
        var c = ent.Comp;
        var payload = Payload(ent);
        var skewerMode = payload == WaterCannonPayloadKind.Skewer && c.Emagged;
        args.PushMarkup(c.Emagged
            ? "[color=red]Фильтр целей выжжен: поливает всех, кроме агентов Синдиката.[/color]"
            : "Поливает экипаж, кроме СБ и командования, в переднем секторе ствола. В слот можно вставить мензурку и зажигалку/сварку.");
        if (payload is { } p)
        {
            var pname = p switch
            {
                WaterCannonPayloadKind.Skewer => skewerMode ? "[color=red]шампуры: взломана — бесконечный веер шампуров[/color]" : "шампур (нужен взлом емагом для стрельбы)",
                WaterCannonPayloadKind.Taser => "электрошокер: облитые цели получают разряд и стан",
                WaterCannonPayloadKind.Tesla => "катушка Теслы: разряд перескакивает на ближайшую цель",
                _ => "?",
            };
            args.PushMarkup($"Боеприпас: [color=yellow]{pname}[/color].");
        }
        args.PushMarkup("Облитые получают урон и оглушение; убитые пушки оставляют рёбрышки BBQ.");
        args.PushMarkup($"Дальность: [color=yellow]{c.Range * MathF.Sqrt(Efficiency(ent.Owner)) * _upg.Stats(ent.Owner).Reach:0}[/color] тайлов.");
    }
}
