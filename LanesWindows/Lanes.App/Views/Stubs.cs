using System.Windows;
using System.Windows.Controls;
using Lanes.Core;
namespace Lanes.App;
sealed class SessionsPage(MainWindow w) : Page(w)
{
    public static string TitleOf(AppController.SessionRow row) => row.Title ?? ProjectOf(row);
    public static string ProjectOf(AppController.SessionRow row) => row.ProjectPath != null ? WindowsPath.FileName(row.ProjectPath) : row.Session.ProjectFolderName;
    protected override UIElement Build() => Frame("Oturumlar", null, null, new Grid());
}
sealed class TimesheetPage(MainWindow w) : Page(w) { protected override UIElement Build() => Frame("x", null, null, new Grid()); }
sealed class LinksPage(MainWindow w) : Page(w) { protected override UIElement Build() => Frame("x", null, null, new Grid()); }
sealed class ScenesPage(MainWindow w) : Page(w) { protected override UIElement Build() => Frame("x", null, null, new Grid()); }
sealed class IntegrationsPage(MainWindow w) : Page(w) { protected override UIElement Build() => Frame("x", null, null, new Grid()); }
sealed class HealthPage(MainWindow w) : Page(w) { protected override UIElement Build() => Frame("x", null, null, new Grid()); }
sealed class PrivacyPage(MainWindow w) : Page(w) { protected override UIElement Build() => Frame("x", null, null, new Grid()); }
sealed class SettingsPage(MainWindow w) : Page(w) { protected override UIElement Build() => Frame("x", null, null, new Grid()); }
sealed class SceneDialog(AppController controller, ProfileScene? scene) : Dialog(scene == null ? "Yeni" : "Düzenle", 480) { public AppController C = controller; }
sealed class LinkRuleDialog(AppController controller, LinkRule? rule) : Dialog(rule == null ? "Yeni" : "Düzenle", 480) { public AppController C = controller; }
sealed class CommandPalette : Window { public CommandPalette(AppController c, Action<string> show, string query = "") { Content = new Grid(); } }
sealed class TourWindow : Window { public const int Steps = 4; public TourWindow(AppController c, int step = 0) { Content = new Grid(); } }
sealed class SingleWindow : Window { public SingleWindow(AppController c) { Content = new Grid(); } }
