using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Lanes.Core;

namespace Lanes.App;

/// <summary>Claude Code sessions of every account, day by day. The selected one stands beside the list with what can be done with it.</summary>
sealed class SessionsPage(MainWindow window) : Page(window)
{
    const int Step = 100;
    const double Side = 300;

    /// <summary>With less room than this the details go away and every row has its own buttons.</summary>
    const double SideFrom = 720;

    /// <summary>With less room than this the time stands beside the project, so that the title keeps its place.</summary>
    const double TimeFrom = 520;

    public static string TitleOf(AppController.SessionRow row) => row.Title ?? ProjectOf(row);
    public static string ProjectOf(AppController.SessionRow row) => row.ProjectPath != null ? WindowsPath.FileName(row.ProjectPath) : row.Session.ProjectFolderName;

    /// <summary>The button that resumes a session at the end of its row, here and on other pages.</summary>
    public static Button ResumeButton(AppController controller, AppController.SessionRow row) =>
        Ui.IconButton("play", L.S("Terminalde sürdür", "Resume in a terminal"), () => controller.ResumeSession(row))
            .Named(L.S($"{TitleOf(row)}, terminalde sürdür", $"{TitleOf(row)}, resume in a terminal"));

    // What the user chose; it stays when the page is built again.
    string search = "";
    string? account;
    (string Account, string Session)? selected;
    int shown = Step;
    double room = SideFrom;
    bool Wide => room >= SideFrom;

    // Read from the disk once per build, so that typing only filters them.
    List<AppController.SessionRow> rows = [];

    TextBox? box;
    ListBox list = new();
    Border details = new();
    Border nothing = new();
    bool filling;

    public override void ShowPart(string part)
    {
        account = part;
        search = "";
        shown = Step;
        StartAtTop();
    }

    public override bool FocusSearch()
    {
        if (box == null) return false;
        box.Focus();
        box.SelectAll();
        return true;
    }

    protected override UIElement Build()
    {
        // The rows may have moved by one, so the keyboard goes back to the selected session, not to the same line.
        if (list.IsKeyboardFocusWithin) Dispatcher.BeginInvoke(DispatcherPriority.Background, () => InPlace(FocusList));
        rows = Controller.Sessions(int.MaxValue);
        var accounts = Controller.Library.ActiveProfiles.ToList();
        if (accounts.All(p => p.Id != account)) account = null;
        var title = L.S("Oturumlar", "Sessions");
        if (rows.Count == 0)
        {
            box = null;
            return Frame(title, null, Actions(), Ui.Card(Ui.Empty("history", L.S("Henüz oturum yok", "No sessions yet"),
                L.S("Claude Code ile başladığın işler burada listelenir. Kaldığın yerden sürdürebilir ya da başka bir hesaba kopyalayabilirsin.",
                    "What you start with Claude Code is listed here. Go on where you left off, or copy it to another account."),
                OpenButton(accounts)), 0));
        }

        var used = rows.Select(r => r.Profile.Id).Distinct().Count();
        var count = Format.Count(rows.Count, "oturum", "session", "sessions");
        var subtitle = used == 1 ? L.S($"{count} var.", $"{count}.") : L.S($"{used} hesapta {count} var.", $"{count} in {used} accounts.");

        var body = new DockPanel();
        body.Children.Add(Toolbar(accounts).Margin(0, 0, 0, 12).Docked(Dock.Top));
        body.Children.Add(ListCard().Margin(0, 0, 0, 24));
        body.SizeChanged += (_, e) =>
        {
            var before = (Wide, room >= TimeFrom);
            room = e.NewSize.Width;
            if (before != (Wide, room >= TimeFrom)) Fill();
        };
        Fill();
        return Frame(title, subtitle, Actions(), body, fill: true);
    }

    Button OpenButton(List<Profile> accounts)
    {
        var title = L.S("Claude Code'u aç", "Open Claude Code");
        if (accounts.Count == 1) return Ui.Button(title, () => Controller.OpenClaudeCode(accounts[0]), ButtonKind.Primary, "terminal");
        return Ui.MenuButton(title, () =>
        {
            var menu = new Menu();
            foreach (var p in accounts) menu.Account(p, () => Controller.OpenClaudeCode(p));
            return menu;
        }, ButtonKind.Primary, "terminal");
    }

