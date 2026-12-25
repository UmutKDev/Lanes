using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using Lanes.App.Platform;
using Lanes.Core;
using Forms = System.Windows.Forms;

namespace Lanes.App;

/// <summary>Type to open an account, a scene, Claude Code in a folder, a session or a Lanes page.</summary>
sealed class CommandPalette : Window
{
    /// <summary>In the order they stand in while nothing is typed.</summary>
    enum Group { Accounts, Scenes, Code, Sessions, Pages }

    /// <param name="Detail">The quiet text after the title.</param>
    /// <param name="Verb">What Enter does, for the line at the bottom.</param>
    sealed record Entry(Group Group, string Id, string Title, string Detail, Func<FrameworkElement> Icon, string Verb, Action Run)
    {
        /// <summary>What the search looks at besides the title.</summary>
        public string Also { get; init; } = Detail;
        /// <summary>What Ctrl+Enter does, for accounts.</summary>
        public Action? Code { get; init; }
        public string? Keys { get; init; }
        public string? Time { get; init; }
    }

    const double RowHeight = 40;
    const int MostPerGroup = 5;

    readonly AppController controller;
    readonly Action<string> showPage;
    readonly TextBox query = new() { VerticalAlignment = VerticalAlignment.Center };
    readonly ListBox list = new() { MaxHeight = 464, Focusable = false, IsHitTestVisible = false, ItemContainerStyle = null };
    readonly Border footer = new() { Height = 40, Padding = new Thickness(20, 0, 20, 0), BorderThickness = new Thickness(0, 1, 0, 0) };
    List<(ListBoxItem Row, Entry Entry)> rows = [];
    int selected = -1;
    /// <summary>Read from the disk once, when the user first searches. Null until they are there.</summary>
    List<AppController.SessionRow>? sessions;
    bool readsSessions;
    bool closing;

    public CommandPalette(AppController controller, Action<string> showPage, string query = "")
    {
        Theme.Prepare(this, WindowKind.Popup);
        this.controller = controller;
        this.showPage = showPage;
        Title = L.S("Lanes, ara ya da aç", "Lanes, search or open");
        Width = 620;
        SizeToContent = SizeToContent.Height;
        Topmost = true;

        this.query.SetResourceReference(StyleProperty, "BareTextBox");
        this.query.Text = query;
        this.query.CaretIndex = query.Length;
        var hint = L.S("Hesap, klasör, oturum ya da sayfa ara", "Search accounts, folders, sessions or pages");
        Field.SetPlaceholder(this.query, hint);
        this.query.Named(hint);
        VirtualizingPanel.SetIsVirtualizing(list, false);
        list.Named(L.S("Sonuçlar", "Results"));
        footer.SetResourceReference(Border.BackgroundProperty, "Sub");
        footer.SetResourceReference(Border.BorderBrushProperty, "Hair");

        var clear = Ui.IconButton("dismiss", L.S("Temizle", "Clear"), () => this.query.Text = "");
        clear.Focusable = false;
        clear.Visibility = query.Length > 0 ? Visibility.Visible : Visibility.Hidden;
        var search = new DockPanel { Height = 52, Margin = new Thickness(20, 0, 14, 0) };
        search.Children.Add(IconPlace(new Glyph("search", 20, "T2")).Docked(Dock.Left));
        search.Children.Add(clear.Docked(Dock.Right));
        search.Children.Add(this.query);
        var dock = new DockPanel();
        dock.Children.Add(search.Docked(Dock.Top));
        dock.Children.Add(Ui.Hairline().Docked(Dock.Top));
        dock.Children.Add(footer.Docked(Dock.Bottom));
        dock.Children.Add(list);
        Content = Theme.Edge(dock);

        this.query.TextChanged += (_, _) =>
        {
            clear.Visibility = this.query.Text.Length > 0 ? Visibility.Visible : Visibility.Hidden;
            Fill();
        };
        SourceInitialized += (_, _) => Place();
        Loaded += (_, _) => this.query.Focus();
        // Closing takes the focus away too, and a window that is closing must not be closed again.
        Closing += (_, _) => closing = true;
        Deactivated += (_, _) => Leave();
        // The list opens under a resting pointer, which must not look like a second choice.
        Point? rests = null;
        PreviewMouseMove += (_, e) =>
        {
            var at = e.GetPosition(this);
            if (rests != null && rests != at) list.IsHitTestVisible = true;
            rests = at;
        };
        PreviewMouseDown += (_, _) => list.IsHitTestVisible = true;
        PreviewMouseWheel += (_, _) => list.IsHitTestVisible = true;
        Fill();
    }

