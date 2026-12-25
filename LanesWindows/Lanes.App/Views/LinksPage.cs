using System.Windows;
using System.Windows.Controls;
using Lanes.Core;

namespace Lanes.App;

/// <summary>Which account a claude:// link opens in, and the links that came lately with the reason for their account.</summary>
sealed class LinksPage(MainWindow window) : Page(window)
{
    enum Part { Rules, Log }

    /// <summary>How many more links a click on "Daha eskileri göster" brings.</summary>
    const int Batch = 60;

    /// <summary>The badge and arrow of a rule that is switched off are as faint as disabled controls.</summary>
    const double Faded = 0.45;

    Part part;
    int shown = Batch;

    LinkRules Rules => Controller.Settings.LinkRules;

    /// <summary>What there is room for: <see cref="Table"/> for the log's columns and a rule's account beside its text, <see cref="Pairs"/> also for two kinds side by side.</summary>
    enum Room { Narrow, Table, Pairs }

    Room room = Room.Pairs;
    bool Wide => room != Room.Narrow;

    public override void ShowPart(string name)
    {
        if (Enum.TryParse<Part>(name, ignoreCase: true, out var chosen)) part = chosen;
    }

    /// <summary>Builds for the width there is before anything is drawn, so that a narrow window never shows the wide layout.</summary>
    protected override Size MeasureOverride(Size available)
    {
        var now = available.Width >= 800 ? Room.Pairs : available.Width >= 660 ? Room.Table : Room.Narrow;
        if (now != room)
        {
            room = now;
            Rebuild();
        }
        return base.MeasureOverride(available);
    }

    protected override UIElement Build()
    {
        var tabs = Ui.Tabs([(Part.Rules, L.S("Kurallar", "Rules")), (Part.Log, L.S("Son bağlantılar", "Recent links"))], part, chosen => { part = chosen; Rebuild(fromTop: true); });
        return Frame(L.S("Bağlantılar", "Links"), L.S("claude:// bağlantılarının hangi hesapta açılacağını seç.", "Choose which account claude:// links open in."), null,
            part == Part.Log ? Log() : Routing(), tabs);
    }

    // MARK: Rules

    UIElement Routing()
    {
        var on = Controller.Settings.LinkRoutingEnabled;
        var routing = Ui.Rows(Ui.SwitchRow(L.S("Bağlantıları Lanes yönlendirsin", "Let Lanes route links"),
            L.S("Tarayıcıdan, Slack'ten ya da e-postadan gelen bağlantı seçtiğin hesapta açılır.", "A link from your browser, Slack or mail opens in the account you choose."),
            on, value => Then(() => Controller.SetLinkRouting(value)), new Glyph("link", 20, "T2")));
        var choose = Controller.LinksNeedChoice
            ? Ui.InfoBar(Tone.Warn, L.T("ChooseLanesTitle"), AppController.HowToChooseLanes, Ui.Button(L.T("ChooseLanes"), Controller.ChooseLanesForLinks, ButtonKind.Primary, small: true)) : null;
        return Ui.Stack(24,
            choose != null ? Ui.Stack(8, routing, choose) : on ? routing : Ui.Stack(8, routing, Ui.Hint(L.S("Kuralları şimdiden hazırlayabilirsin. Yönlendirmeyi açınca geçerli olurlar.", "You can prepare the rules now. They apply once routing is on."))),
            RuleList(), Kinds());
    }

    UIElement RuleList()
    {
        var title = L.S("Program ve saat kuralları", "Program and time rules");
        if (Rules.Rules.Count == 0)
        {
            var empty = Ui.Empty("link", L.S("Henüz kural yok", "No rules yet"),
                L.S("Bir kural, bağlantının geldiği programa ve saate bakar. Örneğin mesaide Slack'ten gelenler iş hesabında açılır.",
                    "A rule looks at the program a link comes from and at the time. Links from Slack can open in your work account during office hours."),
                Ui.Button(L.S("Kural ekle", "Add rule"), () => Edit(null), icon: "add"));
            return Ui.Group(title, Ui.Card(empty.Margin(24, 20, 24, 20), 0));
        }
        return Ui.Group(title, Ui.Rows(Rules.Rules.Select((rule, i) => RuleRow(rule, i))),
            L.S("Yukarıdan aşağı denenir, ilk uyan kural geçerli olur.", "Tried from the top. The first one that matches decides."),
            Ui.Button(L.S("Kural ekle", "Add rule"), () => Edit(null), icon: "add", small: true));
    }

