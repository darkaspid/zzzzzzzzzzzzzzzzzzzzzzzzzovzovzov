using System.Linq;
using Content.Server.Power.EntitySystems;
using Content.Server.Stack;
using Content.Shared._Upgrade;
using Content.Shared.Body.Components;
using Content.Shared.Body.Systems;
using Content.Shared.Clumsy;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.DoAfter;
using Content.Shared.DragDrop;
using Content.Shared.Examine;
using Content.Shared.Interaction;
using Content.Shared.Inventory;
using Content.Shared.Materials;
using Content.Shared.Mobs.Components;
using Content.Shared.Popups;
using Content.Shared.Tools.Systems;
using Content.Shared.Verbs;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Upgrade;

/// <summary>
/// Деградолат: разбирает АБСОЛЮТНО ЛЮБОЙ предмет (и моба) на составные части.
/// Предметы кладутся кликом (кроме инструментов и модулей — их перетаскиванием), мобы — перетаскиванием.
/// </summary>
public sealed partial class DegradolatSystem : EntitySystem
{
    [Dependency] UpgradableMachineSystem _upg = default!;
    [Dependency] SharedContainerSystem _container = default!;
    [Dependency] IGameTiming _timing = default!;
    [Dependency] SharedDoAfterSystem _doAfter = default!;
    [Dependency] SharedPopupSystem _popup = default!;
    [Dependency] SharedAppearanceSystem _appearance = default!;
    [Dependency] PowerReceiverSystem _power = default!;
    [Dependency] IPrototypeManager _proto = default!;
    [Dependency] SharedTransformSystem _xform = default!;
    [Dependency] SharedBodySystem _body = default!;
    [Dependency] InventorySystem _inventory = default!;
    [Dependency] StackSystem _stack = default!;
    [Dependency] DamageableSystem _damage = default!;
    [Dependency] SharedToolSystem _tool = default!;
    [Dependency] SharedAudioSystem _audio = default!;
    [Dependency] IRobustRandom _rng = default!;

    private Dictionary<string, DegradolatRecipePrototype>? _recipes;

    public override void Initialize()
    {
        SubscribeLocalEvent<DegradolatComponent, ComponentInit>(OnInit);
        SubscribeLocalEvent<DegradolatComponent, InteractUsingEvent>(OnInteractUsing);
        SubscribeLocalEvent<DegradolatComponent, CanDropTargetEvent>(OnCanDrop);
        SubscribeLocalEvent<DegradolatComponent, DragDropTargetEvent>(OnDragDrop);
        SubscribeLocalEvent<DegradolatComponent, DegradolatLoadDoAfterEvent>(OnLoaded);
        SubscribeLocalEvent<DegradolatComponent, ActivateInWorldEvent>(OnActivate);
        SubscribeLocalEvent<DegradolatComponent, GetVerbsEvent<AlternativeVerb>>(OnVerbs);
        SubscribeLocalEvent<DegradolatComponent, ExaminedEvent>(OnExamined);
    }

    private void OnInit(Entity<DegradolatComponent> ent, ref ComponentInit args)
        => _container.EnsureContainer<Container>(ent, ent.Comp.ChamberId);

    private BaseContainer Chamber(Entity<DegradolatComponent> ent) => _container.GetContainer(ent, ent.Comp.ChamberId);

    private void SetMode(EntityUid uid, UpgradeMachineMode mode) => _appearance.SetData(uid, UpgradeMachineVisuals.Mode, mode);

    private float Efficiency(EntityUid uid) => _upg.Tempo(uid);

    private void OnInteractUsing(Entity<DegradolatComponent> ent, ref InteractUsingEvent args)
    {
        if (args.Handled) return;
        var used = args.Used;
        // инструменты и модули — не трогаем, чтобы работали панель/апгрейды; их можно перетащить
        if (HasComp<UpgradePartComponent>(used) || _tool.HasQuality(used, "Screwing") || _tool.HasQuality(used, "Prying")
            || _tool.HasQuality(used, "Cutting") || _tool.HasQuality(used, "Pulsing") || _tool.HasQuality(used, "Anchoring"))
            return;

        args.Handled = true;
        if (ent.Comp.FinishAt != null) { _popup.PopupEntity("Деградолат занят.", ent, args.User); return; }
        if (_container.Insert(used, Chamber(ent)))
            _popup.PopupEntity($"Вы кладёте «{Name(used)}» в загрузочную камеру.", ent, args.User);
        else
            _popup.PopupEntity("Это не лезет в камеру.", ent, args.User);
    }

    private void OnCanDrop(Entity<DegradolatComponent> ent, ref CanDropTargetEvent args)
    {
        args.CanDrop = true;
        args.Handled = true;
    }

