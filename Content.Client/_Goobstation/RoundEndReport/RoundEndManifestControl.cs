// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using System.Numerics;
using Content.Client.Resources;
using Content.Shared._Goobstation.RoundEndReport;
using Content.Shared.Roles;
using Content.Shared.Roles.Jobs;
using Content.Shared.StatusIcon;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Utility;
using static Robust.Client.UserInterface.Controls.BoxContainer;
using PlayerInfo = Content.Shared.GameTicking.RoundEndMessageEvent.RoundEndPlayerInfo;

namespace Content.Client._Goobstation.RoundEndReport;

/// <summary>
/// Personnel report: summary, search, filters and a card per player grouped by department.
/// All player-controlled strings are added as plain text, never parsed as markup.
/// </summary>
public sealed class RoundEndManifestControl : BoxContainer
{
    private const string Art = "/Textures/_Goobstation/Interface/RoundEndReport/";
    private const int QuoteCount = 12;
    private const string PixelFont = "/Fonts/Boxfont-round/Boxfont Round.ttf";

    private static readonly Color Ink = Color.FromHex("#e8e6df");
    private static readonly Color Faded = Color.FromHex("#8f95a3");
    private static readonly Color Good = Color.FromHex("#6fcf6a");
    private static readonly Color Warn = Color.FromHex("#e6b447");
    private static readonly Color Bad = Color.FromHex("#e5605a");
    private static readonly Color Info = Color.FromHex("#7fa8ff");

    private readonly IEntityManager _entities;
    private readonly IResourceCache _cache;
    private readonly Font _small;
    private readonly Font _medium;
    private readonly Font _large;
    private readonly List<Section> _sections = new();
    private readonly LineEdit _search;
    private Filter _filter = Filter.All;

    private enum Filter { All, Antags, Dead, Evacuated, Observers }

    private sealed record Card(Control Control, PlayerInfo Info, string SearchText);
    private sealed record Section(Control Header, List<Card> Cards);
    private sealed record Group(string Title, Color Color, int Order);

    public RoundEndManifestControl(PlayerInfo[] players, IEntityManager entities)
    {
        _entities = entities;
        _cache = IoCManager.Resolve<IResourceCache>();
        _small = _cache.GetFont(PixelFont, 10);
        _medium = _cache.GetFont(PixelFont, 13);
        _large = _cache.GetFont(PixelFont, 16);
        Orientation = LayoutOrientation.Vertical;

        var root = new BoxContainer
        {
            Orientation = LayoutOrientation.Vertical,
            SeparationOverride = 6,
            Margin = new Thickness(8),
            VerticalExpand = true,
        };
        AddChild(root);

        root.AddChild(MakeSummary(players));

        _search = new LineEdit { PlaceHolder = Loc.GetString("round-end-report-search"), HorizontalExpand = true };
        _search.OnTextChanged += _ => ApplyFilter();
        root.AddChild(_search);

        var buttons = new BoxContainer { Orientation = LayoutOrientation.Horizontal, SeparationOverride = 3 };
        var chips = new List<(Filter Filter, Button Button)>();
        foreach (var filter in Enum.GetValues<Filter>())
        {
            var count = players.Count(p => Matches(p, filter));
            var button = PixelButton($"{Loc.GetString($"round-end-report-filter-{filter.ToString().ToLowerInvariant()}")} {count}");
            button.HorizontalExpand = true;
            button.OnPressed += _ =>
            {
                _filter = filter;
                foreach (var (other, chip) in chips)
                {
                    Paint(chip, other == _filter);
                }

                ApplyFilter();
            };
            Paint(button, filter == _filter);
            chips.Add((filter, button));
            buttons.AddChild(button);
        }
        root.AddChild(buttons);

        var list = new BoxContainer { Orientation = LayoutOrientation.Vertical, HorizontalExpand = true };
        var scroll = new ScrollContainer { VerticalExpand = true, HScrollEnabled = false };
        scroll.AddChild(list);
        root.AddChild(scroll);

        var prototypes = IoCManager.Resolve<IPrototypeManager>();
        var jobs = entities.System<SharedJobSystem>();

        foreach (var group in players
                     .GroupBy(p => GetGroup(p, jobs))
                     .OrderBy(g => g.Key.Order)
                     .ThenBy(g => g.Key.Title))
        {
            var color = Readable(group.Key.Color);
            var header = MakeSectionHeader(group.Key.Title, group.Count(), color);
            list.AddChild(header);

            var cards = new List<Card>();
            foreach (var player in group.OrderBy(p => p.PlayerICName))
            {
                var card = MakeCard(player, color, prototypes);
                cards.Add(card);
                list.AddChild(card.Control);
            }

            _sections.Add(new Section(header, cards));
        }
    }