    UIElement RuleRow(LinkRule rule, int index)
    {
        var name = LinkWords.Title(rule);
        var target = rule.TargetProfileId is { } id ? Controller.Library.Find(id) : null;
        var words = LinkWords.Describe(rule);
        var titles = Ui.Titles(name, words);
        if (rule.TargetProfileId != null && target is not { IsArchived: false })
            titles.Children.Add(Ui.Text(target == null ? L.S("Hesap silindiği için bu kural atlanır.", "Skipped, because its account was deleted.")
                : L.S("Hesap arşivde olduğu için bu kural atlanır.", "Skipped, because its account is in the archive."), "Caption", "Warn", wrap: true));
        var to = LinkWords.Target(rule.TargetProfileId, Controller.Library);
        var arrow = new Glyph("arrowR", 16, "T3");
        if (!rule.IsEnabled)
        {
            arrow.Opacity = to.Children[0].Opacity = Faded;
            foreach (var text in titles.Children.OfType<TextBlock>().Concat(to.Children.OfType<TextBlock>())) text.SetResourceReference(TextBlock.ForegroundProperty, "T3");
        }
        var leads = new DockPanel { Children = { arrow.Margin(0, 0, 12).Docked(Dock.Left), to } };
        var more = Ui.MoreButton(() => RuleMenu(rule, index), L.S($"{name}, diğer", $"{name}, more")).AtEdge();
        if (Wide) to.Width = 168;
        else titles.Children.Add(leads.Margin(0, 6));
        var row = Ui.Row(titles, Wide ? Ui.Line(12, leads, more) : more,
            Ui.Switch(rule.IsEnabled, value => Then(() => { rule.IsEnabled = value; Controller.SaveSettings(); }), name), () => Edit(rule), minHeight: 56);
        return row.Named($"{name}, {words}");
    }

    Menu RuleMenu(LinkRule rule, int index) => new Menu()
        .Item(L.T("Edit"), () => Edit(rule), "edit")
        .Item(L.T("MoveUp"), () => Move(rule, index - 1), "up", index > 0)
        .Item(L.T("MoveDown"), () => Move(rule, index + 1), "down", index < Rules.Rules.Count - 1)
        .Line()
        .Item(L.T("Delete"), () => Delete(rule), "trash", danger: true);

    void Edit(LinkRule? rule) => new LinkRuleDialog(Controller, rule).Ask(Shell);

    void Move(LinkRule rule, int to)
    {
        if (!Rules.Rules.Remove(rule)) return;
        Rules.Rules.Insert(Math.Clamp(to, 0, Rules.Rules.Count), rule);
        Controller.SaveSettings();
    }

    void Delete(LinkRule rule)
    {
        var name = LinkWords.Title(rule);
        if (!Dialog.Confirm(Shell, L.S($"“{name}” silinsin mi?", $"Delete “{name}”?"),
            L.S("Bu kurala uyan bağlantılar bundan sonra sıradaki kurala ya da türüne göre açılır.", "Links that matched it will follow the next rule or the choice for their kind."),
            L.S("Sil", "Delete"), danger: true)) return;
        Rules.Rules.Remove(rule);
        Controller.SaveSettings();
    }

    // MARK: By kind

