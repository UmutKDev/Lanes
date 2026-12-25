using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Lanes.Core;

namespace Lanes.App;

/// <summary>A week of time by account and project: a table of days with a chart that stands on the same columns.</summary>
sealed class TimesheetPage(MainWindow window) : Page(window)
{
    const double ChartHeight = 136;

    /// <summary>What numbers, day names and bars keep from the right edge of their column.</summary>
    const double CellEdge = 12;

    static DateTime ThisWeek => Timesheet.WeekStartContaining(DateTime.Today);
    /// <summary>The first week that can still have time; older days are gone from the logs.</summary>
    static DateTime FirstWeek => Timesheet.WeekStartContaining(DateTime.Today.AddDays(1 - ProjectTimeLog.KeptDays));

    /// <summary>The Monday of the week that is shown. Null is the current week, also after midnight on Sunday.</summary>
    DateTime? chosen;
    Button? back, forth;

    /// <summary>How far the days are scrolled sideways in a narrow window. Null until the user scrolls.</summary>
    double? across;

    /// <summary>Opens the week of a day such as "2026-12-14".</summary>
    public override void ShowPart(string part)
    {
        if (DateTime.TryParseExact(part, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)) Choose(day);
    }

    void Choose(DateTime day)
    {
        var monday = Timesheet.WeekStartContaining(day);
        chosen = monday >= ThisWeek ? null : monday < FirstWeek ? FirstWeek : monday;
    }

    protected override UIElement Build()
    {
        var week = chosen ?? ThisWeek;
        var sheet = Sheet(week);
        var used = sheet.UsedAccounts.ToList();

        void Go(DateTime day)
        {
            Choose(day);
            Rebuild();
            // At either end the arrow that was pressed is switched off. The other arrow takes the keyboard, not "Bu hafta", which would leave the end again.
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () => { if (back is { IsEnabled: false }) forth!.Focus(); else if (forth is { IsEnabled: false }) back!.Focus(); });
        }
        var before = Ui.IconButton("chevL", L.S("Önceki hafta", "Previous week"), () => Go(week.AddDays(-7)), 30);
        var now = Ui.Button(L.S("Bu hafta", "This week"), () => Go(DateTime.Today));
        var after = Ui.IconButton("chevR", L.S("Sonraki hafta", "Next week"), () => Go(week.AddDays(7)), 30);
        (back, forth) = (before, after);
        before.IsEnabled = week > FirstWeek;
        now.IsEnabled = after.IsEnabled = week < ThisWeek;
        var save = Ui.Button(L.S("CSV olarak kaydet…", "Save as CSV…"), () => SaveCsv(sheet), icon: "download");
        save.IsEnabled = used.Count > 0;

