using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Lanes.Core;

namespace Lanes.App;

/// <summary>Lanes' main window: a sidebar of pages, the first being the account list.</summary>
sealed partial class MainWindow : Window
{
    readonly AppController controller;
    readonly StackPanel list = new();
    readonly StackPanel notices = new();
    readonly ListBox sidebar = new() { Padding = new Thickness(8, 4, 8, 4) };
    readonly ContentControl page = new();
    string current = "overview";

    static readonly (string Key, string Icon, string Tr, string En)[] Pages =
    [
        ("overview", Ui.IconHome, "Hesaplar", "Accounts"),
        ("sessions", Ui.IconHistory, "Oturumlar", "Sessions"),
        ("links", Ui.IconLink, "Bağlantılar", "Links"),
        ("scenes", Ui.IconScenes, "Sahneler", "Scenes"),
        ("timesheet", Ui.IconClock, "Zaman Çizelgesi", "Timesheet"),
        ("integrations", Ui.IconPlug, "Entegrasyonlar", "Integrations"),
        ("health", Ui.IconHealth, "Sistem Durumu", "Health"),
        ("settings", Ui.IconSettings, "Ayarlar", "Settings"),
        ("privacy", Ui.IconShield, "Gizlilik", "Privacy"),
    ];

    public static IEnumerable<string> PageKeys => Pages.Select(p => p.Key);

    public MainWindow(AppController controller)
    {
        this.controller = controller;
        Title = "Lanes";
        Width = 1040;
        Height = 700;
        MinWidth = 760;
        MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Theme.Prepare(this);
        Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/Assets/Lanes.ico"));

        BuildSidebarItems();
        sidebar.SelectionChanged += (_, _) => { if (sidebar.SelectedItem is ListBoxItem { Tag: string key }) { current = key; Rebuild(); } };

        var side = new DockPanel { Width = 236 };
        side.SetResourceReference(Panel.BackgroundProperty, "SidebarBackground");
        var brand = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(20, 18, 20, 16) };
        brand.Children.Add(new Image { Source = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/Assets/Lanes.ico")), Width = 24, Height = 24, Margin = new Thickness(0, 0, 10, 0) });
        var brandText = Ui.Text("Lanes", 16, FontWeights.SemiBold);
        brandText.VerticalAlignment = VerticalAlignment.Center;
        brand.Children.Add(brandText);
        DockPanel.SetDock(brand, Dock.Top);
        side.Children.Add(brand);
        var palette = new Button { Margin = new Thickness(16, 8, 16, 16), HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(10, 6, 10, 6) };
        var paletteRow = new DockPanel { HorizontalAlignment = HorizontalAlignment.Stretch, MinWidth = 180 };
        var keys = Ui.Secondary("Ctrl+Alt+Space", 11);
        keys.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(keys, Dock.Right);
        paletteRow.Children.Add(keys);
        var searchIcon = Ui.Icon(Ui.IconSearch, 12, "Subtle");
        searchIcon.Margin = new Thickness(0, 0, 8, 0);
        DockPanel.SetDock(searchIcon, Dock.Left);
        paletteRow.Children.Add(searchIcon);
        paletteRow.Children.Add(Ui.Secondary(L.S("Ara ya da aç", "Search or open"), 12));
        palette.Content = paletteRow;
        palette.Click += (_, _) => controller.Fire(ShortcutTarget.Palette);
        DockPanel.SetDock(palette, Dock.Bottom);
        side.Children.Add(palette);
        side.Children.Add(sidebar);

        // The content layer, like Windows 11 Settings: a lighter surface with a rounded corner over Mica.
        var layer = new Border { CornerRadius = new CornerRadius(8, 0, 0, 0), BorderThickness = new Thickness(1, 1, 0, 0), Child = page };
        layer.SetResourceReference(Border.BackgroundProperty, "ContentBackground");
        layer.SetResourceReference(Border.BorderBrushProperty, "ContentBorder");

        var root = new DockPanel();
        DockPanel.SetDock(side, Dock.Left);
        root.Children.Add(side);
        root.Children.Add(layer);
        Content = root;

        controller.Changed += Rebuild;
        Theme.Changed += Rebuild;
        Closed += (_, _) => { controller.Changed -= Rebuild; Theme.Changed -= Rebuild; };
        Rebuild();
    }

    void BuildSidebarItems()
    {
        var selected = (sidebar.SelectedItem as ListBoxItem)?.Tag as string ?? current;
        sidebar.Items.Clear();
        foreach (var (key, icon, tr, en) in Pages)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var i = Ui.Icon(icon, 15);
            i.Width = 20;
            i.Margin = new Thickness(0, 0, 12, 0);
            row.Children.Add(i);
            row.Children.Add(new TextBlock { Text = L.S(tr, en), VerticalAlignment = VerticalAlignment.Center });
            var item = new ListBoxItem { Content = row, Tag = key };
            item.SetResourceReference(FrameworkElement.StyleProperty, "NavItem");
            sidebar.Items.Add(item);
            if (key == selected) sidebar.SelectedItem = item;
        }
    }

