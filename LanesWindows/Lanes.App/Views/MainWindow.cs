using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Lanes.Core;

namespace Lanes.App;

/// <summary>
/// Lanes' main window: the sidebar at the left and one page beside it. Pages
/// are made when they are first shown and keep their state, such as a filter.
/// </summary>
sealed class MainWindow : Window
{
    public AppController Controller { get; }

    /// <summary>The page in front: one of <see cref="PageKeys"/>, "archive" or "account:&lt;id&gt;".</summary>
    public string PageKey { get; private set; } = "overview";

    /// <summary>The pages a lanes://show address can open. Accounts have pages too, as "account:&lt;id&gt;".</summary>
    public static readonly string[] PageKeys = ["overview", "sessions", "timesheet", "scenes", "links", "integrations", "health", "privacy", "settings"];

    readonly Dictionary<string, Page> pages = new();
    readonly Sidebar sidebar;
    readonly ColumnDefinition sidebarColumn = new() { Width = new GridLength(Sidebar.Wide) };
    readonly Border layer = new() { CornerRadius = new CornerRadius(8, 0, 0, 0), BorderThickness = new Thickness(1, 1, 0, 0) };
    readonly Stack<string> history = new();

    public MainWindow(AppController controller)
    {
        Controller = controller;
        Title = "Lanes";
        Width = 1120;
        Height = 740;
        MinWidth = 500;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Theme.Prepare(this, WindowKind.Main);

        sidebar = new Sidebar(this);
        layer.SetResourceReference(Border.BackgroundProperty, "Layer");
        layer.SetResourceReference(Border.BorderBrushProperty, "LayerLine");
        var root = new Grid();
        root.ColumnDefinitions.Add(sidebarColumn);
        root.ColumnDefinitions.Add(new ColumnDefinition());
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(40) });
        root.RowDefinitions.Add(new RowDefinition());
        root.Children.Add(new TitleStrip(this).At(0, 0, 2));
        root.Children.Add(sidebar.At(0, 1));
        root.Children.Add(layer.At(1, 1));
        Content = root;
        TitleStrip.KeepInsideWhenMaximised(this, root);

        void Resize()
        {
            var rail = ActualWidth > 0 && ActualWidth < 860;
            sidebarColumn.Width = new GridLength(rail ? Sidebar.Rail : Sidebar.Wide);
            sidebar.SetRail(rail);
        }
        SizeChanged += (_, _) => Resize();
        Resize();

        // Times such as "6 dk önce" and today's totals move on without anything else changing.
        var minute = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        minute.Tick += (_, _) => { if (IsVisible) RefreshAll(); };
        minute.Start();
        controller.Changed += RefreshAll;
        Theme.Changed += Restyle;
        Closed += (_, _) => { minute.Stop(); controller.Changed -= RefreshAll; Theme.Changed -= Restyle; };
        ShowPage("overview");
    }

    void RefreshAll()
    {
        if (PageKey.StartsWith("account:", StringComparison.Ordinal) && Controller.Library.Find(PageKey[8..]) is null or { IsArchived: true }) { ShowPage("overview"); return; }
        if (PageKey == "archive" && !Controller.Library.ArchivedProfiles.Any()) { ShowPage("overview"); return; }
        sidebar.Refresh();
        (layer.Child as Page)?.Refresh();
    }

    /// <summary>After a theme or language change every page is made again.</summary>
    void Restyle()
    {
        var key = PageKey;
        foreach (var other in pages.Keys.Where(k => k != key).ToList()) pages.Remove(other);
        sidebar.Refresh();
        (layer.Child as Page)?.Refresh();
    }

    // MARK: Going from page to page

    /// <summary>Shows a page. A part after the colon is handed to the page: "settings:shortcuts", "account:&lt;id&gt;".</summary>
    public void ShowPage(string key)
    {
        var part = "";
        if (key.StartsWith("account:", StringComparison.Ordinal))
        {
            var rest = key[8..].Split(':', 2);
            key = "account:" + rest[0];
            part = rest.ElementAtOrDefault(1) ?? "";
            if (Controller.Library.Find(rest[0]) is null or { IsArchived: true }) key = "overview";
        }
        else if (key.Split(':', 2) is [var name, var tab]) (key, part) = (name, tab);
        if (key != "archive" && !key.StartsWith("account:", StringComparison.Ordinal) && !PageKeys.Contains(key)) key = "overview";

        if (!pages.TryGetValue(key, out var page))
        {
            page = key switch
            {
                "sessions" => new SessionsPage(this),
                "timesheet" => new TimesheetPage(this),
                "scenes" => new ScenesPage(this),
                "links" => new LinksPage(this),
                "integrations" => new IntegrationsPage(this),
                "health" => new HealthPage(this),
                "privacy" => new PrivacyPage(this),
                "settings" => new SettingsPage(this),
                "archive" => new ArchivePage(this),
                _ when key.StartsWith("account:", StringComparison.Ordinal) => new AccountPage(this, key[8..]),
                _ => new OverviewPage(this),
            };
            pages[key] = page;
        }
        if (part.Length > 0) page.ShowPart(part);
        if (key != PageKey) history.Push(PageKey);
        PageKey = key;
        page.Refresh();
        layer.Child = page;
        sidebar.Refresh();
        page.Shown();
    }

    void GoBack()
    {
        if (history.Count == 0) return;
        ShowPage(history.Pop());
        if (history.Count > 0) history.Pop();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var control = Keyboard.Modifiers == ModifierKeys.Control;
        if (control && key == Key.K) OpenPalette();
        else if (control && key == Key.F && (layer.Child as Page)?.FocusSearch() == true) { }
        else if (control && key == Key.N) AddAccount();
        else if (control && key == Key.OemComma) ShowPage("settings");
        else if (control && key is >= Key.D1 and <= Key.D9 && Controller.Library.ActiveProfiles.ElementAtOrDefault(key - Key.D1) is { } account) ShowPage("account:" + account.Id);
        else if (Keyboard.Modifiers == ModifierKeys.Alt && key == Key.Left) GoBack();
        else if (key == Key.F5) { HealthChecks.Forget(); Controller.Refresh(); RefreshAll(); }
        else return;
        e.Handled = true;
    }

    public void OpenPalette() => Controller.Fire(ShortcutTarget.Palette);

    // MARK: Accounts

    public void AddAccount()
    {
        var dialog = new AddAccountDialog(Controller);
        if (!dialog.Ask(this)) return;
        Controller.Add(dialog.Result);
        if (dialog.OpensAfter) Controller.Open(dialog.Result);
        ShowPage("account:" + dialog.Result.Id);
    }

    /// <summary>The menu of an account, the same on its tile, its sidebar row and its page.</summary>
    /// <param name="fromList">Also offers what the tile and page already have as buttons.</param>
    public Menu AccountMenu(Profile account, bool fromList)
    {
        var menu = new Menu();
        var active = Controller.Library.ActiveProfiles.ToList();
        var index = active.FindIndex(p => p.Id == account.Id);
        var running = Controller.IsRunning(account);
        if (fromList)
        {
            menu.Item(running ? L.T("BringForward") : L.T("Open"), () => Controller.Open(account), "window");
            menu.Item("Claude Code", () => Controller.OpenClaudeCode(account), "terminal");
        }
        menu.Sub(L.S("Claude Code klasörü", "Claude Code folder"), folders =>
        {
            foreach (var path in Controller.Settings.RecentFolders.Paths.Where(account.AllowsFolder))
                folders.Item(WindowsPath.FileName(path), () => Controller.OpenClaudeCode(account, path), "folder");
            if (folders.Items.Count > 0) folders.Line();
            folders.Item(L.S("Klasör seç…", "Choose a folder…"), () =>
            {
                var dialog = new Microsoft.Win32.OpenFolderDialog { InitialDirectory = account.DefaultProjectFolder ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) };
                if (dialog.ShowDialog(this) == true) Controller.OpenClaudeCode(account, dialog.FolderName);
            }, "folderOpen");
        }, "folder");
        menu.Line();
        if (PageKey != "account:" + account.Id) menu.Item(L.S("Hesap sayfası", "Account page"), () => ShowPage("account:" + account.Id), "person");
        menu.Item(L.T("OpenFolder"), () => Controller.ShowFolder(account), "folderOpen");
        if (!account.IsDefault) menu.Sub(L.S("Limite takıldı", "Hit its limit"), rest => FillRestMenu(rest, account), "moon");
        menu.Line();
        menu.Item(L.T("MoveUp"), () => Controller.Move(account, -1), "up", index > 0);
        menu.Item(L.T("MoveDown"), () => Controller.Move(account, 1), "down", index < active.Count - 1);
        if (running || !account.IsDefault) menu.Line();
        if (running) menu.Item(L.S("Claude'dan çık", "Quit Claude"), () => Controller.Quit(account), "exit");
        if (!account.IsDefault)
        {
            menu.Item(L.S("Arşivle", "Archive"), () => Controller.SetArchived(account, true), "archive");
            menu.Item(L.T("Delete"), () => DeleteAccount(account), "trash", danger: true);
        }
        return menu;
    }

    /// <summary>How long the account rests after it hit its Claude limit, each choice with the time it ends.</summary>
    public void FillRestMenu(Menu menu, Profile account)
    {
        menu.Caption(L.S("Dinlensin", "Rest for"));
        foreach (var hours in LimitWatch.PresetHours)
        {
            var title = hours == 24 ? L.S("1 gün", "1 day") : Format.Amount(hours * 60);
            menu.Item(title, () => Controller.Rest(account, hours), keys: Format.Until(LimitWatch.Until(hours, DateTimeOffset.Now)));
        }
        if (account.IsResting(DateTimeOffset.Now)) menu.Line().Item(L.S("Dinlenmeyi bitir", "End the rest"), () => Controller.Rest(account, null), "sun");
    }

    public void DeleteAccount(Profile account)
    {
        if (Controller.IsRunning(account))
        {
            Dialog.Tell(this, L.S($"{account.Name} açık", $"{account.Name} is open"), L.S("Silmeden önce bu hesabın Claude'undan çık.", "Quit this account's Claude before you delete it."));
            return;
        }
        var scenes = Controller.Library.Scenes.Where(s => s.ProfileIds.Contains(account.Id)).Select(s => s.Name).ToList();
        var rules = Controller.Settings.LinkRules.Rules.Where(r => r.TargetProfileId == account.Id).Select(r => r.Name).ToList();
        var affected = Ui.Stack(4,
            scenes.Count > 0 ? Ui.Hint(L.S($"Şu sahnelerden de çıkar: {string.Join(", ", scenes)}.", $"It also leaves these scenes: {string.Join(", ", scenes)}.")) : null,
            rules.Count > 0 ? Ui.Hint(L.S($"Şu bağlantı kuralları da silinir: {string.Join(", ", rules)}.", $"These link rules are deleted too: {string.Join(", ", rules)}.")) : null);
        if (Dialog.Confirm(this, L.F("DeleteTitle", account.Name), L.T("DeleteBody"), L.S("Sil", "Delete"), danger: true, affected.Children.Count > 0 ? affected : null))
            Controller.Delete(account);
    }
}