    private static Group GetGroup(PlayerInfo player, SharedJobSystem jobs)
    {
        if (player.Observer)
            return new Group(Loc.GetString("round-end-report-group-observers"), Faded, int.MaxValue);

        if (player.Antag)
            return new Group(Loc.GetString("round-end-report-group-antags"), Bad, int.MinValue);

        foreach (var job in player.Report?.Jobs ?? new List<string>())
        {
            if (jobs.TryGetPrimaryDepartment(job, out var department) || jobs.TryGetDepartment(job, out department))
                return new Group(Loc.GetString(department.Name), department.Color, -department.Weight);
        }

        return new Group(Loc.GetString("round-end-report-group-other"), Faded, int.MaxValue - 1);
    }

    private void ApplyFilter()
    {
        var query = _search.Text.Trim();
        foreach (var section in _sections)
        {
            var any = false;
            foreach (var card in section.Cards)
            {
                var info = card.Info;
                var matches = Matches(info, _filter);

                card.Control.Visible = matches && card.SearchText.Contains(query, StringComparison.CurrentCultureIgnoreCase);
                any |= card.Control.Visible;
            }

            section.Header.Visible = any;
        }
    }

    private static bool Matches(PlayerInfo info, Filter filter) => filter switch
    {
        Filter.Antags => info.Antag,
        Filter.Dead => IsDead(info.Report),
        Filter.Evacuated => Survived(info.Report) && info.Report!.Whereabouts == RoundEndWhereabouts.Evacuated,
        Filter.Observers => info.Observer,
        _ => true,
    };

    private static bool IsDead(RoundEndPlayerReport? report)
        => report?.Condition is RoundEndCondition.Dead or RoundEndCondition.Destroyed;

    private static bool Survived(RoundEndPlayerReport? report)
        => report?.Condition is RoundEndCondition.Alive or RoundEndCondition.Critical;

    private Control MakeSummary(PlayerInfo[] players)
    {
        var crew = players.Where(p => !p.Observer).ToArray();
        var box = new BoxContainer { Orientation = LayoutOrientation.Vertical, SeparationOverride = 4 };

        var tiles = new BoxContainer { Orientation = LayoutOrientation.Horizontal, SeparationOverride = 4 };
        tiles.AddChild(Counter("round-end-report-tile-crew", crew.Length, Ink));
        tiles.AddChild(Counter("round-end-report-tile-alive", crew.Count(p => Survived(p.Report)), Good));
        tiles.AddChild(Counter("round-end-report-tile-dead", crew.Count(p => IsDead(p.Report)), Bad));
        tiles.AddChild(Counter("round-end-report-tile-evacuated", crew.Count(p => Matches(p, Filter.Evacuated)), Info));
        tiles.AddChild(Counter("round-end-report-tile-antags", crew.Count(p => p.Antag), Bad));
        box.AddChild(tiles);

        var records = new BoxContainer { Orientation = LayoutOrientation.Vertical, Margin = new Thickness(10, 6) };
        AddRecord(records, crew, "round-end-report-record-medic", r => r.HealingDone);
        AddRecord(records, crew, "round-end-report-record-damage", r => r.DamageDealt);
        AddRecord(records, crew, "round-end-report-record-deaths", r => r.Deaths);
        if (records.ChildCount > 0)
            box.AddChild(Framed("inset", records));

        box.AddChild(MakeQuote(players));

        return box;
    }

    /// <summary>
    /// Somebody's real last words if there were any, otherwise a line from the corporate handbook.
    /// </summary>
    private Control MakeQuote(PlayerInfo[] players)
    {
        var random = IoCManager.Resolve<IRobustRandom>();
        var spoken = players.Where(p => !p.Observer && IsDead(p.Report) && !string.IsNullOrWhiteSpace(p.LastWords)).ToArray();

        string quote, author;
        if (spoken.Length > 0)
        {
            var player = spoken[random.Next(spoken.Length)];
            quote = player.LastWords!;
            author = player.PlayerICName ?? player.PlayerOOCName;
        }
        else
        {
            quote = Loc.GetString($"round-end-report-quote-{random.Next(1, QuoteCount + 1)}");
            author = Loc.GetString("round-end-report-quote-author");
        }

        var box = new BoxContainer { Orientation = LayoutOrientation.Vertical, Margin = new Thickness(12, 8), SeparationOverride = 2 };
        box.AddChild(Text($"«{quote}»", Ink));
        box.AddChild(PixelText($"- {author}", _small, Faded, HAlignment.Right));
        return Framed("inset", box);
    }

