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
    readonly ListBox sidebar = new() { BorderThickness = new Thickness(0), Background = Brushes.Transparent, Padding = new Thickness(8) };
    readonly ContentControl page = new();
    string current = "overview";

    static readonly (string Key, string Tr, string En)[] Pages =
    [
        ("overview", "Genel Bakış", "Overview"),
        ("sessions", "Oturumlar", "Sessions"),
        ("links", "Bağlantılar", "Links"),
        ("scenes", "Sahneler", "Scenes"),
        ("timesheet", "Zaman Çizelgesi", "Timesheet"),
        ("integrations", "Entegrasyonlar", "Integrations"),
        ("health", "Sistem Durumu", "Health"),
        ("settings", "Ayarlar", "Settings"),
        ("privacy", "Gizlilik", "Privacy"),
    ];

    public MainWindow(AppController controller)
    {
        this.controller = controller;
        Title = "Lanes";
        Width = 900;
        Height = 640;
        MinWidth = 700;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Brushes.White;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/Assets/Lanes.ico"));

        foreach (var (key, tr, en) in Pages)
            sidebar.Items.Add(new ListBoxItem { Content = L.S(tr, en), Tag = key, Padding = new Thickness(10, 7, 10, 7), FontSize = 13 });
        sidebar.SelectionChanged += (_, _) => { if (sidebar.SelectedItem is ListBoxItem { Tag: string key }) { current = key; Rebuild(); } };

        var side = new DockPanel { Width = 200, Background = new SolidColorBrush(Color.FromRgb(0xF3, 0xF3, 0xF6)) };
        var brand = Ui.Text("Lanes", 20, FontWeights.SemiBold);
        brand.Margin = new Thickness(18, 18, 18, 8);
        DockPanel.SetDock(brand, Dock.Top);
        side.Children.Add(brand);
        side.Children.Add(sidebar);

        var root = new DockPanel();
        DockPanel.SetDock(side, Dock.Left);
        root.Children.Add(side);
        root.Children.Add(page);
        Content = root;

        controller.Changed += Rebuild;
        Closed += (_, _) => controller.Changed -= Rebuild;
        sidebar.SelectedIndex = 0;
    }

    public void ShowPage(string key)
    {
        var item = sidebar.Items.OfType<ListBoxItem>().FirstOrDefault(i => (string)i.Tag == key);
        if (item != null) sidebar.SelectedItem = item;
    }

    /// <summary>A page: a title, an optional button and scrolling content.</summary>
    UIElement PageFrame(string title, UIElement body, UIElement? action = null)
    {
        var header = new DockPanel { Margin = new Thickness(24, 20, 24, 10) };
        if (action != null) { DockPanel.SetDock(action, Dock.Right); header.Children.Add(action); }
        header.Children.Add(Ui.Text(title, 22, FontWeights.SemiBold));
        var dock = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        dock.Children.Add(header);
        dock.Children.Add(new ScrollViewer { Content = body, Padding = new Thickness(24, 4, 24, 24), VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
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
        var body = new StackPanel();
        body.Children.Add(notices);
        body.Children.Add(list);
        var profiles = controller.Library.ActiveProfiles.ToList();
        if (profiles.Count == 0) list.Children.Add(Ui.Text(L.T("Empty"), 13, brush: (Brush)FindResource("Subtle")));
        for (var i = 0; i < profiles.Count; i++) list.Children.Add(Row(profiles[i], i, profiles.Count));
        var archived = controller.Library.ArchivedProfiles.ToList();
        if (archived.Count > 0)
        {
            var expander = new Expander { Header = L.S($"Arşiv ({archived.Count})", $"Archive ({archived.Count})"), Margin = new Thickness(0, 8, 0, 0) };
            var inner = new StackPanel();
            foreach (var p in archived)
            {
                var row = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
                var restore = Ui.Button(L.S("Arşivden Çıkar", "Unarchive"), () => controller.SetArchived(p, false));
                DockPanel.SetDock(restore, Dock.Right);
                row.Children.Add(restore);
                row.Children.Add(Ui.Text(p.Name, 13));
                inner.Children.Add(row);
            }
            expander.Content = inner;
            body.Children.Add(expander);
        }
        return PageFrame(L.T("Accounts"), body, Ui.Button(L.T("AddAccount"), AddAccount, primary: true));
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
        var panel = new StackPanel();
        panel.Children.Add(Ui.Text(title, 14, FontWeights.SemiBold));
        panel.Children.Add(new Border { Height = 4 });
        panel.Children.Add(Ui.Text(body));
        if (withButtons)
        {
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-6, 10, 0, 0) };
            buttons.Children.Add(Ui.Button(L.T("Download"), () => Process.Start(new ProcessStartInfo("https://claude.ai/download") { UseShellExecute = true })?.Dispose(), primary: true));
            buttons.Children.Add(Ui.Button(L.T("Recheck"), controller.RecheckInstallation));
            panel.Children.Add(buttons);
        }
        return new Border
        {
            Child = panel,
            Padding = new Thickness(14),
            Margin = new Thickness(0, 0, 0, 12),
            CornerRadius = new CornerRadius(8),
            Background = new SolidColorBrush(Color.FromRgb(0xFF, 0xF4, 0xE5)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xF5, 0xC2, 0x7A)),
            BorderThickness = new Thickness(1),
        };
    }

    Border Row(Profile profile, int index, int count)
    {
        var running = controller.IsRunning(profile);
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var badge = Ui.Badge(profile, 40);
        badge.Margin = new Thickness(0, 0, 14, 0);
        grid.Children.Add(badge);

        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(Ui.Text(profile.Name, 15, FontWeights.SemiBold));
        var detail = profile.IsDefault ? L.T("MainAccountHint") : profile.Email ?? profile.Note ?? "";
        var status = running ? L.T("Running") : L.T("NotRunning");
        if (profile.IsResting(DateTimeOffset.Now) && profile.LimitedUntil is { } until)
            status += " · " + L.S($"{until.ToLocalTime():HH:mm}'e kadar dinleniyor", $"resting until {until.ToLocalTime():HH:mm}");
        texts.Children.Add(Ui.Text(string.IsNullOrEmpty(detail) ? status : $"{status} · {detail}", 12, brush: running ? Ui.Brush(ProfileColor.Green) : (Brush)FindResource("Subtle")));
        Grid.SetColumn(texts, 1);
        grid.Children.Add(texts);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        buttons.Children.Add(Ui.Button(running ? L.T("BringForward") : L.T("Open"), () => controller.Open(profile), primary: true));
        buttons.Children.Add(Ui.Button(L.T("ClaudeCode"), () => controller.OpenClaudeCode(profile)));
        var more = new Button { Content = "…", MinWidth = 34, Margin = new Thickness(6, 0, 0, 0) };
        more.Click += (_, _) => MoreMenu(profile, index, count, more);
        buttons.Children.Add(more);
        Grid.SetColumn(buttons, 2);
        grid.Children.Add(buttons);

        return new Border
        {
            Child = grid,
            Padding = new Thickness(14, 12, 14, 12),
            Margin = new Thickness(0, 0, 0, 10),
            CornerRadius = new CornerRadius(10),
            Background = (Brush)FindResource("CardBackground"),
            BorderBrush = running ? Ui.Brush(profile.Color) : (Brush)FindResource("CardBorder"),
            BorderThickness = new Thickness(running ? 2 : 1),
        };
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