    private void OnDragDrop(Entity<DegradolatComponent> ent, ref DragDropTargetEvent args)
    {
        if (args.Handled || args.Dragged == ent.Owner) return;
        args.Handled = true;
        if (ent.Comp.FinishAt != null) { _popup.PopupEntity("Деградолат занят.", ent, args.User); return; }

        var delay = HasComp<MobStateComponent>(args.Dragged) ? 6f : 1.5f;
        _doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, args.User, delay, new DegradolatLoadDoAfterEvent(), ent, ent, args.Dragged)
        {
            BreakOnMove = true,
        });
    }

    private void OnLoaded(Entity<DegradolatComponent> ent, ref DegradolatLoadDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled || args.Args.Used is not { } target) return;
        args.Handled = true;
        if (ent.Comp.FinishAt != null) return;
        if (_container.Insert(target, Chamber(ent)))
            _popup.PopupEntity($"«{Name(target)}» загружен в Деградолат.", ent, args.Args.User);
    }

    private void OnActivate(Entity<DegradolatComponent> ent, ref ActivateInWorldEvent args)
    {
        if (args.Handled || !args.Complex) return;
        args.Handled = true;
        if (ent.Comp.FinishAt != null) return;
        if (!_upg.IsPowered(ent)) { _popup.PopupEntity("Нет питания.", ent, args.User); return; }

        var chamber = Chamber(ent);
        if (chamber.ContainedEntities.Count == 0) { _popup.PopupEntity("Камера пуста.", ent, args.User); return; }

        var mob = chamber.ContainedEntities.Any(HasComp<MobStateComponent>);
        var secs = ent.Comp.BaseProcessSeconds * (mob ? 1.5f : 1f) / Efficiency(ent) * _upg.Stats(ent).Charge;
        ent.Comp.FinishAt = _timing.CurTime + TimeSpan.FromSeconds(secs);
        ent.Comp.NextTick = _timing.CurTime;
        SetMode(ent, UpgradeMachineMode.Working);
        _audio.PlayPvs(new SoundPathSpecifier("/Audio/Machines/machine_switch.ogg"), ent);
        _popup.PopupEntity("Деградолат запускает цикл деградации…", ent, args.User, PopupType.MediumCaution);
    }

    private void OnVerbs(Entity<DegradolatComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract || ent.Comp.FinishAt != null) return;
        var uid = ent.Owner;
        var user = args.User;
        args.Verbs.Add(new AlternativeVerb
        {
            Text = "Выгрузить всё из камеры",
            Act = () =>
            {
                var comp = Comp<DegradolatComponent>(uid);
                if (comp.FinishAt != null) return;
                _container.EmptyContainer(_container.GetContainer(uid, comp.ChamberId));
                _popup.PopupEntity("Камера опустошена.", uid, user);
            },
        });
    }

    private void OnExamined(Entity<DegradolatComponent> ent, ref ExaminedEvent args)
    {
        var n = Chamber(ent).ContainedEntities.Count;
        args.PushMarkup($"В камере предметов: [color=yellow]{n}[/color]. Предметы — кликом, мобов и инструменты — перетаскиванием. Запуск — активацией.");
    }

    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;
        var q = EntityQueryEnumerator<DegradolatComponent>();
        while (q.MoveNext(out var uid, out var comp))
        {
            if (comp.FinishAt is not { } at)
            {
                var mode = _appearance.TryGetData<UpgradeMachineMode>(uid, UpgradeMachineVisuals.Mode, out var m) ? m : UpgradeMachineMode.Off;
                if (_upg.IsPowered(uid))
                {
                    if (mode == UpgradeMachineMode.Off) SetMode(uid, UpgradeMachineMode.Idle);
                }
                else if (mode != UpgradeMachineMode.Off) SetMode(uid, UpgradeMachineMode.Off);

                // микросхема-артефакт: Деградолат сам запускает цикл, когда в камере что-то лежит (но не живых)
                if (_upg.Stats(uid).Has(UpgradeFlags.AutoRun) && _upg.IsPowered(uid))
                {
                    var ch = _container.GetContainer(uid, comp.ChamberId);
                    if (ch.ContainedEntities.Count > 0 && !ch.ContainedEntities.Any(HasComp<MobStateComponent>))
                    {
                        comp.FinishAt = now + TimeSpan.FromSeconds(comp.BaseProcessSeconds / Efficiency(uid) * _upg.Stats(uid).Charge);
                        comp.NextTick = now;
                        SetMode(uid, UpgradeMachineMode.Working);
                    }
                }
                continue;
            }
            var ent = (uid, comp);

            if (!_upg.IsPowered(uid))
            {
                comp.FinishAt = null;
                SetMode(uid, UpgradeMachineMode.Off);
                continue;
            }

            if (now >= comp.NextTick)
            {
                comp.NextTick = now + TimeSpan.FromSeconds(1);
                foreach (var e in _container.GetContainer(uid, comp.ChamberId).ContainedEntities.ToArray())
                {
                    if (!HasComp<MobStateComponent>(e)) continue;
                    var d = new DamageSpecifier();
                    d.DamageDict["Slash"] = 6;
                    _damage.TryChangeDamage(e, d, origin: uid);
                }
            }

            if (now >= at) Finish(ent);
        }
    }

    /// <summary>Выход умножается на статы улучшений (микросхемы, трансформаторы, транзисторы-артефакты).</summary>
    private int Scale(Entity<DegradolatComponent> m, int n)
    {
        var st = _upg.Stats(m);
        var mul = st.Yield * (st.Has(UpgradeFlags.Duplicate) ? 2f : 1f); // «дублирует выход»
        return Math.Max(1, (int) Math.Round(n * mul));
    }

    private void Finish(Entity<DegradolatComponent> ent)
    {
        var comp = ent.Comp;
        comp.FinishAt = null;
        var coords = Transform(ent).Coordinates;
        var chamber = _container.GetContainer(ent, comp.ChamberId);
        var produced = 0;

        foreach (var item in chamber.ContainedEntities.ToArray())
        {
            _container.Remove(item, chamber);
            produced += Degrade(ent, item, coords);
        }

        if (produced == 0)
            Spawn(comp.ScrapProto, coords);

        SetMode(ent, UpgradeMachineMode.Idle);
        _audio.PlayPvs(new SoundPathSpecifier("/Audio/Machines/ding.ogg"), ent);
    }

    private DegradolatRecipePrototype? FindRecipe(EntityUid target)
    {
        _recipes ??= _proto.EnumeratePrototypes<DegradolatRecipePrototype>().ToDictionary(r => r.Source.Id, r => r);
        var id = MetaData(target).EntityPrototype?.ID;
        var guard = 0;
        while (id != null && guard++ < 16)
        {
            if (_recipes.TryGetValue(id, out var r)) return r;
            id = _proto.TryIndex<EntityPrototype>(id, out var p) ? p.Parents?.FirstOrDefault() : null;
        }
        return null;
    }

    private void SpawnProduct(EntProtoId proto, int count, EntityCoordinates coords)
    {
        if (count <= 0) return;
        if (_proto.TryIndex<EntityPrototype>(proto, out var p) && p.Components.ContainsKey("Stack"))
            _stack.SpawnMultipleAtPosition(proto, count, coords);
        else
            for (var i = 0; i < count; i++) Spawn(proto, coords);
    }

    /// <summary>Разбирает одну сущность. Возвращает число созданных предметов/частей.</summary>
    private int Degrade(Entity<DegradolatComponent> machine, EntityUid target, EntityCoordinates coords)
    {
        var made = 0;
        var isMob = HasComp<BodyComponent>(target);

        // 0) установленные модули улучшений вылетают обратно комплектующими — машина-апгрейд разбирается на детали
        if (TryComp<UpgradableMachineComponent>(target, out var upg) && upg.Installed.Count > 0)
        {
            foreach (var v in upg.Installed)
            {
                Spawn($"UpgPart{UpgradeMath.KindOf(v)}{UpgradeMath.TierOf(v):D2}", coords);
                made++;
            }
            upg.Installed.Clear();
            _upg.Refresh((target, upg));
        }

        // 1) то, что надето/в руках
        if (isMob)
        {
            foreach (var worn in _inventory.GetHandOrInventoryEntities(target).ToArray())
            {
                _container.TryRemoveFromContainer(worn);
                _xform.SetCoordinates(worn, coords);
                made++;
            }
        }
        else
        {
            // содержимое (инструменты в тулбоксе и т.п.)
            foreach (var c in _container.GetAllContainers(target).ToArray())
            {
                foreach (var inner in c.ContainedEntities.ToArray())
                {
                    _container.Remove(inner, c);
                    _xform.SetCoordinates(inner, coords);
                    made++;
                }
            }
        }

        // 2) явные рецепты
        var recipe = FindRecipe(target);
        if (recipe != null)
        {
            foreach (var (proto, count) in recipe.Products)
            {
                var cnt = Scale(machine, count);
                SpawnProduct(proto, cnt, coords);
                made += cnt;
            }
        }

        // 3) слёзы клоуна
        if (HasComp<ClumsyComponent>(target) || (MetaData(target).EntityPrototype?.ID.Contains("Clown") ?? false))
        {
            var tears = Scale(machine, _rng.Next(2, 5));
            for (var i = 0; i < tears; i++) Spawn(machine.Comp.TearProto, coords);
            made += tears;
        }

        // 4) универсальный путь: материалы из состава предмета
        if (recipe == null && TryComp<PhysicalCompositionComponent>(target, out var comp))
        {
            foreach (var (matId, volume) in comp.MaterialComposition)
            {
                if (volume < 50 || !_proto.TryIndex<MaterialPrototype>(matId, out var mat) || mat.StackEntity == null) continue;
                var n = Math.Max(1, volume / 100);
                _stack.SpawnMultipleAtPosition(mat.StackEntity.Value, n, coords);
                made += n;
            }
        }

        // 5) органы
        if (isMob)
        {
            _body.GibBody(target, false, launchGibs: false);
            made += 1;
        }
        else
        {
            QueueDel(target);
        }

        return made;
    }
}
