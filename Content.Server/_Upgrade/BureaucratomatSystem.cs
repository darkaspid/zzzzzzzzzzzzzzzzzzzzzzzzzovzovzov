using System.Linq;
using System.Text;
using Content.Server.Power.EntitySystems;
using Content.Shared._Upgrade;
using Content.Shared.Emag.Systems;
using Content.Shared.Examine;
using Content.Shared.Interaction;
using Content.Shared.Item;
using Content.Shared.Paper;
using Content.Shared.Popups;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Upgrade;

/// <summary>
/// Бюрократомат 3000. Положили предмет — выплюнуло 14 форм с описью (до последнего винтика),
/// предмет застрял. Вернуть в машину 14 страниц с печатями Главы Персонала И Капитана — и предмет свободен.
/// </summary>
public sealed partial class BureaucratomatSystem : EntitySystem
{
    [Dependency] UpgradableMachineSystem _upg = default!;
    [Dependency] SharedContainerSystem _container = default!;
    [Dependency] IGameTiming _timing = default!;
    [Dependency] SharedPopupSystem _popup = default!;
    [Dependency] SharedAppearanceSystem _appearance = default!;
    [Dependency] PowerReceiverSystem _power = default!;
    [Dependency] PaperSystem _paper = default!;
    [Dependency] MetaDataSystem _meta = default!;
    [Dependency] SharedAudioSystem _audio = default!;
    [Dependency] IRobustRandom _rng = default!;

    private static readonly string[] Captain = { "captain", "капитан" };
    private static readonly string[] Hop = { "hop", "head of personnel", "глава персонала", "главы персонала" };

    private static readonly string[] Fasteners =
    {
        "винт М{0}х{1}", "гайка М{0}", "шайба {0} мм", "заклёпка {0}х{1}", "пружина (витков: {1})",
        "стопорное кольцо {0} мм", "капля смазки (серия {1})", "заводская пломба №{1}", "резьбовая шпилька М{0}",
    };

    private static readonly string[] Filler =
    {
        "Приложение к форме 7-Б: подтверждение факта существования приложения.",
        "Настоящая строка оставлена пустой в соответствии с регламентом 14/Б.",
        "Сведения об отсутствии сведений см. на странице, которая отсутствует.",
        "Подпись заверяется печатью, печать — подписью, подпись — другой печатью.",
        "Копия описи копии описи подлежит описи.",
        "Перечень перечней составляется в трёх экземплярах, один из которых — этот.",
    };

    public override void Initialize()
    {
        SubscribeLocalEvent<BureaucratomatComponent, ComponentInit>(OnInit);
        SubscribeLocalEvent<BureaucratomatComponent, InteractUsingEvent>(OnInteractUsing);
        SubscribeLocalEvent<BureaucratomatComponent, ExaminedEvent>(OnExamined);
        SubscribeLocalEvent<BureaucratomatComponent, GotEmaggedEvent>(OnEmagged);
    }

    private void OnInit(Entity<BureaucratomatComponent> ent, ref ComponentInit args)
        => _container.EnsureContainer<ContainerSlot>(ent, ent.Comp.ChamberId);

    private ContainerSlot Slot(Entity<BureaucratomatComponent> ent) => _container.GetContainer(ent, ent.Comp.ChamberId) as ContainerSlot ?? throw new InvalidOperationException();

    private void SetMode(EntityUid uid, UpgradeMachineMode mode) => _appearance.SetData(uid, UpgradeMachineVisuals.Mode, mode);

    private void OnInteractUsing(Entity<BureaucratomatComponent> ent, ref InteractUsingEvent args)
    {
        if (args.Handled) return;
        var comp = ent.Comp;

        if (TryComp<BureaucratPageComponent>(args.Used, out var page))
        {
            args.Handled = true;
            AcceptPage(ent, args.User, args.Used, page);
            return;
        }

        // Бумага с печатями, но не форма Бюрократомата — не «новое дело», а ошибка игрока: объясняем и не глотаем.
        if (TryComp<PaperComponent>(args.Used, out var usedPaper) && usedPaper.StampedBy.Count > 0)
        {
            args.Handled = true;
            _popup.PopupEntity("Это не форма Бюрократомата. Печати нужно ставить на страницы описи, которые машина выдала.", ent, args.User, PopupType.MediumCaution);
            return;
        }

        if (!HasComp<ItemComponent>(args.Used)) return;
        args.Handled = true;

        if (!_upg.IsPowered(ent)) { _popup.PopupEntity("Нет питания. Бюрократия остановилась.", ent, args.User); return; }
        var slot = Slot(ent);
        if (slot.ContainedEntity != null || comp.Printing) { _popup.PopupEntity("Предыдущее дело ещё не закрыто.", ent, args.User); return; }
        if (!_container.Insert(args.Used, slot)) return;

        BuildPages(ent, args.Used);
        comp.Printing = true;
        comp.Printed = 0;
        comp.Approved.Clear();
        comp.NextPrint = _timing.CurTime + TimeSpan.FromSeconds(1.5);
        SetMode(ent, UpgradeMachineMode.Working);
        _audio.PlayPvs(new SoundPathSpecifier("/Audio/Machines/printer.ogg"), ent);
        _popup.PopupEntity("«Дело принято к рассмотрению». Выдача описи начата.", ent, args.User, PopupType.Medium);
    }

