using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Lanes.Core;

namespace Lanes.App;

/// <summary>
/// The navigation at the left: search, pages, the accounts with their state,
/// and tools. In a narrow window it is a rail of icons.
/// </summary>
sealed class Sidebar(MainWindow window) : LiveView
{
    public const double Wide = 248;
    public const double Rail = 56;

    AppController Controller => window.Controller;
    public bool IsRail { get; private set; }

    public void SetRail(bool rail)
    {
        if (IsRail == rail && Content != null) return;
        IsRail = rail;
        Rebuild();
    }

    /// <summary>Keys that scroll belong to the page that was just chosen here.</summary>
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (Keyboard.Modifiers != ModifierKeys.None) return;
        if (window.ScrollPage(e.Key)) e.Handled = true;
        // The list scrolls by itself, so its viewer would keep the arrow keys from the rows above and below it.
        else if (e.Key is Key.Up or Key.Down && Keyboard.FocusedElement is UIElement at
            && at.PredictFocus(e.Key == Key.Up ? FocusNavigationDirection.Up : FocusNavigationDirection.Down) is UIElement next && IsAncestorOf(next)) { next.Focus(); e.Handled = true; }
    }

    protected override UIElement Build()
    {
        var top = new StackPanel();
        top.Children.Add(Row("overview", "home", L.S("Genel Bakış", "Overview")));
        top.Children.Add(Row("sessions", "history", L.S("Oturumlar", "Sessions")));
        top.Children.Add(Row("timesheet", "calendar", L.S("Zaman Çizelgesi", "Timesheet")));

        var accounts = Controller.Library.ActiveProfiles.ToList();
        top.Children.Add(Title(L.S("Hesaplar", "Accounts"), Ui.IconButton("add", L.S("Hesap ekle", "Add account"), window.AddAccount, 24)));
        foreach (var account in accounts) top.Children.Add(AccountRow(account));
        if (IsRail)
        {
            var add = Ui.IconButton("add", L.S("Hesap ekle", "Add account"), window.AddAccount, 32);
            add.HorizontalAlignment = HorizontalAlignment.Center;
            top.Children.Add(add);
        }
        var archived = Controller.Library.ArchivedProfiles.Count();
        if (archived > 0) top.Children.Add(Row("archive", "archive", L.S("Arşiv", "Archive"), Ui.Text(archived.ToString(), "Caption", "T3")));

        top.Children.Add(Title(L.S("Araçlar", "Tools")));
        top.Children.Add(Row("scenes", "scenes", L.S("Sahneler", "Scenes")));
        top.Children.Add(Row("links", "link", L.S("Bağlantılar", "Links")));
        top.Children.Add(Row("integrations", "puzzle", L.S("Entegrasyonlar", "Integrations")));

        var problems = HealthChecks.Problems(Controller);
        var bottom = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        bottom.Children.Add(Row("health", "health", L.S("Sistem Durumu", "Health"), problems > 0 ? Ui.Count(problems, Tone.Warn) : null,
            problems > 0 ? (Tone.Warn, Format.Count(problems, "sorun", "problem", "problems")) : null));
        bottom.Children.Add(Row("privacy", "shield", L.S("Gizlilik", "Privacy")));
        var update = Updater.Available != null;
        bottom.Children.Add(Row("settings", "settings", L.S("Ayarlar", "Settings"), update ? Ui.Dot(Tone.Info) : null,
            update ? (Tone.Info, L.S("yeni sürüm hazır", "a new version is ready")) : null));

        // Tab goes through the children in their order, so the upper part comes first.
        var all = new Grid { Margin = new Thickness(8, 0, 8, 8), RowDefinitions = { new RowDefinition { Height = GridLength.Auto }, new RowDefinition(), new RowDefinition { Height = GridLength.Auto } } };
        var list = new ScrollViewer { Content = top, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        // With many accounts the list goes on under the rows at the bottom; a line shows where.
        var edge = Ui.Hairline("LayerLine").Margin(8, 0, 8);
        edge.VerticalAlignment = VerticalAlignment.Bottom;
        void ShowEdge() => edge.Visibility = list.VerticalOffset < list.ScrollableHeight - 1 ? Visibility.Visible : Visibility.Hidden;
        list.ScrollChanged += (_, _) => ShowEdge();
        ShowEdge();
        all.Children.Add(SearchButton());
        all.Children.Add(list.At(0, 1));
        all.Children.Add(edge.At(0, 1));
        all.Children.Add(bottom.At(0, 2));
        return all;
    }

    UIElement SearchButton()
    {
        if (IsRail)
        {
            var small = Ui.IconButton("search", L.S("Ara ya da aç (Ctrl+K)", "Search or open (Ctrl+K)"), window.OpenPalette, 32);
            small.HorizontalAlignment = HorizontalAlignment.Center;
            return small.Margin(0, 0, 0, 8);
        }
        var keys = Ui.Text("Ctrl+K", "Key", "T3").Docked(Dock.Right);
        keys.VerticalAlignment = VerticalAlignment.Center;
        var label = Ui.Text(L.S("Ara ya da aç", "Search or open"), "Body", "T2").Margin(10);
        label.VerticalAlignment = VerticalAlignment.Center;
        var button = new Button
        {
            Height = 32,
            Padding = new Thickness(10, 0, 10, 0),
            Margin = new Thickness(0, 0, 0, 10),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = new DockPanel { Children = { keys, new Glyph("search", 16, "T2").Docked(Dock.Left), label } },
        };
        button.Click += (_, _) => window.OpenPalette();
        return button.Named(L.S("Ara ya da aç", "Search or open"));
    }

    UIElement Title(string title, UIElement? action = null)
    {
        if (IsRail) return Ui.Hairline("LayerLine").Margin(8, 8, 8, 8);
        var line = Ui.Split(Ui.Text(title, "Label", "T3"), action);
        line.Height = 28;
        return line.Margin(10, 12, 4, 2);
    }

    /// <param name="mark">Something that waits for the user on this page, in words. A narrow sidebar shows it as a dot.</param>
    RadioButton Row(string key, string icon, string title, UIElement? trailing = null, (Tone Tone, string About)? mark = null)
    {
        var glyph = new Glyph(icon, 20, "T2");
        if (mark is not { } waits) return Row(key, glyph, title, trailing);
        var about = $"{title}, {waits.About}";
        if (!IsRail) return Row(key, glyph, title, trailing).Tip(about).Named(about);
        var dot = Ui.Dot(waits.Tone).Margin(0, -3, -4, 0);
        dot.HorizontalAlignment = HorizontalAlignment.Right;
        dot.VerticalAlignment = VerticalAlignment.Top;
        return Row(key, new Grid { Children = { glyph, dot } }, title, null).Tip(about).Named(about);
    }

    RadioButton Row(string key, FrameworkElement icon, string title, UIElement? trailing)
    {
        var row = new RadioButton { GroupName = "nav", IsChecked = window.PageKey == key };
        row.SetResourceReference(StyleProperty, "NavRow");
        if (IsRail)
        {
            row.Content = icon;
            row.HorizontalContentAlignment = HorizontalAlignment.Center;
            row.Tip(title);
        }
        else
        {
            var text = new TextBlock { Text = title, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(12, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            var line = new DockPanel { Children = { icon.Docked(Dock.Left) } };
            if (trailing is FrameworkElement t)
            {
                t.VerticalAlignment = VerticalAlignment.Center;
                line.Children.Add(t.Docked(Dock.Right));
            }
            line.Children.Add(text);
            row.Content = line;
        }
        row.Click += (_, _) => window.ShowPage(key, keepsFocus: true);
        return row.Named(title);
    }

    RadioButton AccountRow(Profile account)
    {
        var running = Controller.IsRunning(account);
        UIElement? trailing = null;
        var state = running ? L.S("açık", "open") : L.S("kapalı", "closed");
        if (account.IsResting(DateTimeOffset.Now) && account.LimitedUntil is { } until)
        {
            trailing = Ui.Line(5, new Glyph("moon", 14, "T2"), Ui.Text(Format.Until(until), "Caption").Digits());
            state = L.S($"dinleniyor, bitiş {Format.Until(until)}", $"resting until {Format.Until(until)}");
        }
        else
        {
            var today = Controller.FrontToday(account);
            if (today >= 60) trailing = Ui.Text(Format.Clock(today), "Caption").Digits().Tip(L.S("Bugün önde geçen süre", "Time in front today"));
        }
        var row = Row("account:" + account.Id, new AccountBadge(account, 20, running), account.Name, trailing);
        row.Named($"{account.Name}, {state}");
        if (IsRail) row.Tip($"{account.Name}, {state}");
        row.MouseDoubleClick += (_, e) => { if (e.ChangedButton == MouseButton.Left) { e.Handled = true; Controller.Open(account); } };
        row.MouseRightButtonUp += (_, e) => { e.Handled = true; Menu.Show(window.AccountMenu(account, fromList: true), row, atPointer: true); };
        return Menu.OnKeys(row, () => window.AccountMenu(account, fromList: true));
    }
}
