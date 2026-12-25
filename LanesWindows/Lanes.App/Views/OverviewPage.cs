using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Lanes.Core;

namespace Lanes.App;

/// <summary>The start page: today's time, every account with its actions, the last sessions and the week.</summary>
sealed class OverviewPage(MainWindow window) : Page(window)
{
    /// <summary>From this many accounts on, tiles become the rows of one table.</summary>
    const int TableFrom = 7;

    List<Profile> Accounts => Controller.Library.ActiveProfiles.ToList();

    /// <summary>Whether there is room for a button for each scene and for the state column of the table.</summary>
    bool wide = true;

    /// <summary>Builds for the width there is before anything is drawn.</summary>
    protected override Size MeasureOverride(Size available)
    {
        if (available.Width >= 760 != wide)
        {
            wide = !wide;
            Rebuild();
        }
        return base.MeasureOverride(available);
    }

    protected override UIElement Build()
    {
        var accounts = Accounts;
        var open = accounts.Count(Controller.IsRunning);
        var subtitle = $"{Format.Day(DateTime.Today)}, {Format.Date(DateTime.Today)}";
        if (accounts.Count > 1)
            subtitle += L.S($". {accounts.Count} hesap, ", $". {accounts.Count} accounts, ") + (open == 0 ? L.S("hiçbiri açık değil.", "none open.") : L.S($"{open} açık.", $"{open} open."));
        var body = Ui.Stack(20, [.. Notices()]);
        void Add(UIElement? part) { if (part is FrameworkElement fe) body.Children.Add(body.Children.Count > 0 ? fe.Margin(0, 20) : fe); }

        Add(TodayCard(accounts));
        Add(accounts.Count >= TableFrom ? Table(accounts) : Tiles(accounts));
        if (accounts.Count == 1) Add(FirstSteps());
        var sessions = Sessions();
        var week = WeekCard();
        if (sessions != null && week != null) Add(new TilePanel(340, 12) { Children = { sessions, week } });
        else Add(sessions ?? week);
        return Frame(L.S("Genel Bakış", "Overview"), subtitle, Actions(), body);
    }

    IEnumerable<UIElement> Actions()
    {
        var scenes = Controller.Library.Scenes;
        if (wide && scenes.Count is 1 or 2 && scenes.All(s => s.Name.Length <= 20))
            foreach (var scene in scenes) yield return Ui.Button(scene.Name, () => Controller.OpenScene(scene), icon: "play").Tip(SceneTip(scene));
        else if (scenes.Count > 0)
            yield return Ui.MenuButton(L.S("Sahne aç", "Open a scene"), () =>
            {
                var menu = new Menu();
                foreach (var scene in scenes) menu.Item(scene.Name, () => Controller.OpenScene(scene), "scenes");
                return menu;
            }, icon: "scenes");
        // With one account the card under its tile has this button.
        if (Accounts.Count != 1) yield return Ui.Button(L.T("AddAccount"), Shell.AddAccount, icon: "add");
    }

    string SceneTip(ProfileScene scene) => L.S("Sahneyi açar: ", "Opens the scene: ") + string.Join(", ", scene.Profiles(Controller.Library).Select(p => p.Name));

    // MARK: Notices

    IEnumerable<UIElement> Notices()
    {
        if (Controller.Installation is not ClaudeInstallation.Standard)
        {
            var store = Controller.Installation is ClaudeInstallation.StorePackage;
            yield return Ui.InfoBar(Tone.Warn, L.T(store ? "StoreTitle" : "ClaudeMissingTitle"), L.T(store ? "StoreBody" : "ClaudeMissingBody"),
                Ui.Button(L.T("Recheck"), Controller.RecheckInstallation, small: true),
                Ui.Button(L.T("Download"), () => AppController.OpenUrl("https://claude.ai/download"), ButtonKind.Primary, small: true));
        }
        if (Controller.LoadError != null)
            yield return Ui.InfoBar(Tone.Bad, L.S("Hesap listesi okunamadı", "The account list couldn't be read"),
                Controller.LoadError,
                Ui.Button(L.S("Klasörü aç", "Open the folder"), () => Controller.ShowFolder(Controller.Paths.Root, ours: true), small: true));
        if (Updater.Available is { } release)
            yield return Ui.InfoBar(Tone.Info, L.S($"Lanes {release.Version.ToString(3)} hazır", $"Lanes {release.Version.ToString(3)} is ready"), null,
                Ui.Button(L.S("Güncelle", "Update"), () => Shell.ShowPage("settings:updates"), small: true));
    }

    // MARK: Today