        var card = used.Count == 0
            ? Ui.Card(week == ThisWeek
                ? Ui.Empty("calendar", L.S("Bu hafta henüz kayıt yok", "Nothing recorded yet this week"),
                    L.S("Bir hesabın Claude penceresi öne geldiğinde ya da Claude Code çalıştığında süre buraya eklenir.", "Time is added here while an account's Claude window is in front or Claude Code is working."))
                : Ui.Empty("calendar", L.S("Bu haftada kayıt yok", "Nothing recorded in this week"),
                    L.S($"Önde geçen süre {FrontTimeLog.KeptDays} gün, Claude Code proje süresi {ProjectTimeLog.KeptDays} gün saklanır.", $"Time in front is kept for {FrontTimeLog.KeptDays} days, Claude Code project time for {ProjectTimeLog.KeptDays} days.")), 0)
            : Ui.Card(new RoundClip(7) { Child = Table(sheet, used) }, 0);
        return Frame(L.S("Zaman Çizelgesi", "Timesheet"), Title(week), [Ui.Line(4, before, now, after), save], Ui.Stack(12, [card, .. Notes(week, used.Count > 0, ByCode(used))]));
    }

    /// <summary>"21–27 Aralık", "28 Aralık – 3 Ocak 2027"; in English "December 21–27", "December 28 – January 3, 2027".</summary>
    static string Title(DateTime monday)
    {
        var sunday = monday.AddDays(6);
        return monday.Month == sunday.Month ? Format.Date(sunday, $"{monday.Day}–{sunday.Day}") : $"{Format.Date(monday)} – {Format.Date(sunday)}";
    }

    /// <summary>Archived accounts count too: their time was spent all the same.</summary>
    Timesheet Sheet(DateTime week) => new(week, Controller.Library.Profiles.Select(p => (p.Id, p.Name)), Controller.FrontTime, Controller.ProjectTime,
        folder => Controller.ProjectPath(folder) is { } path ? WindowsPath.FileName(path) : folder, Controller.UnsavedFrontToday());

    void SaveCsv(Timesheet sheet)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog { FileName = $"Lanes-{sheet.WeekStart:yyyy-MM-dd}.csv", Filter = "CSV|*.csv" };
        if (dialog.ShowDialog(Shell) != true) return;
        try { File.WriteAllText(dialog.FileName, sheet.Csv(CultureInfo.CurrentCulture.TextInfo.ListSeparator is [var separator] ? separator : ','), new UTF8Encoding(true)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.WriteLine("Timesheet: " + e.Message);
            Dialog.Tell(Shell, L.S("Dosya kaydedilemedi", "The file wasn't saved"), L.S("Dosya başka bir programda açık olabilir. Onu kapat ya da başka bir klasör seç, sonra yeniden dene.",
                "The file may be open in another program. Close it or choose another folder, then try again."));
        }
    }

    // MARK: Under the card

    IEnumerable<UIElement> Notes(DateTime week, bool filled, bool byCode)
    {
        if (filled)
        {
            var hint = Ui.Hint(byCode
                ? L.S("Bu haftada yalnız Claude Code süresi var. Lanes onu oturum dosyalarından hesaplar.", "This week has only Claude Code time. Lanes works it out from the session files.")
                : L.S("Hesap satırı, o hesabın Claude penceresinin önde kaldığı süredir. Proje satırları Claude Code oturum dosyalarından gelir, toplama eklenmez.",
                    "An account's row is how long its Claude was in front. Project rows come from Claude Code's session files and aren't in the total."));
            if (week < DateTime.Today.AddDays(1 - FrontTimeLog.KeptDays))
                hint.Text += L.S($" Önde geçen süre {FrontTimeLog.KeptDays} gün saklanır.", $" Time in front is kept for {FrontTimeLog.KeptDays} days.");
            yield return hint;
        }
        var (front, code) = (Controller.Settings.TracksFrontTime, Controller.Settings.TracksProjectTime);
        if (front && code) yield break;
        var off = front ? L.S("Claude Code proje süresi şu anda kaydedilmiyor.", "Claude Code project time isn't being recorded.")
            : code ? L.S("Önde geçen süre şu anda kaydedilmiyor.", "Time in front isn't being recorded.")
            : L.S("Süre şu anda kaydedilmiyor.", "Time isn't being recorded.");
        yield return Ui.Line(8, new Glyph("info", 16, "T2"), Ui.Text(off, "Caption"), Ui.Link(L.S("Ayarları aç", "Open settings"), () => Shell.ShowPage("settings:general")).Margin(4));
    }

    // MARK: The table

    /// <summary>Whether a week shows Claude Code time instead, because its time in front wasn't recorded or is gone.</summary>
    static bool ByCode(List<Timesheet.Account> used) => used.Sum(a => a.FrontTotal) < 60;

    /// <summary>
    /// Two grids with the same rows: names at the left, days at the right. Chart and numbers share the
    /// day columns, and in a narrow window only the days scroll sideways while the names stay.
    /// </summary>
    UIElement Table(Timesheet sheet, List<Timesheet.Account> used)
    {
        var byCode = ByCode(used);
        double[] Of(Timesheet.Account account) => byCode ? account.Code : account.Front;
        var totals = Enumerable.Range(0, 7).Select(d => used.Sum(a => Of(a)[d])).ToArray();
        var today = Array.IndexOf(sheet.DaysOfWeek, DateTime.Today);

        var names = new Grid();
        var days = new Grid();
        for (var d = 0; d < 7; d++) days.ColumnDefinitions.Add(new ColumnDefinition { MinWidth = 48 });
        days.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2, GridUnitType.Star), MinWidth = 64 });
        var row = -1;

        void AddRow(double height, UIElement name, string? ground = null, bool ruled = true)
        {
            row++;
            foreach (var grid in new[] { names, days })
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(height) });
                var back = new Border { BorderThickness = new Thickness(0, ruled ? 1 : 0, 0, 0) };
                back.SetResourceReference(Border.BorderBrushProperty, "Hair");
                if (ground != null) back.SetResourceReference(Border.BackgroundProperty, ground);
                Panel.SetZIndex(back, -2);
                grid.Children.Add(back.At(0, row, 8));
            }
            names.Children.Add(name.At(0, row));
        }

        TextBlock Cell(string text, int column, string style, string brush, bool strong = false)
        {
            var cell = Ui.Text(text, style, text == "–" ? "Dis" : brush).Digits().Margin(0, 0, column == 7 ? 16 : CellEdge);
            cell.HorizontalAlignment = HorizontalAlignment.Right;
            cell.VerticalAlignment = VerticalAlignment.Center;
            if (strong) cell.FontWeight = FontWeights.SemiBold;
            days.Children.Add(cell.At(column, row));
            return cell;
        }

        void Numbers(double[] seconds, string style, string brush, bool strong = false)
        {
            for (var d = 0; d < 7; d++) Cell(Format.Clock(seconds[d]), d, style, brush, strong);
            Cell(Format.Clock(seconds.Sum()), 7, style, brush, strong || style == "Body");
        }

        AddRow(ChartHeight, Summary(sheet.WeekStart, totals, byCode), ruled: false);
        var scale = (ChartHeight - 24) / Math.Max(totals.Max(), 3600);
        for (var d = 0; d < 7; d++)
        {
            var bar = Charts.Stacked(used.Select(a => (Controller.Library.Find(a.Id)!, Of(a)[d])), scale, double.NaN);
            bar.HorizontalAlignment = HorizontalAlignment.Stretch;
            var half = new Grid { ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition() }, Children = { bar.At(1) } };
            var day = sheet.DaysOfWeek[d];
            var hit = new Border { Child = half, Background = Brushes.Transparent, Padding = new Thickness(0, 0, CellEdge, 0) };
            if (day <= DateTime.Today) hit.Tip($"{Format.Day(day)} {Format.Duration(totals[d])}");
            days.Children.Add(hit.At(d, row));
        }

        AddRow(32, Label(Ui.Text(L.S("Hesap ve proje", "Account and project"), "Label"), 16));
        var heads = sheet.DaysOfWeek.Select((day, d) => Cell("", d, "Label", d == today ? "T1" : "T2", d == today)).ToList();
        foreach (var head in heads) head.TextAlignment = TextAlignment.Right;
        Cell(L.S("Toplam", "Total"), 7, "Label", "T2");

        // In narrow columns the number goes under the day's name.
        void Heads(bool narrow)
        {
            for (var d = 0; d < 7; d++) heads[d].Text = Format.ShortDay(sheet.DaysOfWeek[d]) + (narrow ? "\n" : " ") + sheet.DaysOfWeek[d].Day;
            names.RowDefinitions[1].Height = days.RowDefinitions[1].Height = new GridLength(narrow ? 44 : 32);
        }
        Heads(narrow: false);

        foreach (var account in used)
        {
            var profile = Controller.Library.Find(account.Id)!;
            AddRow(36, new DockPanel { Children = { new AccountBadge(profile, 20).Margin(16).Docked(Dock.Left), Label(AccountName(profile), 12) } });
            Numbers(Of(account), "Body", "T1");
            foreach (var project in account.Projects.Where(p => p.Total >= 60))
            {
                AddRow(28, Label(Ui.Text(project.Name, "Caption").Tip(project.Name), 48), ruled: false);
                Numbers(project.Seconds, "Caption", "T2");
            }
        }

        AddRow(40, Label(Ui.Text(L.S("Toplam", "Total"), "Group"), 16), "Sub");
        Numbers(totals, "Body", "T1", strong: true);

        if (today >= 0)
        {
            var ground = new Border { IsHitTestVisible = false };
            ground.SetResourceReference(Border.BackgroundProperty, "Today");
            Grid.SetRowSpan(ground, row + 1);
            Panel.SetZIndex(ground, -1);
            days.Children.Add(ground.At(today));
        }

        var table = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(2.9, GridUnitType.Star), MinWidth = 152, MaxWidth = 320 }, new ColumnDefinition { Width = new GridLength(8.2, GridUnitType.Star) } },
        };
        table.Children.Add(names);
        var side = Sideways(days, today).At(1);
        side.SizeChanged += (_, e) => Heads(e.NewSize.Width < 62 * 8.2);
        table.Children.Add(side);
        return table;
    }

    static T Label<T>(T text, double left) where T : FrameworkElement
    {
        text.VerticalAlignment = VerticalAlignment.Center;
        return text.Margin(left, 0, 8);
    }

    static FrameworkElement AccountName(Profile account)
    {
        var name = Ui.Text(account.Name, "Row").Tip(account.IsArchived ? L.S($"{account.Name}, arşivde", $"{account.Name}, archived") : account.Name);
        if (!account.IsArchived) return name;
        var line = Ui.Split(name, new Glyph("archive", 16, "T3"), 8);
        line.HorizontalAlignment = HorizontalAlignment.Left;
        return line;
    }

    /// <summary>Lets the days scroll when they don't fit, with a line beside the names, and starts so that today can be seen.</summary>
    Grid Sideways(Grid days, int today)
    {
        var edge = new Border { Width = 1, HorizontalAlignment = HorizontalAlignment.Left, Visibility = Visibility.Collapsed };
        edge.SetResourceReference(Border.BackgroundProperty, "CardLine");
        var viewer = new ScrollViewer { Content = days, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
        viewer.Named(L.S("Günler", "Days"));
        viewer.ScrollChanged += (_, e) =>
        {
            var scrolls = viewer.ScrollableWidth > 0;
            edge.Visibility = scrolls ? Visibility.Visible : Visibility.Collapsed;
            viewer.Focusable = scrolls;
            if (e.ExtentWidthChange == 0 && e.ViewportWidthChange == 0) across = viewer.HorizontalOffset;
            else if (scrolls) viewer.ScrollToHorizontalOffset(across ?? Start(days.ColumnDefinitions[0].ActualWidth, viewer.ViewportWidth));
        };
        // The first day that is shown isn't cut.
        double Start(double each, double width) => each * Math.Max(0, Math.Ceiling(today + 1 - width / each));
        viewer.PreviewMouseWheel += (_, e) =>
        {
            if (Keyboard.Modifiers != ModifierKeys.Shift || viewer.ScrollableWidth == 0) { Ui.PassWheel(viewer, e); return; }
            viewer.ScrollToHorizontalOffset(viewer.HorizontalOffset - e.Delta / 2.0);
            e.Handled = true;
        };
        return new Grid { Children = { viewer, edge } };
    }

    // MARK: The number beside the chart

    UIElement Summary(DateTime week, double[] totals, bool byCode)
    {
        var total = new Viewbox { Child = Ui.Duration(totals.Sum(), "Hero"), StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left };
        var parts = Ui.Stack(0, total, Ui.Text(byCode ? "Claude Code" : L.S("Önde geçen süre", "Time in front"), "Caption"));
        if (Comparison(week, totals, byCode) is { } comparison) parts.Children.Add(Ui.Hint(comparison).Margin(0, 10));
        return parts.Margin(16, 14, 8, 0);
    }

    /// <summary>More or less than the week before. The current week is compared with the same days, so that a Tuesday doesn't look like a lazy week.</summary>
    string? Comparison(DateTime week, double[] totals, bool byCode)
    {
        var before = week.AddDays(-7);
        if (before < DateTime.Today.AddDays(1 - (byCode ? ProjectTimeLog.KeptDays : FrontTimeLog.KeptDays))) return null;
        var current = week == ThisWeek;
        var days = current ? (DateTime.Today - week).Days + 1 : 7;
        var then = Sheet(before).Accounts.Sum(a => (byCode ? a.Code : a.Front).Take(days).Sum());
        if (then < 60) return null;
        var more = totals.Take(days).Sum() - then;
        var amount = Format.Duration(Math.Abs(more)).Replace(' ', '\u00A0');
        if (Math.Abs(more) < 60) return current ? L.S("Geçen haftanın aynı günleri kadar", "The same as these days last week") : L.S("Önceki hafta kadar", "The same as the week before");
        if (current && days < 7) return more > 0 ? L.S($"Geçen haftanın aynı günlerinden {amount}\u00A0fazla", $"{amount}\u00A0more than these days last week") : L.S($"Geçen haftanın aynı günlerinden {amount}\u00A0az", $"{amount}\u00A0less than these days last week");
        var name = current ? L.S("Geçen haftadan", "last week") : L.S("Önceki haftadan", "the week before");
        return more > 0 ? L.S($"{name} {amount}\u00A0fazla", $"{amount}\u00A0more than {name}") : L.S($"{name} {amount}\u00A0az", $"{amount}\u00A0less than {name}");
    }
}