    FrameworkElement Toolbar(List<Profile> accounts)
    {
        var field = Ui.Search(L.S("Oturum ya da proje ara", "Search sessions or projects"), text => { search = text; shown = Step; Fill(); }, search);
        box = (TextBox)field.Tag;
        box.PreviewKeyDown += (_, e) => { if (e.Key == Key.Down) { e.Handled = true; FocusList(); } };
        var line = new Grid { ColumnDefinitions = { new ColumnDefinition { MaxWidth = 320 }, new ColumnDefinition { Width = GridLength.Auto } } };
        line.Children.Add(field);
        if (accounts.Count > 1)
            line.Children.Add(Ui.AccountCombo(accounts, account, id => { account = id; shown = Step; Fill(); },
                [(null, L.S("Bütün hesaplar", "All accounts"), "person")], 168, L.S("Hesap", "Account")).Margin(8).At(1));
        return line;
    }

    // MARK: The list

    Border ListCard()
    {
        list = new ListBox().Named(L.S("Oturumlar", "Sessions"));
        // The rows and the day lines differ in height; with only the visible ones built,
        // the list would guess the rest and jump when the page is built again.
        VirtualizingPanel.SetIsVirtualizing(list, false);
        list.SelectionChanged += (_, _) =>
        {
            if (filling || Selected is not { } row) return;
            selected = (row.Profile.Id, row.Session.Id);
            ShowDetails(row);
        };
        list.PreviewKeyDown += (_, e) =>
        {
            if (e.OriginalSource is not ListBoxItem { IsSelected: true } item) return;
            var row = item.Tag as AppController.SessionRow;
            if (e.Key == Key.Enter && row != null) Controller.ResumeSession(row);
            else if (e.Key is Key.Enter or Key.Space && row == null) ShowOlder();
            else return;
            e.Handled = true;
        };
        details = new Border { Width = Side, BorderThickness = new Thickness(1, 0, 0, 0) };
        details.SetResourceReference(Border.BackgroundProperty, "Sub");
        details.SetResourceReference(Border.BorderBrushProperty, "Hair");
        nothing = new Border();
        var grid = new Grid { ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto } }, Children = { list, details.At(1), nothing.At(0, 0, 2) } };
        return Ui.Card(new RoundClip(7) { Child = grid }, 0);
    }

    AppController.SessionRow? Selected => (list.SelectedItem as ListBoxItem)?.Tag as AppController.SessionRow;

    /// <summary>Puts the sessions that fit the search and the account in the list. Everything around it stays, so typing goes on undisturbed.</summary>
    void Fill()
    {
        var words = search.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var found = rows.Where(r => (account == null || r.IsOf(account)) && words.All(w => SearchText.Matches(w, [TitleOf(r), ProjectOf(r), r.Profile.Name]))).ToList();
        var at = selected is var (owner, session) ? found.FindIndex(r => r.Session.Id == session && r.IsOf(owner)) : -1;
        // The chosen session may be thousands of rows down. It stays beside the list, which doesn't build all of them for it.
        var chosen = at >= 0 ? found[at] : null;
        if (at >= shown + Step) at = -1;
        if (chosen == null && Wide) at = 0;

        filling = true;
        list.Items.Clear();
        DateTime? day = null;
        var visible = Math.Max(shown, at + 1);
        for (var i = 0; i < Math.Min(visible, found.Count); i++)
        {
            var row = found[i];
            if (row.Session.ModifiedAt.Date != day)
            {
                day = row.Session.ModifiedAt.Date;
                list.Items.Add(DayLine(day.Value, first: list.Items.Count == 0));
            }
            var item = Line(row);
            list.Items.Add(item);
            if (i == at) list.SelectedItem = item;
        }
        if (found.Count > visible) list.Items.Add(OlderLine());
        filling = false;

        var none = found.Count == 0;
        list.Visibility = none ? Visibility.Collapsed : Visibility.Visible;
        details.Visibility = none || !Wide ? Visibility.Collapsed : Visibility.Visible;
        nothing.Child = none ? NoResults() : null;
        ShowDetails(Selected ?? chosen);
    }

    UIElement NoResults()
    {
        var name = Controller.Library.Find(account ?? "")?.Name;
        var text = (search.Trim(), name) switch
        {
            ("", _) => L.S($"{Format.Account(name ?? "", "ında")} henüz Claude Code oturumu yok.", $"{name} has no Claude Code sessions yet."),
            (var s, null) => L.S($"“{s}” ile eşleşen bir oturum yok.", $"No session matches “{s}”."),
            (var s, _) => L.S($"{Format.Account(name, "ında")} “{s}” ile eşleşen bir oturum yok.", $"No session in {name} matches “{s}”."),
        };
        return Ui.Empty("search", L.S("Oturum bulunamadı", "No sessions found"), text,
            Ui.Button(account == null ? L.S("Aramayı temizle", "Clear the search") : L.S("Bütün oturumları göster", "Show all sessions"), () =>
            {
                search = "";
                account = null;
                Rebuild();
                // Later than the build itself gives the keyboard its place, or that would take the cursor out again.
                Dispatcher.BeginInvoke(DispatcherPriority.Background, () => FocusSearch());
            }));
    }

    static ListBoxItem DayLine(DateTime day, bool first)
    {
        var text = Ui.Text(Format.DayTitle(day), "Label");
        text.VerticalAlignment = VerticalAlignment.Center;
        // The line can't be chosen, but it isn't faded like something switched off.
        text.Opacity = 1;
        var line = new Border { Child = text, Height = first ? 28 : 29, Padding = new Thickness(16, 0, 16, 0), BorderThickness = new Thickness(0, first ? 0 : 1, 0, 0) };
        line.SetResourceReference(Border.BackgroundProperty, "Sub");
        line.SetResourceReference(Border.BorderBrushProperty, "Hair");
        return new ListBoxItem { Content = line, IsEnabled = false, Focusable = false };
    }

    ListBoxItem Line(AppController.SessionRow row)
    {
        var at = row.Session.ModifiedAt;
        var when = at.Date == DateTime.Today ? Format.Ago(at) : Format.Time(at);
        var time = room >= TimeFrom ? Ui.Text(when, "Caption").Digits() : null;
        var under = row.Title == null ? L.S("Adsız oturum", "Untitled session") : ProjectOf(row);
        var content = Ui.Row(Ui.Titles(TitleOf(row), time == null ? $"{under}, {when}" : under, wrap: false),
            Wide ? time : Ui.Line(2, time?.Margin(0, 0, 6), ResumeButton(Controller, row), Ui.MoreButton(() => RowMenu(row), L.S($"{TitleOf(row)}, diğer", $"{TitleOf(row)}, more"))).AtEdge(),
            new AccountBadge(row.Profile, 24), minHeight: 52);
        content.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2) { e.Handled = true; Controller.ResumeSession(row); } };
        content.MouseRightButtonUp += (_, e) => { e.Handled = true; Menu.Show(RowMenu(row), content, atPointer: true); };
        return Menu.OnKeys(Ruled(content, TitleOf(row), $"{TitleOf(row)}, {under}, {row.Profile.Name}, {Format.Ago(at)}", row), () => RowMenu(row));
    }

    ListBoxItem OlderLine()
    {
        var text = Ui.Text(L.S("Daha eskileri göster", "Show older ones"), "Row", "T2");
        text.HorizontalAlignment = HorizontalAlignment.Center;
        var content = Ui.Row(text, minHeight: 44);
        content.MouseLeftButtonUp += (_, _) => ShowOlder();
        return Ruled(content, text.Text, text.Text, null);
    }

    /// <summary>A line of the list with a hairline over it. <paramref name="type"/> is the text that typing in the list finds.</summary>
    static ListBoxItem Ruled(UIElement content, string type, string name, AppController.SessionRow? row)
    {
        var ruled = new Border { Child = content, BorderThickness = new Thickness(0, 1, 0, 0) };
        ruled.SetResourceReference(Border.BorderBrushProperty, "Hair");
        var item = new ListBoxItem { Content = ruled, Tag = row };
        TextSearch.SetText(item, type);
        return item.Named(name);
    }

    void ShowOlder()
    {
        var at = list.Items.Count - 1;
        shown += Step;
        Fill();
        // The first of the new ones takes the place of the button; a day's title can't be selected.
        list.SelectedItem = list.Items.Cast<ListBoxItem>().Skip(at).FirstOrDefault(i => i.Tag != null);
        FocusList();
    }

    void FocusList()
    {
        list.SelectedItem ??= list.Items.Cast<ListBoxItem>().FirstOrDefault(i => i.Tag != null);
        if (list.SelectedItem is not ListBoxItem item) return;
        list.ScrollIntoView(item);
        list.UpdateLayout();
        item.Focus();
    }

    // MARK: One session

    void ShowDetails(AppController.SessionRow? row) => details.Child = row == null || !Wide ? null : new ScrollViewer { Content = Details(row), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };

    UIElement Details(AppController.SessionRow row)
    {
        var title = Ui.Text(TitleOf(row), "Subtitle", wrap: true);
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        title.MaxHeight = 3 * 24;
        var who = Ui.Stack(6, Ui.IconText(new AccountBadge(row.Profile, 20), Ui.Text(row.Profile.Name, "Body", "T2").Tip(row.Profile.Name), 8),
            row.Profile.IsResting(DateTimeOffset.Now) && row.Profile.LimitedUntil is { } until ? Ui.State(L.S($"Dinleniyor, bitiş {Format.Until(until)}", $"Resting until {Format.Until(until)}"), Tone.Warn, "moon") : null);

        static StackPanel Fact(string name, UIElement value) => Ui.Stack(2, Ui.Text(name, "Caption"), value);
        var folder = row.ProjectPath is { } path
            ? Fact(L.S("Proje klasörü", "Project folder"), Ui.Split(Ui.Text(path, "Mono", "T1").Tip(path), Ui.IconButton("folderOpen", L.S("Klasörü göster", "Show the folder"), () => Controller.ShowFolder(path)).Margin(0, -6, -6, -6), 8))
            : Fact(L.S("Proje klasörü", "Project folder"), Ui.Stack(2, Ui.Text(row.Session.ProjectFolderName, "Mono", "T1").Tip(row.Session.ProjectFolderName),
                Ui.Hint(L.S("Bu klasör bulunamadı. Claude Code hesabın başlangıç klasöründe açılır.", "This folder wasn't found. Claude Code opens in the account's start folder."))));
        var at = row.Session.ModifiedAt;
        var facts = Ui.Stack(14, folder, Fact(L.S("Son kullanım", "Last used"), Ui.Text($"{Format.DayTitle(at)} {Format.Time(at)}").Digits()));

        var resume = Ui.Button(L.S("Terminalde sürdür", "Resume in a terminal"), () => Controller.ResumeSession(row), ButtonKind.Primary, "play");
        resume.HorizontalAlignment = HorizontalAlignment.Stretch;
        var actions = Ui.Stack(8, resume);
        if (Targets(row).Count > 0)
        {
            var other = Ui.MenuButton(L.S("Başka bir hesapta sürdür", "Continue in another account"), () => FillTargets(new Menu(), row));
            other.HorizontalAlignment = HorizontalAlignment.Stretch;
            actions.Children.Add(other.Margin(0, 8));
            actions.Children.Add(Ui.Hint(L.S($"Seçtiğin hesaba oturumun bir kopyası gider. {Format.Account(row.Profile.Name, "ındaki")} oturum olduğu gibi kalır.",
                $"The account you choose gets a copy of the session. The one in {row.Profile.Name} stays as it is.")).Margin(0, 10));
        }
        return Ui.Stack(20, Ui.Stack(8, title, who), facts, actions).Margin(20, 20, 20, 20);
    }

    /// <summary>The accounts a session can go to. One that shares the source's Claude Code folder has it already.</summary>
    List<Profile> Targets(AppController.SessionRow row) => Controller.Library.ActiveProfiles
        .Where(p => p.Id != row.Profile.Id && !WindowsPath.Same(Controller.Paths.ProjectsDirectory(p), Controller.Paths.ProjectsDirectory(row.Profile))).ToList();

    Menu RowMenu(AppController.SessionRow row)
    {
        var menu = new Menu().Item(L.S("Terminalde sürdür", "Resume in a terminal"), () => Controller.ResumeSession(row), "play");
        if (row.ProjectPath is { } path) menu.Item(L.S("Klasörü göster", "Show the folder"), () => Controller.ShowFolder(path), "folderOpen");
        if (Targets(row).Count == 0) return menu;
        return FillTargets(menu.Line().Caption(L.S("Kopyasını başka bir hesapta sürdür", "Continue a copy in another account")), row);
    }

    Menu FillTargets(Menu menu, AppController.SessionRow row)
    {
        foreach (var target in Targets(row))
        {
            var allowed = row.ProjectPath == null || target.AllowsFolder(row.ProjectPath);
            var state = !allowed ? L.S("Klasöre izni yok", "Folder not allowed") : target.IsResting(DateTimeOffset.Now) ? L.S("Dinleniyor", "Resting") : null;
            menu.Account(target, choices => choices
                .Item(L.S("Terminalde sürdür", "Resume in a terminal"), () => Move(row, target, continueInTerminal: true), "terminal")
                .Item(L.S("Code sekmesine ekle", "Add to the Code tab"), () => Move(row, target, continueInTerminal: false), "code"), state, allowed);
        }
        return menu;
    }

    void Move(AppController.SessionRow row, Profile target, bool continueInTerminal)
    {
        if (Controller.MoveSession(row, target, continueInTerminal) is { } error)
        {
            Dialog.Tell(Shell, L.S("Oturum kopyalanamadı", "The session wasn't copied"), error);
            return;
        }
        // The copy is selected, also when the list showed only the account it came from.
        selected = (target.Id, row.Session.Id);
        if (account != null) account = target.Id;
        // The copy has no title until Claude gives it one, so a search for the title wouldn't find it.
        if (row.Title != null) search = "";
        Refresh();
        if (!continueInTerminal && DesktopSessionHandoff.FindRecord(row.Session.Id, Controller.Paths.EffectiveDesktopDataDirectory(target)) == null)
            Dialog.Tell(Shell, L.S("Code sekmesine eklenemedi", "Not added to the Code tab"),
                L.S($"Oturum {Format.Account(target.Name, "ına")} kopyalandı ve terminalde sürdürülebilir. Code sekmesinde görünmesi için oturumun Claude uygulamasında başlamış, bu hesapta da Code sekmesinin en az bir kez kullanılmış olması gerekir.",
                    $"The session was copied to {target.Name} and can be resumed in a terminal. To show in the Code tab, it has to come from the Claude app, and this account has to have used its Code tab at least once."));
    }

    // MARK: Copies

    IEnumerable<UIElement>? Actions()
    {
        // A copy went with its account when that was deleted.
        var moves = Controller.Moves.Moves.Where(m => Controller.Library.Find(m.TargetId) != null).ToList();
        if (moves.Count == 0) return null;
        return [Ui.MenuButton(L.S("Kopyalananlar", "Copied sessions"), () =>
        {
            var menu = new Menu().Caption(L.S("Silmek istediğin kopyayı seç", "Choose a copy to delete"));
            foreach (var move in moves) menu.Item(TitleOf(move), () => Undo(move), "trash", detail: Way(move));
            return menu;
        }, icon: "history")];
    }

    string TitleOf(SessionMove move) => move.Title ?? (Controller.ProjectPath(move.Project) is { } path ? WindowsPath.FileName(path) : move.Project);

    string Way(SessionMove move)
    {
        var from = Controller.Library.Find(move.SourceId)?.Name;
        var to = Controller.Library.Find(move.TargetId)!.Name;
        var when = Format.Ago(move.Date.LocalDateTime);
        return from == null ? L.S($"{Format.Account(to, "ına")}, {when}", $"To {to}, {when}")
            : L.S($"{Format.Account(from, "ından")} {Format.Account(to, "ına")}, {when}", $"From {from} to {to}, {when}");
    }

    /// <summary>Asks, then deletes the copy that a move made.</summary>
    internal void Undo(SessionMove move)
    {
        var to = Controller.Library.Find(move.TargetId)!.Name;
        var from = Controller.Library.Find(move.SourceId)?.Name;
        var body = L.S($"Lanes'in {Format.Account(to, "ında")} oluşturduğu kopya silinir.", $"The copy Lanes made in {to} is deleted.");
        if (from != null) body += L.S($" {Format.Account(from, "ındaki")} oturum olduğu gibi kalır.", $" The session in {from} stays as it is.");
        if (Dialog.Confirm(Shell, L.S("Kopya silinsin mi?", "Delete this copy?"), body, L.S("Kopyayı sil", "Delete the copy"), danger: true)) Controller.UndoMove(move);
    }
}