    /// <summary>The day's total beside a bar of the accounts' shares, each share with its name and time under it.</summary>
    UIElement? TodayCard(List<Profile> accounts)
    {
        if (!Controller.Settings.TracksFrontTime) return null;
        var used = accounts.Select(p => (Account: p, Seconds: Controller.FrontToday(p))).Where(x => x.Seconds >= 60).OrderByDescending(x => x.Seconds).ToList();
        if (used.Count == 0) return null;
        var total = Ui.Stack(0, Ui.Duration(used.Sum(x => x.Seconds), "Hero"), Ui.Text(L.S("bugün önde geçen süre", "time in front today"), "Caption"));
        total.MinWidth = 168;
        total.VerticalAlignment = VerticalAlignment.Center;
        var shares = new SharePanel(4, 84) { VerticalAlignment = VerticalAlignment.Center };
        foreach (var (account, seconds) in used)
        {
            var bar = new Border { Height = 8, CornerRadius = new CornerRadius(4), Background = AccountColors.Chart(account.Color) };
            var time = new FactsPanel(4, Ui.Duration(seconds), account.DailyLimitMinutes is { } m and > 0 ? Ui.Text("/ " + Format.Duration(m * 60), "Body", "T2").Digits() : null);
            shares.Children.Add(SharePanel.Weigh(Ui.Stack(0, bar, Ui.Text(account.Name, "Caption").Margin(0, 8, 4), time), seconds));
        }
        return Ui.Card(new SidePanel(total, shares, 192, 16, 460, sideFirst: true), new Thickness(20, 16, 20, 14));
    }

    // MARK: Accounts

    UIElement Tiles(List<Profile> accounts)
    {
        var panel = new TilePanel(320, 12, Math.Min(2, accounts.Count));
        foreach (var account in accounts) panel.Children.Add(Tile(account));
        return panel;
    }

    static string Detail(Profile p) => p.Email ?? p.Note ?? (p.IsDefault ? L.T("MainAccountHint") : L.S("E-posta eklenmemiş", "No email added"));

    static string? Resting(Profile account) => account.IsResting(DateTimeOffset.Now) && account.LimitedUntil is { } until
        ? L.S($"Dinleniyor, bitiş {Format.Until(until)}", $"Resting until {Format.Until(until)}") : null;

    /// <summary>"Açık", "Kapalı" or the end of a rest, at the right of a tile or in a table row.</summary>
    UIElement StateOf(Profile account)
    {
        if (Resting(account) is { } rest) return Ui.State(rest, Tone.Warn, "moon");
        return Ui.Text(Controller.IsRunning(account) ? L.T("Running") : L.T("NotRunning"), "Caption", Controller.IsRunning(account) ? "T2" : "T3");
    }

    Button OpenButton(Profile account)
    {
        var title = Controller.IsRunning(account) ? L.T("BringForward") : L.T("Open");
        var button = Ui.Button(title, () => Controller.Open(account), small: true);
        button.MinWidth = 84;
        return button.Named($"{account.Name}, {title}");
    }

    UIElement Tile(Profile account)
    {
        var running = Controller.IsRunning(account);
        var name = Ui.Titles(account.Name, Detail(account), "Tile", wrap: false);
        var state = (FrameworkElement)StateOf(account);
        var top = new DockPanel { Children = { new AccountBadge(account, 40, running, running).Margin(0, 0, 14).Docked(Dock.Left), state.Margin(12, 4).Docked(Dock.Right), name } };
        state.VerticalAlignment = VerticalAlignment.Top;

        var actions = Ui.Line(4, OpenButton(account),
            Ui.Button("Claude Code", () => Controller.OpenClaudeCode(account), ButtonKind.Quiet, "terminal", small: true).Named($"{account.Name}, Claude Code"),
            Ui.MoreButton(() => Shell.AccountMenu(account, fromList: false), L.S($"{account.Name}, diğer", $"{account.Name}, more")));
        var bottom = new ExtraPanel(actions, WeekOf(account, 28, 8, 4));
        actions.HorizontalAlignment = HorizontalAlignment.Left;

        var card = Ui.Card(Ui.Stack(16, top, bottom), new Thickness(16, 16, 16, 14));
        return Interactive(card, account);
    }

