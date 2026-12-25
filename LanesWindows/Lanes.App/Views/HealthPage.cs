using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Lanes.App;

/// <summary>What Lanes needs from this computer: problems first with what solves them, then everything that is fine.</summary>
sealed class HealthPage(MainWindow window) : Page(window)
{
    /// <summary>For a moment after the user asked for a new check, the button says that it was done.</summary>
    bool justChecked;

    protected override UIElement Build()
    {
        var checks = HealthChecks.Run(Controller, page => Shell.ShowPage(page));
        var problems = checks.Where(c => !c.Ok).ToList();
        var good = Ui.Rows(checks.Where(c => c.Ok).Select(c => Ui.Row(Titles(c), new Glyph("checkCircle", 20, "Ok"), new Glyph(c.Icon, 20, "T2"))));
        var folder = Ui.Rows(Ui.Row(PathTitles(L.S("Lanes klasörü", "Lanes folder"), Controller.Paths.Root),
            Ui.Button(L.S("Lanes klasörünü aç", "Open the Lanes folder"), () => Controller.ShowFolder(Controller.Paths.Root, ours: true), small: true), new Glyph("folder", 20, "T2")));

        var again = Ui.Button(justChecked ? L.S("Denetlendi", "Checked") : L.S("Yeniden denetle", "Check again"), CheckAgain, icon: justChecked ? "check" : "sync");
        again.MinWidth = 148;
        return Frame(L.S("Sistem Durumu", "Health"), problems.Count == 0 ? L.S("Her şey yolunda.", "Everything works.") : Format.Count(problems.Count, "sorun var.", "problem.", "problems."), [again], Ui.Stack(24,
            problems.Count == 0 ? null : Ui.Group(L.S("İlgilenmen gerekenler", "Needs your attention"), Ui.Rows(problems.Select(Problem))),
            problems.Count == 0 ? good : Ui.Group(L.S("Yolunda olanlar", "Working"), good),
            folder));
    }

    void CheckAgain()
    {
        HealthChecks.Forget();
        justChecked = true;
        Quietly(() =>
        {
            ((App)Application.Current).RetryShortcuts();
            Controller.CheckAgain();
        });
        Rebuild();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.6) };
        timer.Tick += (_, _) => { timer.Stop(); justChecked = false; Refresh(); };
        timer.Start();
    }

    static StackPanel Titles(HealthChecks.Check check) => check.IsPath ? PathTitles(check.Title, check.Detail) : Ui.Titles(check.Title, check.Detail);

    static StackPanel PathTitles(string title, string path) => Ui.Stack(1, Ui.Text(title, "Row"), Ui.Text(path, "Mono").Tip(path));

    static FrameworkElement Problem(HealthChecks.Check check) => Ui.Row(Titles(check),
        check.Fix is { } fix ? Ui.Button(fix.Title, fix.Run, small: true) : null, new Glyph("warning", 20, "Warn"), minHeight: 56);
}
