using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Lanes.Core;

namespace Lanes.App;

/// <summary>Type to open an account, a scene, Claude Code in a recent folder, or a Lanes page.</summary>
sealed class CommandPalette : Window
{
    sealed record Entry(string Title, string Detail, Action Run, Profile? Profile = null);

    readonly TextBox query = new() { FontSize = 16, Padding = new Thickness(6, 10, 10, 10), BorderThickness = new Thickness(0), Background = Brushes.Transparent };
    readonly ListBox results = new() { BorderThickness = new Thickness(0), MaxHeight = 400, Padding = new Thickness(0, 4, 0, 6) };
    readonly List<Entry> entries = new();

    public CommandPalette(AppController controller, Action<string> showPage)
    {
        Title = "Lanes";
        Width = 560;
        SizeToContent = SizeToContent.Height;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Theme.Prepare(this, mica: false);
        BorderBrush = (Brush)Application.Current.FindResource("CardBorder");
        BorderThickness = new Thickness(1);

        foreach (var p in controller.Library.ActiveProfiles)
        {
            entries.Add(new(p.Name, controller.IsRunning(p) ? L.T("BringForward") : L.T("Open"), () => controller.Open(p), p));
            entries.Add(new($"{p.Name}: Claude Code", L.S("Terminalde aç", "Open in a terminal"), () => controller.OpenClaudeCode(p), p));
            foreach (var folder in controller.Settings.RecentFolders.Paths)
                entries.Add(new($"{p.Name}: {WindowsPath.FileName(folder)}", folder, () => controller.OpenClaudeCode(p, folder), p));
        }
        foreach (var scene in controller.Library.Scenes)
            entries.Add(new(L.S("Sahne: ", "Scene: ") + scene.Name, string.Join(", ", scene.Profiles(controller.Library).Select(x => x.Name)), () => controller.OpenScene(scene)));
        foreach (var (key, tr, en) in new[] { ("sessions", "Oturumlar", "Sessions"), ("links", "Bağlantılar", "Links"), ("scenes", "Sahneler", "Scenes"),
                 ("timesheet", "Zaman Çizelgesi", "Timesheet"), ("integrations", "Entegrasyonlar", "Integrations"), ("settings", "Ayarlar", "Settings") })
            entries.Add(new(L.S(tr, en), L.S("Lanes sayfası", "Lanes page"), () => showPage(key)));

        results.SetResourceReference(ItemsControl.ItemContainerStyleProperty, "PlainListItem");
        var search = new DockPanel { Margin = new Thickness(14, 6, 8, 0) };
        var icon = Ui.Icon(Ui.IconSearch, 15, "Subtle");
        icon.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(icon, Dock.Left);
        search.Children.Add(icon);
        search.Children.Add(query);
        var divider = new Border { Height = 1, Margin = new Thickness(0, 6, 0, 0) };
        divider.SetResourceReference(Border.BackgroundProperty, "CardBorder");
        var top = new StackPanel();
        top.Children.Add(search);
        top.Children.Add(divider);
        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);
        root.Children.Add(results);
        Content = root;

        query.TextChanged += (_, _) => Filter();
        query.PreviewKeyDown += (_, e) =>
        {
            switch (e.Key)
            {
                case Key.Down: results.SelectedIndex = Math.Min(results.Items.Count - 1, results.SelectedIndex + 1); e.Handled = true; break;
                case Key.Up: results.SelectedIndex = Math.Max(0, results.SelectedIndex - 1); e.Handled = true; break;
                case Key.Enter: RunSelected(); e.Handled = true; break;
                case Key.Escape: Close(); e.Handled = true; break;
            }
        };
        results.MouseDoubleClick += (_, _) => RunSelected();
        Deactivated += (_, _) => { if (IsVisible) Close(); };
        Loaded += (_, _) => query.Focus();
        Filter();
    }

    void Filter()
    {
        var text = query.Text.Trim();
        var matches = text.Length == 0
            ? entries.Take(12).ToList()
            : entries.Select(e => (Entry: e, Score: FuzzyMatch.Score(text, e.Title))).Where(x => x.Score != null)
                .OrderByDescending(x => x.Score).Select(x => x.Entry).Take(12).ToList();
        results.Items.Clear();
        foreach (var entry in matches)
        {
            var row = new DockPanel { Margin = new Thickness(6, 4, 6, 4), Tag = entry };
            if (entry.Profile != null)
            {
                var badge = Ui.Badge(entry.Profile, 22);
                badge.Margin = new Thickness(0, 0, 10, 0);
                DockPanel.SetDock(badge, Dock.Left);
                row.Children.Add(badge);
            }
            var texts = new StackPanel();
            texts.Children.Add(Ui.Text(entry.Title, 14));
            texts.Children.Add(Ui.Text(entry.Detail, 11, brush: (Brush)Application.Current.FindResource("Subtle")));
            row.Children.Add(texts);
            results.Items.Add(new ListBoxItem { Content = row, Tag = entry });
        }
        results.SelectedIndex = results.Items.Count > 0 ? 0 : -1;
    }

    void RunSelected()
    {
        if (results.SelectedItem is not ListBoxItem { Tag: Entry entry }) return;
        Close();
        entry.Run();
    }
}