    void Leave() { if (!closing) Close(); }

    /// <summary>
    /// In the upper part of the screen with the pointer on it. The numbers are real pixels: the
    /// window goes to that screen first, so that it has its scale when its place is worked out.
    /// </summary>
    void Place()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        var area = Forms.Screen.FromPoint(Forms.Cursor.Position).WorkingArea;
        var top = area.Top + area.Height / 6;
        void Move(int x) => Native.SetWindowPos(hwnd, IntPtr.Zero, x, top, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
        Move(area.Left + area.Width / 4);
        var scale = Native.GetDpiForWindow(hwnd) / 96.0;
        Move((int)(area.Left + (area.Width - Width * scale) / 2));
        list.MaxHeight = Math.Clamp(area.Height * 0.8 / scale - 52 - 40 - 3, 3 * RowHeight, list.MaxHeight);
    }

    // MARK: What can be opened

    IEnumerable<Entry> Accounts(bool searching) => controller.Library.ActiveProfiles.Select(account =>
    {
        var running = controller.IsRunning(account);
        var state = account.IsResting(DateTimeOffset.Now) && account.LimitedUntil is { } until
            ? L.S($"Dinleniyor, bitiş {Format.Until(until)}", $"Resting until {Format.Until(until)}")
            : L.T(running ? "Running" : "NotRunning");
        // While searching the address is there too, because it may be what was found.
        return new Entry(Group.Accounts, account.Id, account.Name, searching && account.Email != null ? $"{state}, {account.Email}" : state,
            () => new AccountBadge(account, 24, running), L.T(running ? "BringForward" : "Open"), () => controller.Open(account))
        {
            Also = $"{account.Email} {account.Note}",
            Code = () => controller.OpenClaudeCode(account),
            Keys = controller.Settings.Shortcuts.For(ShortcutTarget.Profile(account.Id))?.ToString(),
        };
    });

    IEnumerable<Entry> Scenes() => controller.Library.Scenes.Select(scene => new Entry(Group.Scenes, scene.Id, scene.Name,
        string.Join(", ", scene.Profiles(controller.Library).Where(p => !p.IsArchived).Select(p => p.Name)),
        () => new Glyph("scenes", 20, "T2"), L.T("Open"), () => controller.OpenScene(scene))
    { Keys = controller.Settings.Shortcuts.For(ShortcutTarget.Scene(scene.Id))?.ToString() });

    Entry Folder(Profile account, string folder) => new(Group.Code, $"{account.Id} {folder}", WindowsPath.FileName(folder), $"{account.Name}, {folder}",
        () => new AccountBadge(account, 24), L.S("Terminalde aç", "Open in a terminal"), () => controller.OpenClaudeCode(account, folder));

    /// <summary>The last folders, each with the account it belongs to: the one that has it as its own, otherwise the first that may use it.</summary>
    IEnumerable<Entry> LastFolders() => controller.Settings.RecentFolders.Paths.Take(3).Select(folder =>
        (Folder: folder, Account: controller.Library.ActiveProfiles.Where(p => p.AllowsFolder(folder))
            .OrderByDescending(p => p.AllowedFolders.Count > 0 || p.DefaultProjectFolder is { } start && WindowsPath.Same(start, folder)).FirstOrDefault()))
        .Where(x => x.Account != null).Select(x => Folder(x.Account!, x.Folder));