    private Control Counter(string caption, int value, Color color)
    {
        var box = new BoxContainer { Orientation = LayoutOrientation.Vertical, Margin = new Thickness(4, 6) };
        box.AddChild(PixelText(value.ToString(), _large, value == 0 ? Faded : color, HAlignment.Center));
        box.AddChild(PixelText(Loc.GetString(caption), _small, Faded, HAlignment.Center));

        var tile = Framed("panel", box);
        tile.HorizontalExpand = true;
        return tile;
    }

    private Control MakeSectionHeader(string title, int count, Color color)
    {
        var row = new BoxContainer
        {
            Orientation = LayoutOrientation.Horizontal,
            SeparationOverride = 8,
            Margin = new Thickness(0, 10, 0, 4),
        };
        row.AddChild(PixelText(title.ToUpper(), _medium, color));
        row.AddChild(PixelText(count.ToString(), _small, Faded));
        row.AddChild(new PanelContainer
        {
            PanelOverride = new StyleBoxFlat { BackgroundColor = color.WithAlpha(0.45f) },
            MinSize = new Vector2(0, 2),
            HorizontalExpand = true,
            VerticalAlignment = VAlignment.Center,
        });
        return row;
    }

    private void AddRecord(Control parent, PlayerInfo[] crew, string key, Func<RoundEndPlayerReport, float> value)
    {
        var best = crew.Where(p => p.Report != null).OrderByDescending(p => value(p.Report!)).FirstOrDefault();
        if (best.Report == null || value(best.Report) < 1)
            return;

        parent.AddChild(Text(Loc.GetString(key,
            ("name", best.PlayerICName ?? best.PlayerOOCName),
            ("value", (int) MathF.Round(value(best.Report)))), Info));
    }