    /// <summary>Double-click opens the account; the right button shows its menu.</summary>
    T Interactive<T>(T card, Profile account) where T : FrameworkElement
    {
        card.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2) { e.Handled = true; Controller.Open(account); } };
        card.MouseRightButtonUp += (_, e) => { e.Handled = true; Menu.Show(Shell.AccountMenu(account, fromList: true), card, atPointer: true); };
        return card;
    }

    /// <summary>The account's week as small bars. Nothing when there is nothing to show.</summary>
    FrameworkElement? WeekOf(Profile account, double height, double bar, double gap)
    {
        if (!Controller.Settings.TracksFrontTime) return null;
        var monday = Timesheet.WeekStartContaining(DateTime.Today);
        var week = Controller.FrontWeek(account, monday);
        return week.Sum() >= 60 ? Charts.Week(account.Color, week, monday, height, bar, gap) : null;
    }

    UIElement Table(List<Profile> accounts)
    {
        var weeks = accounts.ToDictionary(a => a.Id, a => WeekOf(a, 24, 6, 3));
        return Ui.Rows(accounts.Select(account =>
        {
            var running = Controller.IsRunning(account);
            var state = (FrameworkElement)StateOf(account);
            state.Width = 170;
            // As wide as the longer of its two words, for the columns before it.
            var open = OpenButton(account);
            open.MinWidth = L.Turkish ? 84 : 108;
            // An account without time this week keeps the place of its bars, so that the columns stand under each other.
            var week = weeks.Values.All(w => w == null) ? null : new Border { Width = 60, Child = weeks[account.Id] };
            var trailing = Ui.Line(16, wide ? state : null, week, Ui.Line(2, open,
                Ui.IconButton("terminal", "Claude Code", () => Controller.OpenClaudeCode(account)).Named($"{account.Name}, Claude Code"),
                Ui.MoreButton(() => Shell.AccountMenu(account, fromList: false), L.S($"{account.Name}, diğer", $"{account.Name}, more")))).AtEdge();
            return Interactive(Ui.Row(Ui.Titles(account.Name, (wide ? null : Resting(account)) ?? Detail(account), wrap: false), trailing, new AccountBadge(account, 32, running), minHeight: 56), account);
        }));
    }

    /// <summary>With only the main account there is nothing to compare yet, so the page says what a second one gives.</summary>
    UIElement FirstSteps() => Ui.Card(Ui.Empty("personAdd", L.S("İkinci hesabını ekle", "Add your second account"),
        L.S("Lanes ona ayrı bir klasör, renk ve görev çubuğu düğmesi verir. Bir kez giriş yaparsın, sonra iki Claude yan yana çalışır.",
            "Lanes gives it a folder, a color and a taskbar button of its own. Sign in once, then both Claudes run side by side."),
        Ui.Button(L.T("AddAccount"), Shell.AddAccount, ButtonKind.Primary, "add")), 0);

    // MARK: Sessions and the week

    UIElement? Sessions()
    {
        var rows = Controller.Sessions(4);
        if (rows.Count == 0) return null;
        var card = Ui.Rows(rows.Select(row => Ui.Row(
            Ui.Titles(SessionsPage.TitleOf(row), $"{SessionsPage.ProjectOf(row)}, {Format.Ago(row.Session.ModifiedAt)}", wrap: false),
            SessionsPage.ResumeButton(Controller, row).AtEdge(),
            new AccountBadge(row.Profile, 24), minHeight: 52)));
        return Ui.Group(L.S("Son oturumlar", "Recent sessions"), card, more: (L.S("Bütün oturumlar", "All sessions"), () => Shell.ShowPage("sessions")));
    }

    /// <summary>The week of every account, also of one that went into the archive since: its hours count in the Timesheet as well.</summary>
    UIElement? WeekCard()
    {
        if (!Controller.Settings.TracksFrontTime) return null;
        var monday = Timesheet.WeekStartContaining(DateTime.Today);
        var weeks = Controller.Library.Profiles.Select(p => (Account: p, Days: Controller.FrontWeek(p, monday))).Where(x => x.Days.Sum() >= 60).ToList();
        if (weeks.Count == 0) return null;
        const double height = 128;
        var most = Math.Max(Enumerable.Range(0, 7).Max(d => weeks.Sum(w => w.Days[d])), 3600);
        var bars = new Grid();
        for (var d = 0; d < 7; d++)
        {
            bars.ColumnDefinitions.Add(new ColumnDefinition());
            var day = monday.AddDays(d);
            var today = day == DateTime.Today;
            var stack = Charts.Stacked(weeks.Select(w => (w.Account, w.Days[d])), (height - 8) / most, 20);
            var label = Ui.Text(Format.ShortDay(day), "Caption", today ? "T1" : "T3").Margin(0, 8);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            if (today) label.FontWeight = FontWeights.SemiBold;
            var column = new DockPanel { Background = System.Windows.Media.Brushes.Transparent, Children = { label.Docked(Dock.Bottom), stack } };
            if (day <= DateTime.Today) column.Tip($"{Format.Day(day)} {Format.Duration(weeks.Sum(w => w.Days[d]))}");
            bars.Children.Add(column.At(d));
        }
        var legend = Ui.Stack(4, weeks.Take(6).Select(w => (UIElement)Ui.IconText(Charts.Swatch(w.Account.Color), Ui.Text(w.Account.Name, "Caption").Tip(w.Account.Name), 8)).ToArray());
        legend.VerticalAlignment = VerticalAlignment.Bottom;
        legend.MaxWidth = 130;
        var numbers = new DockPanel { LastChildFill = false, Children = { Ui.Stack(0, Ui.Duration(weeks.Sum(w => w.Days.Sum()), "Number"), Ui.Text(L.S("Önde geçen süre", "Time in front"), "Caption")).Docked(Dock.Top), legend.Docked(Dock.Bottom) } };
        var card = Ui.Card(new DockPanel { Children = { numbers.Margin(0, 0, 20).Docked(Dock.Left), bars } }, new Thickness(20, 16, 16, 14));
        card.MinHeight = 4 * 52 + 5;
        return Ui.Group(L.S("Bu hafta", "This week"), card, more: (L.S("Zaman Çizelgesi", "Timesheet"), () => Shell.ShowPage("timesheet")));
    }
}