    /// <summary>Claude Code with every account, in its start folder and in each recent folder it may use.</summary>
    IEnumerable<Entry> Code() => controller.Library.ActiveProfiles.SelectMany(account =>
    {
        var start = AppController.StartFolder(account);
        var own = new Entry(Group.Code, "code:" + account.Id, "Claude Code", $"{account.Name}, {(start != null ? WindowsPath.FileName(start) : L.S("kullanıcı klasörü", "home folder"))}",
            () => new AccountBadge(account, 24), L.S("Terminalde aç", "Open in a terminal"), () => controller.OpenClaudeCode(account))
        { Also = $"{account.Name}, {start}" };
        return controller.Settings.RecentFolders.Paths.Where(f => account.AllowsFolder(f) && (start == null || !WindowsPath.Same(start, f)))
            .Select(f => Folder(account, f)).Prepend(own);
    });

    IEnumerable<Entry> Sessions() => (sessions ?? []).Select(row => new Entry(Group.Sessions, row.Session.Id, SessionsPage.TitleOf(row),
        $"{row.Profile.Name}, {SessionsPage.ProjectOf(row)}", () => new AccountBadge(row.Profile, 24),
        L.S("Terminalde sürdür", "Resume in a terminal"), () => controller.ResumeSession(row))
    { Time = Format.Ago(row.Session.ModifiedAt) });

    IEnumerable<Entry> Pages(bool searching)
    {
        Entry Page(string key, string icon, string title, string detail = "") =>
            new(Group.Pages, key, title, detail, () => new Glyph(icon, 20, "T2"), L.T("Open"), () => showPage(key));
        var settings = L.S("Ayarlar", "Settings");
        yield return Page("overview", "home", L.S("Genel Bakış", "Overview"));
        yield return Page("sessions", "history", L.S("Oturumlar", "Sessions"));
        yield return Page("timesheet", "calendar", L.S("Zaman Çizelgesi", "Timesheet"));
        yield return Page("scenes", "scenes", L.S("Sahneler", "Scenes"));
        yield return Page("links", "link", L.S("Bağlantılar", "Links"));
        yield return Page("integrations", "puzzle", L.S("Entegrasyonlar", "Integrations"));
        yield return Page("health", "health", L.S("Sistem Durumu", "Health"));
        yield return Page("privacy", "shield", L.S("Gizlilik", "Privacy"));
        yield return Page("settings", "settings", settings);
        if (!searching) yield break;
        yield return Page("settings:shortcuts", "keyboard", L.S("Kısayollar", "Shortcuts"), settings);
        yield return Page("settings:updates", "download", L.S("Güncellemeler", "Updates"), settings);
        if (controller.Library.ArchivedProfiles.Any()) yield return Page("archive", "archive", L.S("Arşiv", "Archive"));
        foreach (var account in controller.Library.ActiveProfiles)
            yield return Page("account:" + account.Id, "person", L.S("Hesap sayfası", "Account page"), account.Name);
    }

    // MARK: Searching

    /// <summary>A score up to here means that the letters are only scattered over the name.</summary>
    const int Scattered = 99_900;