    private Card MakeCard(PlayerInfo player, Color accent, IPrototypeManager prototypes)
    {
        var report = player.Report;
        var role = Loc.GetString(player.Role);
        var jobs = new List<JobPrototype>();
        foreach (var id in report?.Jobs ?? new List<string>())
        {
            if (prototypes.TryIndex<JobPrototype>(id, out var proto))
                jobs.Add(proto);
        }
        var jobNames = jobs.Select(j => j.LocalizedName).ToList();

        // Antags keep their cover job visible next to the antag role.
        var antagRoles = string.Empty;
        if (player.Antag)
        {
            antagRoles = report?.AntagRoles is { Count: > 0 } list ? string.Join(", ", list) : role;
            role = jobNames.Count > 0 ? string.Join(", ", jobNames) : antagRoles;
        }

        var row = new BoxContainer { Orientation = LayoutOrientation.Horizontal, SeparationOverride = 10 };

        if (player.PlayerNetEntity is { } net)
        {
            var photo = new PanelContainer { PanelOverride = Skin("inset", 12), VerticalAlignment = VAlignment.Top };
            photo.AddChild(new SpriteView(net, _entities)
            {
                OverrideDirection = Direction.South,
                SetSize = new Vector2(72, 72),
                Stretch = SpriteView.StretchMode.Fill,
                Margin = new Thickness(4),
            });
            row.AddChild(photo);
        }

        var body = new BoxContainer { Orientation = LayoutOrientation.Vertical, HorizontalExpand = true, SeparationOverride = 3 };
        row.AddChild(body);

        var name = PixelText(player.PlayerICName ?? player.PlayerOOCName, _large, Ink);
        name.ClipText = true;
        body.AddChild(name);

        var identity = new BoxContainer { Orientation = LayoutOrientation.Horizontal, SeparationOverride = 5 };
        if (jobs.Count > 0 && prototypes.TryIndex<JobIconPrototype>(jobs[0].Icon, out var jobIcon))
        {
            identity.AddChild(new TextureRect
            {
                Texture = _entities.System<SpriteSystem>().Frame0(jobIcon.Icon),
                TextureScale = new Vector2(2, 2),
                VerticalAlignment = VAlignment.Center,
            });
        }
        identity.AddChild(PixelText(role, _medium, accent));
        body.AddChild(identity);
        body.AddChild(Text($"ckey: {player.PlayerOOCName}", Faded));

        if (player.Antag)
            body.AddChild(Text(antagRoles, Bad));

        if (report != null && !player.Observer)
        {
            var marks = new BoxContainer { Orientation = LayoutOrientation.Horizontal, SeparationOverride = 10 };
            if (report.Whereabouts != RoundEndWhereabouts.Unknown)
            {
                marks.AddChild(PixelText(Loc.GetString($"round-end-report-where-{report.Whereabouts.ToString().ToLowerInvariant()}"),
                    _small, report.Whereabouts == RoundEndWhereabouts.Evacuated ? Info : Ink));
            }
            if (report.Detained)
                marks.AddChild(PixelText(Loc.GetString("round-end-report-detained"), _small, Warn));
            if (report.Disconnected)
                marks.AddChild(PixelText(Loc.GetString("round-end-report-disconnected"), _small, Faded));
            body.AddChild(marks);

            if (report.Objectives.Count > 0 && report.Objectives.All(o => o.Progress != null))
            {
                var done = report.Objectives.Count(o => o.Progress >= 0.999f);
                body.AddChild(Text(
                    Loc.GetString("round-end-report-objectives-short", ("done", done), ("total", report.Objectives.Count)),
                    done == report.Objectives.Count ? Good : done > 0 ? Warn : Bad));
            }
        }

        if (report?.Death is { } death)
            body.AddChild(Text(DescribeDeathShort(death), IsDead(report) ? Bad : Warn));

        if (!string.IsNullOrWhiteSpace(player.LastWords))
            body.AddChild(Text($"«{player.LastWords}»", Faded));

        var content = new BoxContainer { Orientation = LayoutOrientation.Vertical, SeparationOverride = 6 };
        content.AddChild(row);

        if (!player.Observer)
        {
            var side = new BoxContainer { Orientation = LayoutOrientation.Vertical, SeparationOverride = 8, VerticalAlignment = VAlignment.Top };
            if (report != null)
                side.AddChild(MakeStamp(report.Condition));

            var toggle = PixelButton(Loc.GetString("round-end-report-details"));
            toggle.HorizontalAlignment = HAlignment.Right;
            Paint(toggle, false);
            side.AddChild(toggle);
            row.AddChild(side);

            Control? details = null;
            var open = false;
            // Built on first use: large rounds have hundreds of cards.
            toggle.OnPressed += _ =>
            {
                open = !open;
                if (details == null)
                {
                    details = MakeDetails(player, string.Join(", ", jobNames));
                    content.AddChild(details);
                }

                details.Visible = open;
                Paint(toggle, open);
            };
        }

        var search = $"{player.PlayerICName} {player.PlayerOOCName} {role} {antagRoles} {string.Join(' ', jobNames)}";
        content.Margin = new Thickness(10, 9, 10, 10);
        content.HorizontalExpand = true;
        var striped = new BoxContainer { Orientation = LayoutOrientation.Horizontal };
        striped.AddChild(new PanelContainer
        {
            PanelOverride = new StyleBoxFlat { BackgroundColor = accent },
            MinSize = new Vector2(4, 0),
            Margin = new Thickness(4, 4, 0, 4),
        });
        striped.AddChild(content);
        var panel = Framed("panel", striped);
        panel.Margin = new Thickness(0, 0, 0, 5);
        return new Card(panel, player, search);
    }

    private Control MakeStamp(RoundEndCondition condition)
    {
        var color = condition switch
        {
            RoundEndCondition.Alive => Good,
            RoundEndCondition.Critical => Warn,
            RoundEndCondition.Dead or RoundEndCondition.Destroyed => Bad,
            _ => Faded,
        };
        var style = Skin("stamp", 12);
        style.Modulate = color;
        var label = PixelText(Loc.GetString($"round-end-report-condition-{condition.ToString().ToLowerInvariant()}"),
            _large, color, HAlignment.Center);
        label.Margin = new Thickness(14, 10);
        return new PanelContainer { PanelOverride = style, HorizontalAlignment = HAlignment.Right, Children = { label } };
    }