    UIElement Kinds()
    {
        var cells = Enum.GetValues<LinkKind>().Select(kind => Ui.Row(LinkWords.Kind(kind), trailing: KindCombo(kind))).Append(Ui.Row(LinkWords.General, trailing: KindCombo(null))).ToList();
        UIElement card;
        if (room == Room.Pairs)
        {
            card = Ui.Rows(cells.Chunk(2).Select(pair =>
            {
                var middle = new Border { BorderThickness = new Thickness(1, 0, 0, 0), Child = pair[1] };
                middle.SetResourceReference(Border.BorderBrushProperty, "Hair");
                return new Grid { ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition() }, Children = { pair[0], middle.At(1) } };
            }));
        }
        else card = Ui.Rows(cells);
        return Ui.Stack(8,
            Ui.Group(L.S("Türe göre", "By kind"), card,
                L.S("Hiçbir kural uymazsa bağlantının türüne bakılır. Genel kural, hesabını ayrıca seçmediğin türler içindir.",
                    "When no rule matches, the kind of link decides. The general rule is for the kinds without a choice of their own.")),
            Ui.Hint(L.S("Öndeki hesap, ana hesap dışında en son kullandığın hesaptır. Başka bir hesap kullanmadıysan bağlantı ana hesapta açılır.",
                "The account in front is the one you used last, apart from the main account. If you used no other, links open in the main account.")),
            Ui.Hint(L.S("Giriş ve bağlayıcı dönüşleri bu kurallara uymaz. Son on dakikada önde olan hesaba, öyle bir hesap yoksa ana hesaba gider.",
                "Sign-in and connector returns don't follow these rules. They go to the account that was in front in the last ten minutes, otherwise to the main account.")));
    }

    /// <summary>The account for one kind of link, or for the general rule. A kind without an entry follows the general rule; an entry of null means the account in front.</summary>
    ComboBox KindCombo(LinkKind? kind)
    {
        const string followsGeneral = "";
        var selected = kind is not { } own ? Rules.FallbackProfileId : Rules.ByKind.TryGetValue(own, out var id) ? id : followsGeneral;
        return LinkWords.TargetCombo(Controller.Library, selected, value => Quietly(() =>
        {
            if (kind is not { } k) Rules.FallbackProfileId = value;
            else if (value == followsGeneral) Rules.ByKind.Remove(k);
            else Rules.ByKind[k] = value;
            Controller.SaveSettings();
        }), kind is { } named ? LinkWords.Kind(named) : LinkWords.General, kind == null ? null : (followsGeneral, LinkWords.General, "list"));
    }

    // MARK: Log

    UIElement Log()
    {
        var entries = Controller.LinkLog.Entries;
        if (entries.Count == 0 && Controller.LinksNeedChoice)
            return Ui.Card(Ui.Empty("history", L.T("ChooseLanesTitle"), AppController.HowToChooseLanes, Ui.Button(L.T("ChooseLanes"), Controller.ChooseLanesForLinks)), 0);
        if (entries.Count == 0)
            return Ui.Card(Ui.Empty("history", L.S("Henüz bağlantı gelmedi", "No links yet"),
                Controller.Settings.LinkRoutingEnabled
                    ? L.S("Bir claude:// bağlantısına tıkladığında hangi hesapta ve neden açıldığını burada görürsün.", "When you click a claude:// link, you see here which account it opened in and why.")
                    : L.S("Yönlendirme kapalıyken bağlantılar Lanes'e gelmez. Kurallar sekmesinden açabilirsin.", "Links don't come to Lanes while routing is off. Turn it on in the Rules tab.")), 0);
        var rows = new List<UIElement>();
        if (Wide) rows.Add(Cells(36, [.. new[] { L.S("Saat", "Time"), L.S("Tür", "Kind"), L.S("Kaynak", "From"), L.S("Açılan hesap", "Opened in"), L.S("Neden", "Why") }.Select(t => Ui.Text(t, "Caption"))]));
        foreach (var day in entries.Take(shown).GroupBy(e => e.ReceivedAt.LocalDateTime.Date))
        {
            var title = new Border { Child = Ui.Text(Format.DayTitle(day.Key), "Label"), Padding = new Thickness(16, 6, 16, 6) };
            title.SetResourceReference(Border.BackgroundProperty, "Sub");
            rows.Add(title);
            rows.AddRange(day.Select(LogRow));
        }
        var more = Ui.Button(L.S("Daha eskileri göster", "Show older links"), () => { shown += Batch; Rebuild(); }, ButtonKind.Quiet);
        more.HorizontalAlignment = HorizontalAlignment.Center;
        return Ui.Stack(8, Ui.Rows(rows), entries.Count > shown ? more : null,
            Ui.Hint(L.S("Kayıtlar 30 gün sonra silinir. Lanes bağlantının adresini kaydetmez.", "Entries are deleted after 30 days. Lanes doesn't keep the address of a link.")));
    }

    UIElement LogRow(LinkLogEntry entry)
    {
        var time = Ui.Text(Format.Time(entry.ReceivedAt), "Body", "T2").Digits();
        var source = entry.Source is { Length: > 0 } program ? LinkWords.Program(program) : null;
        var why = (entry.Reason ?? (entry.Target == null ? entry.Outcome : "")).TrimEnd('.');
        FrameworkElement account = entry.Target != null ? LinkWords.Target(entry.Target, Controller.Library) : Ui.Text(L.S("Açılmadı", "Not opened"), "Body", "T3");
        var more = source == null ? null : Ui.MoreButton(() => LogMenu(entry), L.S($"{entry.Kind}, diğer", $"{entry.Kind}, more")).AtEdge();
        if (Wide) return Cells(44, time, Ui.Text(entry.Kind, "Row").Tip(entry.Kind), Ui.Text(source ?? "–", "Body", source == null ? "T3" : null), account, Ui.Hint(why), more);
        account.Width = 112;
        time.Width = 40;
        // The account keeps its place in every line, also where there is no menu.
        var trailing = Ui.Line(8, account, more ?? (UIElement)new Border { Width = 28 }.AtEdge());
        return Ui.Row(new BesidePanel(Ui.Titles(entry.Kind, source == null ? why : $"{source}. {why}"), trailing, gap: 12, room: 0), leading: time, minHeight: 52);
    }

    /// <summary>
    /// What a link's program can get. A rule of its own for every time and kind decides already, and a new
    /// one below it would never have its turn, so then only that rule can be changed.
    /// </summary>
    Menu LogMenu(LinkLogEntry entry)
    {
        var menu = new Menu();
        var own = Rules.Rules.Where(r => r.SourceApps.Contains(entry.Source!, StringComparer.OrdinalIgnoreCase)).OrderByDescending(r => r.IsEnabled).ToList();
        if (own.Count > 0) menu.Item(L.S("Bu programın kuralını düzenle…", "Edit the rule for this program…"), () => Edit(own[0]), "edit");
        if (!own.Any(r => r is { IsEnabled: true, Window: null, Kinds.Count: 0 }))
            menu.Item(L.S("Bu programa kural ekle…", "Add a rule for this program…"), () => Edit(new LinkRule { SourceApps = [entry.Source!], TargetProfileId = entry.Target }), "add");
        return menu;
    }

    /// <summary>One line of the log's table; the columns are the same in every line.</summary>
    static Grid Cells(double height, params UIElement?[] cells)
    {
        var line = new Grid { MinHeight = height, Margin = new Thickness(16, 0, 16, 0) };
        foreach (var width in new[] { new GridLength(60), Star(12), Star(10), Star(13), Star(19), new GridLength(28) }) line.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        for (var i = 0; i < cells.Length; i++)
        {
            if (cells[i] is not FrameworkElement cell) continue;
            cell.VerticalAlignment = VerticalAlignment.Center;
            if (i < 5) cell.Margin = new Thickness(0, 6, 12, 6);
            line.Children.Add(cell.At(i));
        }
        return line;

        static GridLength Star(double share) => new(share, GridUnitType.Star);
    }
}