    public void ShowPage(string key)
    {
        var item = sidebar.Items.OfType<ListBoxItem>().FirstOrDefault(i => (string)i.Tag == key);
        if (item != null) sidebar.SelectedItem = item;
    }

    /// <summary>A page: a title, an optional subtitle and button, and scrolling content.</summary>
    UIElement PageFrame(string title, UIElement body, UIElement? action = null, string? subtitle = null)
    {
        var header = new DockPanel { Margin = new Thickness(36, 28, 36, 18) };
        if (action != null)
        {
            if (action is FrameworkElement fe) fe.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(action, Dock.Right);
            header.Children.Add(action);
        }
        var titles = new StackPanel();
        titles.Children.Add(Ui.Text(title, 28, FontWeights.SemiBold));
        if (subtitle != null)
        {
            var sub = Ui.Secondary(subtitle, 13);
            sub.Margin = new Thickness(0, 4, 0, 0);
            titles.Children.Add(sub);
        }
        header.Children.Add(titles);
        var dock = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        dock.Children.Add(header);
        dock.Children.Add(new ScrollViewer { Content = body, Padding = new Thickness(36, 0, 36, 32), VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        return dock;
    }

    void Rebuild()
    {
        page.Content = current switch
        {
            "sessions" => SessionsPage(),
            "links" => LinksPage(),
            "scenes" => ScenesPage(),
            "timesheet" => TimesheetPage(),
            "integrations" => IntegrationsPage(),
            "health" => HealthPage(),
            "settings" => SettingsPage(),
            "privacy" => PrivacyPage(),
            _ => OverviewPage(),
        };
    }

    UIElement OverviewPage()
    {
        BuildNotices();
        list.Children.Clear();
        (notices.Parent as Panel)?.Children.Remove(notices);
        (list.Parent as Panel)?.Children.Remove(list);
        var body = new StackPanel();
        body.Children.Add(notices);
        body.Children.Add(list);
        var profiles = controller.Library.ActiveProfiles.ToList();
        if (profiles.Count == 0) list.Children.Add(Ui.Secondary(L.T("Empty"), 13));
        for (var i = 0; i < profiles.Count; i++) list.Children.Add(Row(profiles[i], i, profiles.Count));
        var archived = controller.Library.ArchivedProfiles.ToList();
        if (archived.Count > 0)
        {
            body.Children.Add(Section(L.S($"Arşiv · {archived.Count}", $"Archive · {archived.Count}")));
            foreach (var p in archived)
            {
                var row = new DockPanel();
                var restore = Ui.Button(L.S("Arşivden Çıkar", "Unarchive"), () => controller.SetArchived(p, false));
                DockPanel.SetDock(restore, Dock.Right);
                row.Children.Add(restore);
                var badge = Ui.Badge(p, 28);
                badge.Opacity = 0.6;
                badge.Margin = new Thickness(0, 0, 12, 0);
                DockPanel.SetDock(badge, Dock.Left);
                row.Children.Add(badge);
                var name = Ui.Secondary(p.Name, 13);
                name.VerticalAlignment = VerticalAlignment.Center;
                row.Children.Add(name);
                body.Children.Add(Ui.Card(row, new Thickness(14, 10, 14, 10)));
            }
        }
        var open = controller.Running.Select(r => r.ProfileId).Distinct().Count();
        var subtitle = L.S($"{profiles.Count} hesap · {open} açık", $"{profiles.Count} accounts · {open} open");
        return PageFrame(L.T("Accounts"), body, Ui.Button(L.T("AddAccount"), AddAccount, primary: true, icon: Ui.IconAdd), subtitle);
    }

    void BuildNotices()
    {
        notices.Children.Clear();
        switch (controller.Installation)
        {
            case ClaudeInstallation.Missing:
                notices.Children.Add(Notice(L.T("ClaudeMissingTitle"), L.T("ClaudeMissingBody")));
                break;
            case ClaudeInstallation.StorePackage:
                notices.Children.Add(Notice(L.T("StoreTitle"), L.T("StoreBody")));
                break;
        }
        if (controller.LoadError != null)
            notices.Children.Add(Notice("profiles.json", controller.LoadError, withButtons: false));
    }

    Border Notice(string title, string body, bool withButtons = true)
    {
        var panel = new DockPanel();
        var icon = Ui.Icon(Ui.IconWarning, 18, "Warning");
        icon.VerticalAlignment = VerticalAlignment.Top;
        icon.Margin = new Thickness(0, 2, 14, 0);
        DockPanel.SetDock(icon, Dock.Left);
        panel.Children.Add(icon);
        var texts = new StackPanel();
        texts.Children.Add(Ui.Text(title, 14, FontWeights.SemiBold));
        var b = Ui.Text(body);
        b.Margin = new Thickness(0, 4, 0, 0);
        texts.Children.Add(b);
        if (withButtons)
        {
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-8, 12, 0, 0) };
            buttons.Children.Add(Ui.Button(L.T("Download"), () => Process.Start(new ProcessStartInfo("https://claude.ai/download") { UseShellExecute = true })?.Dispose(), primary: true));
            buttons.Children.Add(Ui.Button(L.T("Recheck"), controller.RecheckInstallation));
            texts.Children.Add(buttons);
        }
        panel.Children.Add(texts);
        var card = new Border { Child = panel, Padding = new Thickness(16), Margin = new Thickness(0, 0, 0, 16), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1) };
        card.SetResourceReference(Border.BackgroundProperty, "WarningBackground");
        card.SetResourceReference(Border.BorderBrushProperty, "WarningBorder");
        return card;
    }

    Border Row(Profile profile, int index, int count)
    {
        var running = controller.IsRunning(profile);
        var resting = profile.IsResting(DateTimeOffset.Now);
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var badge = Ui.Badge(profile, 44);
        badge.Margin = new Thickness(0, 0, 16, 0);
        grid.Children.Add(badge);

        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var nameRow = new WrapPanel();
        nameRow.Children.Add(Ui.Text(profile.Name, 15, FontWeights.SemiBold));
        void AddChip(Border chip) { chip.Margin = new Thickness(10, 1, 0, 0); nameRow.Children.Add(chip); }
        if (running) AddChip(Ui.Chip(L.T("Running"), Ui.Tint(ProfileColor.Green, 0x2E), Ui.Res("Success")));
        if (resting && profile.LimitedUntil is { } until)
            AddChip(Ui.Chip(L.S($"{until.ToLocalTime():HH:mm}'e kadar dinleniyor", $"Resting until {until.ToLocalTime():HH:mm}"), Ui.Tint(ProfileColor.Orange, 0x2E), Ui.Res("Warning")));
        if (profile.HidesFromTaskbar) AddChip(Ui.Chip(L.S("Görev çubuğunda gizli", "Hidden from taskbar"), Ui.Res("SubtleFill"), Ui.Res("Subtle")));
        texts.Children.Add(nameRow);
        var detail = profile.IsDefault ? L.T("MainAccountHint") : profile.Email ?? profile.Note ?? (running ? "" : L.T("NotRunning"));
        var today = controller.FrontTime.Seconds(profile.Id, DateTime.Now) + controller.UnsavedFrontToday().GetValueOrDefault(profile.Id);
        if (today >= 60) detail = (detail.Length > 0 ? detail + " · " : "") + L.S($"bugün {FrontTimeLog.Describe(today)}", $"{FrontTimeLog.Describe(today)} today");
        if (detail.Length > 0)
        {
            var d = Ui.Secondary(detail, 12);
            d.Margin = new Thickness(0, 3, 0, 0);
            texts.Children.Add(d);
        }
        Grid.SetColumn(texts, 1);
        grid.Children.Add(texts);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        buttons.Children.Add(Ui.Button(running ? L.T("BringForward") : L.T("Open"), () => controller.Open(profile), primary: !running));
        buttons.Children.Add(Ui.Button(L.T("ClaudeCode"), () => controller.OpenClaudeCode(profile), icon: Ui.IconTerminal));
        var more = Ui.IconButton(Ui.IconMore, L.S("Diğer", "More"), () => { });
        more.Click += (_, _) => MoreMenu(profile, index, count, more);
        buttons.Children.Add(more);
        Grid.SetColumn(buttons, 2);
        grid.Children.Add(buttons);

        // The account's colour as a slim stripe along the card's left edge.
        var stripe = new Border { Width = 3, CornerRadius = new CornerRadius(1.5), Background = Ui.Brush(profile.Color), Margin = new Thickness(-8, 2, 13, 2), Opacity = running ? 1 : 0.3 };
        var outer = new DockPanel();
        DockPanel.SetDock(stripe, Dock.Left);
        outer.Children.Add(stripe);
        outer.Children.Add(grid);
        var card = Ui.Card(outer, new Thickness(16, 14, 14, 14));
        card.MouseEnter += (_, _) => card.SetResourceReference(Border.BackgroundProperty, "CardHover");
        card.MouseLeave += (_, _) => card.SetResourceReference(Border.BackgroundProperty, "CardBackground");
        card.MouseLeftButtonUp += (_, e) => { if (e.ClickCount == 2) controller.Open(profile); };
        return card;
    }

    void MoreMenu(Profile profile, int index, int count, Button anchor)
    {
        var menu = new ContextMenu { PlacementTarget = anchor };
        MenuItem Item(string title, Action action, bool enabled = true)
        {
            var item = new MenuItem { Header = title, IsEnabled = enabled };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
            return item;
        }
        Item(L.T("Edit"), () => EditAccount(profile));
        Item(L.T("OpenFolder"), () => controller.ShowFolder(profile));
        if (controller.IsRunning(profile)) Item(L.S("Claude'dan Çık", "Quit Claude"), () => controller.Quit(profile));
        if (!profile.IsDefault)
        {
            var rest = new MenuItem { Header = L.S("Limite Takıldı", "Hit the Limit") };
            foreach (var hours in LimitWatch.PresetHours)
            {
                var h = new MenuItem { Header = L.S($"{hours} saat dinlensin", $"Rest for {hours} h") };
                h.Click += (_, _) => controller.Rest(profile, hours);
                rest.Items.Add(h);
            }
            if (profile.IsResting(DateTimeOffset.Now))
            {
                var end = new MenuItem { Header = L.S("Dinlenmeyi bitir", "End the rest") };
                end.Click += (_, _) => controller.Rest(profile, null);
                rest.Items.Add(end);
            }
            menu.Items.Add(rest);
        }
        menu.Items.Add(new Separator());
        Item(L.T("MoveUp"), () => controller.Move(profile, -1), index > 0);
        Item(L.T("MoveDown"), () => controller.Move(profile, 1), index < count - 1);
        if (!profile.IsDefault)
        {
            menu.Items.Add(new Separator());
            Item(L.S("Arşivle", "Archive"), () => controller.SetArchived(profile, true));
            Item(L.T("Delete"), () => DeleteAccount(profile));
        }
        menu.IsOpen = true;
    }

    void AddAccount()
    {
        var profile = Profile.Create(L.T("NewAccountName"), ProfileColors.NextFree(controller.Library.Profiles.Select(p => p.Color)));
        var editor = new AccountEditor(profile, isNew: true) { Owner = this };
        if (editor.ShowDialog() == true)
        {
            controller.Add(editor.Result);
            controller.Open(editor.Result);
        }
    }

    void EditAccount(Profile profile)
    {
        var editor = new AccountEditor(profile.Clone(), isNew: false) { Owner = this };
        if (editor.ShowDialog() == true) controller.Update(editor.Result);
    }

    void DeleteAccount(Profile profile)
    {
        if (controller.IsRunning(profile))
        {
            MessageBox.Show(this, L.T("CloseFirst"), "Lanes", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var answer = MessageBox.Show(this, L.T("DeleteBody"), L.F("DeleteTitle", profile.Name), MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel);
        if (answer == MessageBoxResult.OK) controller.Delete(profile);
    }
}