    private static string CauseName(string? type)
    {
        if (type == null)
            return Loc.GetString("round-end-report-cause-unknown");

        return Loc.TryGetString($"round-end-report-cause-{type.ToLowerInvariant()}", out var name) ? name : type;
    }

    private static string Clock(TimeSpan time) => $"{(int) time.TotalHours:00}:{time.Minutes:00}:{time.Seconds:00}";

    private static string DescribeDeathShort(RoundEndDeath death)
    {
        var text = Loc.GetString("round-end-report-death-short",
            ("time", Clock(death.Time)),
            ("cause", CauseName(death.UnderlyingCause ?? death.ImmediateCause)));

        if (death.Gibbed)
            text += " " + Loc.GetString("round-end-report-gibbed");

        return text;
    }

    private BoxContainer MakeDetails(PlayerInfo player, string jobs)
    {
        var box = new BoxContainer { Orientation = LayoutOrientation.Vertical, SeparationOverride = 3, Margin = new Thickness(0, 2) };
        var report = player.Report;
        box.AddChild(Rule());

        void Line(string key, string value, Color? color = null)
        {
            var line = new BoxContainer { Orientation = LayoutOrientation.Horizontal, SeparationOverride = 8 };
            line.AddChild(new Label
            {
                Text = Loc.GetString(key),
                FontOverride = _small,
                FontColorOverride = Faded,
                MinSize = new Vector2(190, 0),
                VerticalAlignment = VAlignment.Top,
            });
            line.AddChild(Text(value, color));
            box.AddChild(line);
        }

        // Always present, so that the file of an uneventful shift is not blank.
        Header(box, "round-end-report-section-record");
        Line("round-end-report-field-job", jobs.Length > 0 ? jobs : Loc.GetString(player.Role));
        Line("round-end-report-field-ckey", player.PlayerOOCName);
        if (report != null)
        {
            Line("round-end-report-field-state",
                Loc.GetString($"round-end-report-condition-{report.Condition.ToString().ToLowerInvariant()}"));
        }
        if (report is { Death: null, Objectives.Count: 0, Victims.Count: 0 })
            box.AddChild(Text(Loc.GetString("round-end-report-no-incidents"), Faded));

        if (report?.Death is { } death)
        {
            Header(box, "round-end-report-section-death");
            Line("round-end-report-immediate", CauseName(death.ImmediateCause));
            if (death.UnderlyingCause != null)
                Line("round-end-report-underlying", CauseName(death.UnderlyingCause));
            if (death.Killer != null)
            {
                var killer = death.KillerJob == null ? death.Killer : $"{death.Killer} ({death.KillerJob})";
                Line("round-end-report-killer", killer, Bad);
            }
            if (death.Weapon != null)
                Line("round-end-report-weapon", death.Weapon);
            if (death.SelfInflicted)
                box.AddChild(Text(Loc.GetString("round-end-report-self-inflicted"), Warn));
            if (death.Location != null)
                Line("round-end-report-location", FormattedMessage.RemoveMarkupPermissive(death.Location));

            var conditions = new List<string>();
            if (death.Pressure is { } pressure)
            {
                if (pressure < 20)
                    conditions.Add(Loc.GetString("round-end-report-vacuum"));
                else if (pressure > 325)
                    conditions.Add(Loc.GetString("round-end-report-high-pressure"));
            }
            if (death.Temperature is { } temperature && death.Pressure >= 20)
            {
                if (temperature < 260)
                    conditions.Add(Loc.GetString("round-end-report-freezing"));
                else if (temperature > 360)
                    conditions.Add(Loc.GetString("round-end-report-heat"));
            }
            if (death.OnFire)
                conditions.Add(Loc.GetString("round-end-report-on-fire"));
            if (death.BloodLevel is { } blood && blood < 0.8f)
                conditions.Add(Loc.GetString("round-end-report-blood", ("percent", (int) MathF.Round(blood * 100))));
            if (conditions.Count > 0)
                Line("round-end-report-conditions", string.Join(", ", conditions));
        }

        var damage = player.DamagePerGroup?
            .Select(kv => (Type: kv.Key.ToString(), Value: kv.Value.Float()))
            .Where(d => d.Value >= 0.5f)
            .OrderByDescending(d => d.Value)
            .ToList();
        if (damage is { Count: > 0 })
        {
            Header(box, "round-end-report-section-damage");
            foreach (var (type, value) in damage)
            {
                Line($"round-end-report-group-damage-{type.ToLowerInvariant()}", MathF.Round(value).ToString(), Bad);
            }
        }

        if (report == null)
            return box;

        if (report.Deaths > 0 || report.DamageDealt >= 1 || report.HealingDone >= 1 || report.Victims.Count > 0)
        {
            Header(box, "round-end-report-section-stats");
            box.AddChild(Text(Loc.GetString("round-end-report-stats",
                ("deaths", report.Deaths),
                ("revivals", report.Revivals),
                ("dealt", (int) MathF.Round(report.DamageDealt)),
                ("healed", (int) MathF.Round(report.HealingDone)))));
            if (report.Victims.Count > 0)
                Line("round-end-report-victims", string.Join(", ", report.Victims), Bad);
        }

        if (report.Objectives.Count > 0)
        {
            Header(box, "round-end-report-section-objectives");
            foreach (var objective in report.Objectives)
            {
                var (key, color) = objective.Progress switch
                {
                    null => ("round-end-report-objective-hidden", Ink),
                    >= 0.999f => ("round-end-report-objective-done", Good),
                    > 0f => ("round-end-report-objective-partial", Warn),
                    _ => ("round-end-report-objective-failed", Bad),
                };
                var percent = (int) MathF.Floor((objective.Progress ?? 0f) * 100);

                var label = Loc.GetString(key, ("percent", percent)).ToUpper();
                box.AddChild(Text($"[{label}] {FormattedMessage.RemoveMarkupPermissive(objective.Title)}", color));
                if (!string.IsNullOrWhiteSpace(objective.Description))
                    box.AddChild(Text(FormattedMessage.RemoveMarkupPermissive(objective.Description), Faded));
            }
        }

        return box;
    }