/// <summary>What link rules match and where they lead, in the user's words. The page, the rule dialog and the log share these.</summary>
static class LinkWords
{
    /// <summary>Programs links often come from, with the names their processes have.</summary>
    public static (string Name, string Exe)[] Programs =>
    [
        ("Slack", "slack.exe"), ("Outlook", "outlook.exe"), (L.S("Yeni Outlook", "New Outlook"), "olk.exe"), ("Teams", "ms-teams.exe"),
        ("Chrome", "chrome.exe"), ("Edge", "msedge.exe"), ("Firefox", "firefox.exe"), ("Discord", "discord.exe"),
    ];

    /// <summary>"Slack" for slack.exe; a program Lanes doesn't know keeps its file name.</summary>
    public static string Program(string exe) => Programs.FirstOrDefault(p => string.Equals(p.Exe, exe, StringComparison.OrdinalIgnoreCase)).Name ?? exe;

    /// <summary>The programs in a text field. "Teams" is ms-teams.exe, because that is what the menu beside the field calls it.</summary>
    public static List<string> Read(string text) => LinkRule.ReadPrograms(text, name =>
        name is "yeni outlook" or "new outlook" ? "olk.exe" : Programs.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)).Exe);

    /// <summary>What a kind follows that has no account of its own.</summary>
    public static string General => L.S("Genel kural", "General rule");

    public static string Kind(LinkKind kind) => kind switch
    {
        LinkKind.NewChat => L.S("Yeni sohbet", "New chat"),
        LinkKind.Code => "Claude Code",
        LinkKind.Resume => L.S("Sohbeti sürdür", "Resume a chat"),
        LinkKind.Cowork => "Cowork",
        _ => L.S("Claude ayarları", "Claude settings"),
    };

    static string KindInside(LinkKind kind) => kind switch
    {
        LinkKind.NewChat => L.S("yeni sohbet", "new chat"),
        LinkKind.Resume => L.S("sohbet sürdürme", "resumed chat"),
        LinkKind.Settings => L.S("ayar", "settings"),
        _ => Kind(kind),
    };

    /// <summary>The name a rule has while the user gives it none: its programs, else its kinds, else that it goes by time.</summary>
    public static string OwnName(LinkRule rule) =>
        rule.SourceApps.Count > 0 ? string.Join(", ", rule.SourceApps.Select(Program))
        : rule.Kinds.Count > 0 ? string.Join(", ", rule.Kinds.Select(Kind))
        : L.S("Saat kuralı", "Time rule");

    /// <summary>Whether the user named the rule. Earlier versions of Lanes named a rule after the program's file.</summary>
    public static bool HasGivenName(LinkRule rule) => rule.Name.Trim() is { Length: > 0 } name && name != OwnName(rule) && name != string.Join(", ", rule.SourceApps);

    public static string Title(LinkRule rule) => HasGivenName(rule) ? rule.Name : OwnName(rule);

    /// <summary>"slack.exe, hafta içi 09.00–18.00", "Her program, Claude Code bağlantıları, her zaman".</summary>
    public static string Describe(LinkRule rule)
    {
        var parts = new List<string> { rule.SourceApps.Count > 0 ? Format.And(rule.SourceApps) : L.S("Her program", "Any program") };
        if (rule.Kinds.Count > 0) parts.Add(L.S($"{Format.And(rule.Kinds.Select(KindInside))} bağlantıları", $"{Format.And(rule.Kinds.Select(KindInside))} links"));
        parts.Add(rule.Window is not { } window ? L.S("her zaman", "at any time")
            : Format.Weekdays(window.Weekdays, inside: true) + " " + (window.StartMinute == window.EndMinute ? L.S("bütün gün", "all day") : Format.TimeRange(window.StartMinute, window.EndMinute)));
        return string.Join(", ", parts);
    }

    /// <summary>Where a link goes: an account with its badge, or a window for the account in front.</summary>
    public static DockPanel Target(string? id, ProfileLibrary library)
    {
        if (id == null) return Ui.IconText(new Glyph("window", 16, "T2").Margin(2, 0, 2), Ui.Text(Front));
        if (library.Find(id) is not { } account) return Ui.IconText(new Glyph("person", 16, "T3").Margin(2, 0, 2), Ui.Text(L.S("Silinmiş hesap", "Deleted account"), brush: "T3"));
        return Ui.IconText(new AccountBadge(account, 20), Ui.Text(account.Name).Tip(account.Name));
    }

    static string Front => L.S("Öndeki hesap", "Account in front");

    /// <summary>The accounts a link can go to, below "Öndeki hesap" (null). One that was archived since stays in the list while it is chosen.</summary>
    public static ComboBox TargetCombo(ProfileLibrary library, string? selected, Action<string?> changed, string name, (string? Value, string Title, string Icon)? first = null, double width = 200)
    {
        var extra = new List<(string? Value, string Title, string Icon)> { (null, Front, "window") };
        if (first is { } top) extra.Insert(0, top);
        if (selected != null && library.Find(selected) is { IsArchived: true } archived) extra.Add((selected, L.S($"{archived.Name} (arşivde)", $"{archived.Name} (archived)"), "archive"));
        return Ui.AccountCombo(library.ActiveProfiles, selected, changed, extra, width, name);
    }
}