    static (int Score, bool Loose)? Fit(string text, Entry entry)
    {
        var title = FuzzyMatch.Score(text, entry.Title) ?? int.MinValue;
        // Addresses and paths are long, so there the letters have to stand together, and a name comes before them.
        var also = FuzzyMatch.Score(text, entry.Also) is { } score && score > Scattered ? score / 2 : int.MinValue;
        if (Math.Max(title, also) is > int.MinValue and var best) return (best, title <= Scattered && also == int.MinValue);
        // "müşteri katalog": every word may have its own place.
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length < 2) return null;
        var fits = words.Select(word => Fit(word, entry)).ToList();
        return fits.All(f => f is { Loose: false }) ? (fits.Min(f => f!.Value.Score) / 2, false) : null;
    }

    IEnumerable<IGrouping<Group, Entry>> Find(string text)
    {
        if (text.Length == 0) return Accounts(false).Concat(Scenes()).Concat(LastFolders()).Concat(Pages(false)).GroupBy(e => e.Group);
        var found = Accounts(true).Concat(Scenes()).Concat(Code()).Concat(Sessions()).Concat(Pages(true))
            .Select(entry => (Entry: entry, Fit: Fit(text, entry))).Where(x => x.Fit != null).ToList();
        // Scattered letters are a last resort, and in the titles of sessions they are everywhere.
        var exact = found.Any(x => !x.Fit!.Value.Loose);
        return found.Where(x => !x.Fit!.Value.Loose || !exact && x.Entry.Group != Group.Sessions).OrderByDescending(x => x.Fit!.Value.Score)
            .GroupBy(x => x.Entry.Group, x => x.Entry).SelectMany(g => g.Take(g.Key == Group.Accounts ? int.MaxValue : MostPerGroup)).GroupBy(e => e.Group);
    }

    async void ReadSessions()
    {
        if (readsSessions) return;
        readsSessions = true;
        try { sessions = await Task.Run(() => controller.Sessions()); }
        // Sessions are an extra here: without them the palette still opens everything else.
        catch (Exception e) { System.Diagnostics.Trace.WriteLine(e.Message); sessions = []; }
        if (!closing) Fill(selected >= 0 ? rows[selected].Entry.Id : null);
    }

    // MARK: The list

    static string TitleOf(Group group) => group switch
    {
        Group.Accounts => L.T("Accounts"),
        Group.Scenes => L.S("Sahneler", "Scenes"),
        Group.Code => "Claude Code",
        Group.Sessions => L.S("Oturumlar", "Sessions"),
        _ => L.S("Sayfalar", "Pages"),
    };

    /// <param name="keep">The entry that stays selected, when the list changes by itself and not by typing.</param>
    void Fill(string? keep = null)
    {
        var text = query.Text.Trim();
        if (text.Length > 0) ReadSessions();
        list.Items.Clear();
        rows = [];
        foreach (var group in Find(text))
        {
            var caption = Ui.Text(TitleOf(group.Key), "Label", "T3").Margin(20, 12, 20, 4);
            list.Items.Add(Fixed(caption));
            foreach (var entry in group)
            {
                var row = new ListBoxItem { Content = Row(entry, text), Height = RowHeight, Padding = new Thickness(12, 0, 12, 0), Focusable = false, VerticalContentAlignment = VerticalAlignment.Center };
                row.SetResourceReference(StyleProperty, "PaletteRow");
                row.Named(entry.Detail.Length > 0 ? $"{entry.Title}, {entry.Detail}" : entry.Title);
                var index = rows.Count;
                row.MouseLeftButtonUp += (_, e) => { e.Handled = true; Select(index); Run(); };
                rows.Add((row, entry));
                list.Items.Add(row);
            }
        }
        if (rows.Count > 0) rows[^1].Row.Margin = new Thickness(0, 0, 0, 8);
        else
        {
            var isReading = readsSessions && sessions == null;
            list.Items.Add(Fixed(isReading ? Ui.Text(L.S("Oturumlara bakılıyor", "Looking through the sessions"), "Body", "T2").Margin(20, 16, 20, 16)
                : Ui.Empty("search", L.S("Sonuç yok", "Nothing found"), L.S("Başka bir ad ya da daha kısa bir sözcük dene.", "Try another name or a shorter word."))
                    .Margin(24, 28, 24, 24)));
        }
        Select(Math.Max(rows.FindIndex(r => r.Entry.Id == keep), rows.Count > 0 ? 0 : -1));
    }

    /// <summary>Something in the list that can't be chosen: a group's title, or the words for an empty list.</summary>
    static ListBoxItem Fixed(FrameworkElement content)
    {
        var item = new ListBoxItem { Content = content, Focusable = false, IsHitTestVisible = false };
        item.SetResourceReference(StyleProperty, "ListRow");
        return item;
    }

    /// <summary>Icons and badges stand in one column, so that all titles start at the same place as the typed text.</summary>
    static Border IconPlace(FrameworkElement icon) => new() { Child = icon, Width = 24, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };

    static FrameworkElement Row(Entry entry, string text)
    {
        var title = Ui.Found(entry.Title, text);
        title.VerticalAlignment = VerticalAlignment.Center;
        title.MaxWidth = 360;
        var line = new DockPanel { VerticalAlignment = VerticalAlignment.Center, Children = { IconPlace(entry.Icon()).Docked(Dock.Left) } };
        FrameworkElement? trailing = entry.Keys != null ? Ui.KeyCaps(entry.Keys) : entry.Time != null ? Ui.Text(entry.Time, "Caption", "T3").Digits() : null;
        if (trailing != null)
        {
            trailing.VerticalAlignment = VerticalAlignment.Center;
            line.Children.Add(trailing.Margin(16).Docked(Dock.Right));
        }
        line.Children.Add(title.Docked(Dock.Left));
        var detail = Ui.Found(entry.Detail, FuzzyMatch.Score(text, entry.Title) > Scattered ? "" : text, "Caption", loose: false).Margin(10);
        detail.VerticalAlignment = VerticalAlignment.Center;
        line.Children.Add(detail);
        return line;
    }

    void Select(int index)
    {
        selected = index;
        for (var i = 0; i < rows.Count; i++) rows[i].Row.IsSelected = i == index;
        // The first row brings the title above it along.
        if (index == 0) list.ScrollIntoView(list.Items[0]);
        else if (index > 0) rows[index].Row.BringIntoView();
        var entry = index >= 0 ? rows[index].Entry : null;
        footer.Child = Footer(entry);
        // The cursor stays in the field, so a screen reader has to be told which row Enter opens.
        if (entry != null)
            UIElementAutomationPeer.CreatePeerForElement(query)?.RaiseNotificationEvent(AutomationNotificationKind.Other, AutomationNotificationProcessing.MostRecent,
                AutomationProperties.GetName(rows[index].Row), "palette");
    }

    static UIElement Footer(Entry? entry)
    {
        static UIElement Key(string keys, string does) => Ui.Line(8, Ui.KeyCaps(keys), Ui.Text(does, "Caption"));
        var left = Ui.Line(20, entry == null ? null : Key("Enter", entry.Verb), entry?.Code == null ? null : Key("Ctrl+Enter", "Claude Code"));
        return Ui.Split(left, Key("Esc", L.S("Kapat", "Close")));
    }

    // MARK: Keys

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        var last = rows.Count - 1;
        var page = Math.Max(1, (int)(list.ActualHeight / RowHeight) - 1);
        var typed = query.Text.Length > 0;
        void Go(int index) { if (last >= 0) Select(index); }
        switch (e.Key)
        {
            case Key.Down: Go(selected == last ? 0 : selected + 1); break;
            case Key.Up: Go(selected <= 0 ? last : selected - 1); break;
            case Key.Tab: Go(Keyboard.Modifiers == ModifierKeys.Shift ? selected <= 0 ? last : selected - 1 : selected == last ? 0 : selected + 1); break;
            case Key.PageDown: Go(Math.Min(last, selected + page)); break;
            case Key.PageUp: Go(Math.Max(0, selected - page)); break;
            // With text in the field these move the cursor.
            case Key.Home when !typed: Go(0); break;
            case Key.End when !typed: Go(last); break;
            case Key.Enter: Run(); break;
            case Key.Escape: Leave(); break;
            default: return;
        }
        e.Handled = true;
    }

    void Run()
    {
        if (selected < 0) return;
        var entry = rows[selected].Entry;
        var action = Keyboard.Modifiers == ModifierKeys.Control ? entry.Code : entry.Run;
        if (action == null) return;
        Leave();
        action();
    }
}