    private void Header(Control parent, string key)
    {
        var label = PixelText(Loc.GetString(key).ToUpper(), _medium, Info);
        label.Margin = new Thickness(0, 6, 0, 1);
        parent.AddChild(label);
    }

    private static Control Rule()
    {
        return new PanelContainer
        {
            PanelOverride = new StyleBoxFlat { BackgroundColor = Faded.WithAlpha(0.55f) },
            MinSize = new Vector2(0, 2),
            Margin = new Thickness(0, 2),
        };
    }

    /// <summary>Word-wrapped text that is never interpreted as markup.</summary>
    private static RichTextLabel Text(string text, Color? color = null)
    {
        var message = new FormattedMessage();
        message.PushColor(color ?? Ink);
        message.AddText(text);
        message.Pop();

        var label = new RichTextLabel { HorizontalExpand = true };
        label.SetMessage(message);
        return label;
    }

    private static Label PixelText(string text, Font font, Color color, HAlignment align = HAlignment.Left)
    {
        return new Label { Text = text, FontOverride = font, FontColorOverride = color, HorizontalAlignment = align };
    }

    private StyleBoxTexture Skin(string name, float patch)
    {
        var style = new StyleBoxTexture { Texture = _cache.GetTexture($"{Art}{name}.png") };
        style.SetPatchMargin(StyleBox.Margin.All, patch);
        return style;
    }

    private PanelContainer Framed(string skin, Control child)
    {
        var style = Skin(skin, 12);
        style.Mode = StyleBoxTexture.StretchMode.Tile;
        return new PanelContainer { PanelOverride = style, Children = { child } };
    }

    private Button PixelButton(string text)
    {
        // The station stylesheet tints buttons per state; white keeps the pixel art untouched.
        var button = new Button { Text = text, ModulateSelfOverride = Color.White };
        button.Label.FontOverride = _small;
        return button;
    }

    private void Paint(Button button, bool active)
    {
        var style = Skin(active ? "button_on" : "button", 8);
        style.SetContentMarginOverride(StyleBox.Margin.Horizontal, 10);
        style.SetContentMarginOverride(StyleBox.Margin.Vertical, 5);
        button.StyleBoxOverride = style;
        button.Label.FontColorOverride = active ? Color.White : Faded;
    }

    /// <summary>Some department colours (e.g. CentCom navy) are unreadable on a dark window.</summary>
    private static Color Readable(Color color)
    {
        var luminance = 0.299f * color.R + 0.587f * color.G + 0.114f * color.B;
        return luminance >= 0.5f
            ? color
            : Color.InterpolateBetween(color, Color.White, (0.55f - luminance) / (1f - luminance));
    }
}