/// <summary>One link rule: which links it is for and the account they open in. Nothing changes before "Kaydet".</summary>
sealed class LinkRuleDialog : Dialog
{
    readonly AppController controller;
    readonly LinkRule rule;
    readonly bool isNew;
    readonly HashSet<LinkKind> kinds;
    readonly TextBox programs, start, end, name;
    readonly FieldError programsError, timeError;
    readonly TextBlock night = Ui.Hint("");
    readonly StackPanel hours;
    List<int> days;
    bool timed;
    string? target;

    LinkRules Rules => controller.Settings.LinkRules;

    /// <param name="rule">The rule to change. Null, or a rule that is not in the list yet, makes a new one.</param>
    public LinkRuleDialog(AppController controller, LinkRule? rule) : base(IsNew(controller, rule) ? L.S("Kural ekle", "Add rule") : L.S("Kuralı düzenle", "Edit rule"), 520)
    {
        this.controller = controller;
        isNew = IsNew(controller, rule);
        var first = (controller.Library.ActiveProfiles.FirstOrDefault(p => !p.IsDefault) ?? controller.Library.DefaultProfile)?.Id;
        this.rule = rule ??= new LinkRule { TargetProfileId = first };
        // A rule made from the log may lead to an account that is gone since.
        if (isNew && rule.TargetProfileId is { } wanted && controller.Library.Find(wanted) is not { IsArchived: false }) rule.TargetProfileId = first;
        kinds = [.. rule.Kinds];
        target = rule.TargetProfileId;
        timed = rule.Window != null;
        days = [.. rule.Window?.Weekdays ?? [2, 3, 4, 5, 6]];

        programs = Ui.Input(string.Join(", ", rule.SourceApps), L.S("Örneğin slack.exe", "Such as slack.exe"), name: L.S("Program", "Program"));
        programsError = new FieldError(programs);
        var pick = Ui.MenuButton(L.S("Seç", "Choose"), ProgramMenu);
        var program = new Grid { ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto } }, Children = { programs, pick.Margin(8).At(1) } };

        var boxes = new Grid { ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition(), new ColumnDefinition() }, RowDefinitions = { new RowDefinition { Height = new GridLength(26) }, new RowDefinition { Height = new GridLength(26) } }, Margin = new Thickness(0, -2, 0, -2) };
        foreach (var kind in Enum.GetValues<LinkKind>())
        {
            var box = Ui.Check(LinkWords.Kind(kind), kinds.Contains(kind), on => { if (on) kinds.Add(kind); else kinds.Remove(kind); programsError!.Show(null); NameFollows(); });
            boxes.Children.Add(box.At(boxes.Children.Count % 3, boxes.Children.Count / 3));
        }

        start = Ui.TimeInput(rule.Window?.StartMinute ?? 9 * 60, L.S("Başlangıç", "Start"));
        end = Ui.TimeInput(rule.Window?.EndMinute ?? 18 * 60, L.S("Bitiş", "End"));
        timeError = new FieldError(start, end);
        start.TextChanged += (_, _) => TellNight();
        end.TextChanged += (_, _) => TellNight();
        hours = Ui.Stack(0, Ui.Hairline(),
            Ui.Row(Ui.Stack(0, Ui.Text(L.S("Saat aralığı", "Hours"), "Row"), night, timeError), Ui.Line(8, start, Ui.Text("–", "Body", "T2"), end)),
            Ui.Hairline(),
            Ui.Row(L.S("Günler", "Days"), trailing: Ui.DayToggles(days, chosen => { days = chosen; TellNight(); })));
        hours.Visibility = timed ? Visibility.Visible : Visibility.Collapsed;
        var time = Ui.Rows(Ui.Stack(0, Ui.SwitchRow(L.S("Yalnız belirli saatlerde", "Only at certain hours"), null, timed, on =>
        {
            timed = on;
            hours.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            programsError.Show(null);
            NameFollows();
        }), hours));

        var account = LinkWords.TargetCombo(controller.Library, target, value => target = value, L.S("Açılacak hesap", "Account to open"), width: double.NaN);
        account.HorizontalAlignment = HorizontalAlignment.Stretch;
        name = Ui.Input(LinkWords.HasGivenName(rule) ? rule.Name : "", name: L.S("Kuralın adı", "Name of the rule"));
        programs.TextChanged += (_, _) => NameFollows();
        var last = new Grid { ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition { Width = new GridLength(16) }, new ColumnDefinition() } };
        last.Children.Add(Ui.Labelled(L.S("Açılacak hesap", "Opens in"), account));
        last.Children.Add(Ui.Labelled(L.S("Kuralın adı (isteğe bağlı)", "Name (optional)"), name).At(2));

        Body.Children.Add(Ui.Stack(20,
            Ui.Labelled(L.S("Bağlantının geldiği program", "Program the link comes from"), program,
                L.S("Birden çok programı virgülle ayır. Boş bırakırsan her program geçerli olur.", "Separate programs with commas. Leave it empty for any program."), programsError),
            Ui.Labelled(L.S("Bağlantının türü", "Kind of link"), boxes, L.S("Hiçbirini seçmezsen her tür geçerli olur.", "Choose none for every kind.")),
            time, last).Margin(0, 6));
        Buttons(Ui.Button(isNew ? L.S("Kural ekle", "Add rule") : L.T("Save"), Save, ButtonKind.Primary), Ui.Button(L.T("Cancel"), Close));
        NameFollows();
        TellNight();
        Loaded += (_, _) => { programs.Focus(); programs.CaretIndex = programs.Text.Length; };
    }

    static bool IsNew(AppController controller, LinkRule? rule) => rule == null || controller.Settings.LinkRules.Rules.All(r => r.Id != rule.Id);

    /// <summary>An unnamed rule shows the name it is going to have.</summary>
    void NameFollows()
    {
        var now = new LinkRule { SourceApps = LinkWords.Read(programs.Text), Kinds = [.. kinds.Order()] };
        Field.SetPlaceholder(name, timed || now.SourceApps.Count > 0 || now.Kinds.Count > 0 ? LinkWords.OwnName(now) : L.S("Örneğin İş saatleri", "Such as Office hours"));
    }

    /// <summary>Says what a range means whose end is not after its start.</summary>
    void TellNight()
    {
        var (from, to) = (Format.ParseTime(start.Text), Format.ParseTime(end.Text));
        night.Text = from is not { } a || to is not { } b || a < b ? ""
            : a == b ? L.S("Bütün gün geçerli olur.", "Applies all day.")
            : L.S($"Bitiş ertesi gün {Format.Time(b)}.", $"Ends at {Format.Time(b)} the next day.");
        night.Visibility = night.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Common programs and the ones links came from lately. A click adds one to the field or takes it out.</summary>
    Menu ProgramMenu()
    {
        var chosen = LinkWords.Read(programs.Text);
        var menu = new Menu();
        void Add(string title, string exe) => menu.Item(title, () =>
        {
            if (!chosen.Remove(exe)) chosen.Add(exe);
            programs.Text = string.Join(", ", chosen);
            programs.Focus();
            programs.CaretIndex = programs.Text.Length;
        }, keys: title == exe ? null : exe, check: chosen.Contains(exe));
        foreach (var (title, exe) in LinkWords.Programs) Add(title, exe);
        var others = controller.LinkLog.Entries.Select(e => e.Source?.ToLowerInvariant()).OfType<string>().Distinct().Where(exe => LinkWords.Program(exe) == exe).Take(5).ToList();
        if (others.Count > 0) menu.Line().Caption(L.S("Son bağlantılardan", "From recent links"));
        foreach (var exe in others) Add(exe, exe);
        foreach (var item in menu.Items.OfType<MenuItem>()) item.IsCheckable = true;
        return menu;
    }

    void Save()
    {
        var apps = LinkWords.Read(programs.Text);
        var (from, to) = (Format.ParseTime(start.Text), Format.ParseTime(end.Text));
        if (!FieldError.Passes(
            (programsError, apps.Count > 0 || kinds.Count > 0 || timed, L.S("Program, tür ve saat birlikte boş kalamaz. En az birini seç.", "Program, kind and time can't all be empty. Choose at least one.")),
            (timeError, !timed || from != null && to != null, L.S("Saatleri 09.30 gibi yaz.", "Write the times like 09:30.")))) return;
        var saved = new LinkRule { Id = rule.Id, IsEnabled = rule.IsEnabled, SourceApps = apps, Kinds = [.. kinds.Order()], TargetProfileId = target };
        if (timed) saved.Window = new LinkTimeWindow { StartMinute = from!.Value, EndMinute = to!.Value, Weekdays = days };
        saved.Name = name.Text.Trim().Length > 0 ? name.Text.Trim() : LinkWords.OwnName(saved);
        var index = Rules.Rules.FindIndex(r => r.Id == saved.Id);
        if (index < 0) Rules.Rules.Add(saved); else Rules.Rules[index] = saved;
        controller.SaveSettings();
        DialogResult = true;
    }
}