    private void BuildPages(Entity<BureaucratomatComponent> ent, EntityUid item)
    {
        var comp = ent.Comp;
        var bs = _upg.Stats(ent.Owner);
        comp.ActivePages = bs.Has(UpgradeFlags.Infinite) ? 1 : Math.Max(1, (int) Math.Round(comp.Pages * bs.Resource));
        var lines = new List<string>();
        var counter = 0;
        Describe(item, 0, lines, ref counter);

        comp.FormId = $"БМ-{_rng.Next(1000, 9999)}";
        comp.PageTexts.Clear();
        var perPage = Math.Max(6, (int) Math.Ceiling(lines.Count / (double) comp.ActivePages));

        for (var p = 1; p <= comp.ActivePages; p++)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"[head=2]ФОРМА {comp.FormId}/{p}[/head]");
            sb.AppendLine($"[bold]Бюрократомат 3000[/bold] — опись вложения. Страница [bold]{p}[/bold] из {comp.ActivePages}.");
            sb.AppendLine($"[bold]Основной предмет:[/bold] {Name(item)}");
            sb.AppendLine();

            var chunk = lines.Skip((p - 1) * perPage).Take(perPage).ToList();
            if (chunk.Count == 0) chunk.Add(Filler[_rng.Next(Filler.Length)]);
            while (chunk.Count < 6) chunk.Add(Filler[_rng.Next(Filler.Length)]);
            foreach (var l in chunk) sb.AppendLine(l);

            sb.AppendLine();
            sb.AppendLine("[italic]Для выдачи предмета требуются печати: Главы Персонала и Капитана. Без обеих печатей страница недействительна. Верните страницу в машину.[/italic]");
            comp.PageTexts.Add(sb.ToString());
        }
    }

    private void Describe(EntityUid ent, int depth, List<string> lines, ref int counter)
    {
        if (depth > 5 || lines.Count > 900) return;
        counter++;
        var meta = MetaData(ent);
        var name = meta.EntityName;
        var proto = meta.EntityPrototype?.ID ?? "—";
        var pad = new string(' ', depth * 2) + (depth > 0 ? "└ " : "");
        lines.Add($"{pad}{counter}. {name} [{proto}]");

        var h = (uint) name.GetHashCode();
        var n = 2 + (int) (h % 5);
        for (var i = 0; i < n; i++)
        {
            var kind = Fasteners[(int) ((h + (uint) i * 7u) % (uint) Fasteners.Length)];
            var a = 2 + (h + (uint) i) % 9;
            var b = 1 + (h >> 3) % 12 + (uint) i;
            lines.Add(new string(' ', depth * 2 + 3) + "· " + string.Format(kind, a, b));
        }

        foreach (var c in _container.GetAllContainers(ent).ToArray())
            foreach (var inner in c.ContainedEntities.ToArray())
                Describe(inner, depth + 1, lines, ref counter);
    }

    private static bool HasStamp(PaperComponent paper, string[] keys)
    {
        foreach (var s in paper.StampedBy)
        {
            // StampedName — loc-ключ вида stamp-component-stamped-name-captain; проверяем и ключ, и перевод.
            var candidates = new[] { s.StampedName, Robust.Shared.Localization.Loc.GetString(s.StampedName) };
            foreach (var c in candidates)
                foreach (var k in keys)
                    if (c.Contains(k, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    private void AcceptPage(Entity<BureaucratomatComponent> ent, EntityUid user, EntityUid paperUid, BureaucratPageComponent page)
    {
        var comp = ent.Comp;
        if (page.Machine != ent.Owner) { _popup.PopupEntity("Эта форма выдана другим бюрократом. Не наш бланк.", ent, user); return; }
        if (comp.Printing) { _popup.PopupEntity("Подождите, печать ещё не закончена.", ent, user); return; }
        if (!TryComp<PaperComponent>(paperUid, out var paper)) return;

        var missing = new List<string>();
        if (!HasStamp(paper, Hop)) missing.Add("Главы Персонала");
        if (!HasStamp(paper, Captain)) missing.Add("Капитана");
        if (missing.Count > 0)
        {
            _audio.PlayPvs(new SoundPathSpecifier("/Audio/Machines/buzz-sigh.ogg"), ent);
            _popup.PopupEntity($"Страница {page.Page}: не хватает печати {string.Join(" и ", missing)}. Отказано.", ent, user, PopupType.MediumCaution);
            return;
        }

        comp.Approved.Add(page.Page);
        QueueDel(paperUid);
        _popup.PopupEntity($"Страница {page.Page} принята ({comp.Approved.Count}/{comp.ActivePages}).", ent, user);
        _audio.PlayPvs(new SoundPathSpecifier("/Audio/Machines/scan_finish.ogg"), ent);

        if (comp.Approved.Count >= comp.ActivePages) Release(ent, false);
    }

    private void Release(Entity<BureaucratomatComponent> ent, bool emag)
    {
        var slot = Slot(ent);
        if (slot.ContainedEntity is { } item)
            _container.Remove(item, slot);
        ent.Comp.Approved.Clear();
        ent.Comp.Printing = false;
        SetMode(ent, UpgradeMachineMode.Idle);
        _audio.PlayPvs(new SoundPathSpecifier("/Audio/Machines/ding.ogg"), ent);
        _popup.PopupEntity(emag ? "ОШИБКА БЮРОКРАТИИ: дело закрыто без оснований!" : "Дело закрыто. Предмет выдан. Хорошего дня.", ent, PopupType.Medium);
    }

    private void OnEmagged(Entity<BureaucratomatComponent> ent, ref GotEmaggedEvent args)
    {
        if (Slot(ent).ContainedEntity == null) return;
        args.Handled = true;
        Spawn("EffectSparks", Transform(ent).Coordinates);
        Release(ent, true);
    }

    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;
        var q = EntityQueryEnumerator<BureaucratomatComponent>();
        while (q.MoveNext(out var uid, out var comp))
        {
            var mode = _appearance.TryGetData<UpgradeMachineMode>(uid, UpgradeMachineVisuals.Mode, out var m) ? m : UpgradeMachineMode.Off;
            if (!_upg.IsPowered(uid))
            {
                if (mode != UpgradeMachineMode.Off) SetMode(uid, UpgradeMachineMode.Off);
                continue;
            }
            if (!comp.Printing && mode == UpgradeMachineMode.Off) SetMode(uid, UpgradeMachineMode.Idle);
            if (!comp.Printing || now < comp.NextPrint) continue;

            if (comp.Printed >= comp.ActivePages)
            {
                comp.Printing = false;
                SetMode(uid, UpgradeMachineMode.Idle);
                _popup.PopupEntity("Опись выдана. Ожидаются печати Главы Персонала и Капитана на всех страницах.", uid, PopupType.Medium);
                continue;
            }

            var coords = Transform(uid).Coordinates;
            var paper = Spawn(comp.PaperProto, coords);
            comp.Printed++;
            _meta.SetEntityName(paper, $"Форма {comp.FormId}/{comp.Printed} из {comp.ActivePages}");
            if (TryComp<PaperComponent>(paper, out var pc))
                _paper.SetContent((paper, pc), comp.PageTexts[comp.Printed - 1]);
            var page = EnsureComp<BureaucratPageComponent>(paper);
            page.Machine = uid;
            page.Page = comp.Printed;
            _audio.PlayPvs(new SoundPathSpecifier("/Audio/Machines/printer.ogg"), uid);
            var st = _upg.Stats(uid);
            var dup = st.Has(UpgradeFlags.Duplicate) ? 0.5f : 1f; // «дублирует выход»: печать вдвое быстрее
            comp.NextPrint = now + TimeSpan.FromSeconds(comp.PrintInterval * st.Charge / _upg.Tempo(uid) * dup);
        }
    }

    private void OnExamined(Entity<BureaucratomatComponent> ent, ref ExaminedEvent args)
    {
        var c = ent.Comp;
        if (Slot(ent).ContainedEntity == null)
            args.PushMarkup("Бюрократомат ждёт дело. Положите предмет — и приготовьтесь к 14 страницам.");
        else
            args.PushMarkup($"Внутри застрял предмет. Принято страниц: [color=yellow]{c.Approved.Count}/{c.ActivePages}[/color]. Нужны печати Главы Персонала и Капитана.");
    }
}
