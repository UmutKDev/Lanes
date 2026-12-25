using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Lanes.App.Platform;
using Lanes.Core;

namespace Lanes.App;

/// <summary>
/// <c>Lanes.exe --preview &lt;folder&gt; [--lang en] [--only overview,settings] [--theme dark] [--size 1120x740] [--scale 2]</c>:
/// draws every page and window with made-up accounts to PNG files. --only takes names from <see cref="Shots"/>, also as "account*". It reads
/// and changes nothing of the user's; the data lives in a temporary folder.
/// </summary>
static class Preview
{
    /// <summary>What the pretend computer looks like to <see cref="AppController"/>.</summary>
    public sealed class DemoState
    {
        public List<RunningInstance> Running { get; } = [];
        public string? FrontProfileId { get; set; }
        public DateTime FrontSince { get; set; }
        public HashSet<string> Folders { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<(BrowserHost.Browser Browser, BrowserRegistration.State State)> Browsers { get; set; } = [];
        public bool LacksHelper { get; set; }
        public bool LinksNeedChoice { get; set; }
    }

    /// <param name="Prepare">Brings the window to what the picture should show, such as a page or an open menu.</param>
    /// <param name="Empty">Uses the pretend computer that has only the main account.</param>
    /// <param name="After">Takes back what Prepare changed on the pretend computer, for the pictures that follow.</param>
    sealed record Shot(string Name, Func<AppController, Window> Make, Action<Window>? Prepare = null, bool Empty = false, Action? After = null);

    static string? Option(string[] args, string name)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    public static async Task<int> Run(string[] args)
    {
        var outDir = Option(args, "--preview")!;
        Directory.CreateDirectory(outDir);
        var log = new List<string>();
        void Log(string line) { log.Add(line); File.WriteAllLines(Path.Combine(outDir, "preview.log"), log); }
        var only = Option(args, "--only")?.Split(',').ToHashSet();
        var themes = Option(args, "--theme") switch { "light" => new[] { AppTheme.Light }, "dark" => [AppTheme.Dark], _ => [AppTheme.Light, AppTheme.Dark] };
        var size = (Option(args, "--size") ?? "1120x740").Split('x').Select(double.Parse).ToArray();
        var scale = double.Parse(Option(args, "--scale") ?? "2", System.Globalization.CultureInfo.InvariantCulture);
        var root = Path.Combine(Path.GetTempPath(), "lanes-preview-" + Environment.ProcessId);
        var failures = 0;
        Theme.Pictures = true;
        try
        {
            if (Theme.FontProblems() is { Count: > 0 } problems) { failures++; Log("Fonts: " + string.Join("; ", problems)); }
            var full = DemoController(Path.Combine(root, "full"), Option(args, "--lang") ?? "tr", empty: false);
            var empty = DemoController(Path.Combine(root, "empty"), Option(args, "--lang") ?? "tr", empty: true);
            foreach (var theme in themes)
            {
                Theme.Apply(theme);
                foreach (var shot in Shots(full, size[0], size[1]))
                {
                    if (only != null && !only.Any(o => o == shot.Name || o.EndsWith('*') && shot.Name.StartsWith(o[..^1], StringComparison.Ordinal))) continue;
                    try
                    {
                        var window = shot.Make(shot.Empty ? empty : full);
                        window.ShowActivated = false;
                        window.WindowStartupLocation = WindowStartupLocation.Manual;
                        window.Left = window.Top = 0;
                        window.Show();
                        await Task.Delay(60);
                        // A dialog runs until it is closed, so what opens it must not be waited for.
                        if (shot.Prepare != null) _ = window.Dispatcher.BeginInvoke(() => shot.Prepare(window));
                        await Task.Delay(250);
                        // What the page or dialog still has to do, also on a slow machine.
                        await window.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                        Save(window, Path.Combine(outDir, $"{shot.Name}-{theme.ToString().ToLowerInvariant()}.png"), scale);
                        // A menu that never closes would keep every later page from being built again.
                        foreach (var menu in Popups().SelectMany(Inside<ContextMenu>).ToList()) menu.IsOpen = false;
                        foreach (var over in window.OwnedWindows.Cast<Window>().ToList()) over.Close();
                        window.Close();
                        await Task.Delay(30);
                        Log($"{shot.Name} {theme}: ok");
                    }
                    catch (Exception e) { failures++; Log($"{shot.Name} {theme}: {e}"); }
                    finally { shot.After?.Invoke(); }
                }
            }
        }
        catch (Exception e) { failures++; Log(e.ToString()); }
        finally { try { Directory.Delete(root, recursive: true); } catch (IOException) { } }
        Log(failures == 0 ? "PASS" : "FAIL");
        return failures == 0 ? 0 : 1;
    }

    static IEnumerable<Shot> Shots(AppController full, double width, double height)
    {
        MainWindow Main(AppController c) => new(c) { Width = width, Height = height };
        Shot PageShot(string name, string page, bool empty = false) => new(name, Main, w => ((MainWindow)w).ShowPage(page), empty);
        var work = full.Library.Profiles[1];
        foreach (var page in MainWindow.PageKeys) yield return PageShot(page, page);
        foreach (var part in new[] { "general", "folders", "identity", "data" }) yield return PageShot("account-" + part, $"account:{work.Id}:{part}");
        yield return PageShot("account-main", "account:" + full.Library.DefaultProfile!.Id);
        yield return PageShot("archive", "archive");
        foreach (var page in new[] { "overview", "sessions", "links", "scenes", "timesheet" }) yield return PageShot("empty-" + page, page, empty: true);
        yield return new("add", Main, w => ((MainWindow)w).AddAccount());
        yield return new("menu", Main, w => Menu.Show(((MainWindow)w).AccountMenu(work, fromList: true), (FrameworkElement)w.Content, atPointer: true));
        yield return PageShot("sessions-account", "sessions:" + work.Id);
        yield return new("sessions-search", Main, w => { ((MainWindow)w).ShowPage("sessions"); Type(w, L.S("iade", "refund")); });
        yield return new("sessions-none", Main, w => { ((MainWindow)w).ShowPage("sessions"); Type(w, "qqq"); });
        yield return new("sessions-moves", Main, w => { ((MainWindow)w).ShowPage("sessions"); Press(w, L.S("Kopyalananlar", "Copied sessions")); });
        yield return new("sessions-undo", Main, w => { ((MainWindow)w).ShowPage("sessions"); w.UpdateLayout(); Inside<SessionsPage>(w).First().Undo(full.Moves.Moves[0]); });
        yield return new("sessions-targets", Main, w => { ((MainWindow)w).ShowPage("sessions"); Press(w, L.S("Başka bir hesapta sürdür", "Continue in another account"), L.S(", diğer", ", more")); });
        yield return PageShot("timesheet-before", $"timesheet:{Timesheet.WeekStartContaining(DateTime.Today).AddDays(-7):yyyy-MM-dd}");
        yield return PageShot("timesheet-old", $"timesheet:{Timesheet.WeekStartContaining(DateTime.Today).AddDays(-35):yyyy-MM-dd}");
        yield return new("timesheet-off", Main, w =>
        {
            full.Settings.TracksFrontTime = false;
            ((MainWindow)w).ShowPage("timesheet");
            full.Settings.TracksFrontTime = true;
        });
        yield return PageShot("links-log", "links:log");
        yield return PageShot("settings-shortcuts", "settings:shortcuts");
        yield return PageShot("settings-updates", "settings:updates");
        Shot With(string name, string page, Action change, Action back) => new(name, Main, w => { change(); HealthChecks.Forget(); ((MainWindow)w).ShowPage(page); }, After: () => { back(); HealthChecks.Forget(); });
        Shot Update(string name, Updater.Status state, bool found = false, int? percent = null) => With("update-" + name, "settings:updates",
            () => Updater.Pretend(state, found ? new(new Version(1, 1, 0), "windows-v1.1.0", "", "") : null, percent), () => Updater.Pretend(new(Updater.Phase.Idle)));
        yield return Update("checking", new(Updater.Phase.Checking));
        yield return Update("current", new(Updater.Phase.UpToDate));
        yield return Update("ready", new(Updater.Phase.Ready), found: true);
        yield return Update("downloading", new(Updater.Phase.Downloading), found: true, percent: 42);
        yield return Update("starting", new(Updater.Phase.Starting), found: true);
        yield return Update("offline", new(Updater.Phase.CheckFailed, Updater.Problem.NoNetwork));
        yield return Update("blocked", new(Updater.Phase.InstallFailed, Updater.Problem.Installer), found: true);
        yield return Update("unfinished", new(Updater.Phase.InstallFailed, Updater.Problem.Unfinished), found: true);
        void Taken(bool on) => full.SetHotkeyConflicts(on ? [ShortcutTarget.Palette, ShortcutTarget.Profile(work.Id)] : []);
        yield return With("shortcuts-taken", "settings:shortcuts", () => Taken(true), () => Taken(false));
        var browsers = full.Demo!.Browsers;
        yield return With("health-problems", "health",
            () => { Taken(true); full.Edit(work.Id, p => p.ExpectedEmailDomains = ["norda.com.tr"]); full.Demo.Browsers = [browsers[0], (browsers[1].Browser, BrowserRegistration.State.Outdated)]; },
            () => { Taken(false); full.Edit(work.Id, p => p.ExpectedEmailDomains = ["norda.example"]); full.Demo.Browsers = browsers; });
        yield return With("links-choose", "links", () => full.Demo.LinksNeedChoice = true, () => full.Demo.LinksNeedChoice = false);
        yield return With("health-links", "health", () => full.Demo.LinksNeedChoice = true, () => full.Demo.LinksNeedChoice = false);
        void Extension(bool on) => full.Settings.BrowserHostEnabled = full.Settings.DoneNotifications = full.Settings.WaitingNotifications = on;
        yield return With("integrations-off", "integrations", () => Extension(false), () => Extension(true));
        yield return With("integrations-trouble", "integrations",
            () => { full.Demo.LacksHelper = true; full.Demo.Browsers = [(BrowserHost.Browsers[0], BrowserRegistration.State.Missing), (BrowserHost.Browsers[1], BrowserRegistration.State.Outdated), (BrowserHost.Browsers[3], BrowserRegistration.State.Foreign)]; },
            () => { full.Demo.LacksHelper = false; full.Demo.Browsers = browsers; });
        yield return new("scene-edit", Main, w => { ((MainWindow)w).ShowPage("scenes"); new SceneDialog(full, full.Library.Scenes[0]).Ask(w); });
        yield return new("scene-new", Main, w => { ((MainWindow)w).ShowPage("scenes"); new SceneDialog(full, null).Ask(w); });
        yield return new("rule-edit", Main, w => { ((MainWindow)w).ShowPage("links"); new LinkRuleDialog(full, full.Settings.LinkRules.Rules[0]).Ask(w); });
        yield return new("rule-new", Main, w => { ((MainWindow)w).ShowPage("links"); new LinkRuleDialog(full, null).Ask(w); });
        yield return new("rule-error", Main, w => { ((MainWindow)w).ShowPage("links"); PressMain(new LinkRuleDialog(full, null)).Ask(w); });
        yield return new("rule-programs", Main, w => { ((MainWindow)w).ShowPage("links"); PressMenu(new LinkRuleDialog(full, full.Settings.LinkRules.Rules[0])).Ask(w); });
        yield return new("rule-night", Main, w => { ((MainWindow)w).ShowPage("links"); new LinkRuleDialog(full, full.Settings.LinkRules.Rules[2]).Ask(w); });
        yield return new("scene-error", Main, w => { ((MainWindow)w).ShowPage("scenes"); PressMain(new SceneDialog(full, null)).Ask(w); });
        yield return new("links-off", c =>
        {
            c.Settings.LinkRoutingEnabled = false;
            var window = Main(c);
            window.Closed += (_, _) => c.Settings.LinkRoutingEnabled = true;
            return window;
        }, w => ((MainWindow)w).ShowPage("links"));
        yield return new("odd-overview", c => Odd(c, Main(c)), w => ((MainWindow)w).ShowPage("overview"));
        yield return new("overview-many", c => Many(c, Main(c)), w => ((MainWindow)w).ShowPage("overview"));
        yield return new("odd-links", c => Odd(c, Main(c)), w => ((MainWindow)w).ShowPage("links"));
        yield return new("odd-scenes", c => Odd(c, Main(c)), w => ((MainWindow)w).ShowPage("scenes"));
        yield return new("odd-log", c => Odd(c, Main(c)), w => ((MainWindow)w).ShowPage("links:log"));
        yield return new("odd-scene-edit", c => Odd(c, Main(c)), w => { ((MainWindow)w).ShowPage("scenes"); new SceneDialog(full, full.Library.Scenes[^1]).Ask(w); });
        yield return new("rule-menu", Main, w => { ((MainWindow)w).ShowPage("links"); PressMenu(w); });
        yield return new("scene-menu", Main, w => { ((MainWindow)w).ShowPage("scenes"); PressMenu(w); });
        yield return new("delete", Main, w => ((MainWindow)w).DeleteAccount(full.Library.Profiles[3]));
        yield return new("tray", Main, w => Menu.Show(TrayIcon.MakeMenu(full, () => { }, () => { }), (FrameworkElement)w.Content, atPointer: true));
        yield return new("palette", c => new CommandPalette(c, _ => { }));
        yield return new("palette-search", c => new CommandPalette(c, _ => { }, L.S("müş", "cli")));
        yield return new("palette-none", c => new CommandPalette(c, _ => { }, "qqq"));
        for (var step = 0; step < TourWindow.Steps; step++) { var at = step; yield return new($"tour-{at + 1}", c => new TourWindow(c, at)); }
        SingleWindow Single(AppController c, Profile? chosen) => new(c, chosen?.Id) { Width = width, Height = height };
        yield return new("single", c => Single(c, work));
        yield return new("single-closed", c => Single(c, full.Library.Profiles[3]));
        yield return new("single-none", c => Single(c, null));
    }

    /// <summary>Clicks the first button whose name ends with one of these, once the page is laid out.</summary>
    static void Press(Window window, params string[] names)
    {
        window.UpdateLayout();
        Inside<Button>(window).FirstOrDefault(b => names.Any(System.Windows.Automation.AutomationProperties.GetName(b).EndsWith))?.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
    }

    /// <summary>Types in the page's search field.</summary>
    static void Type(Window window, string text)
    {
        window.UpdateLayout();
        if (Inside<TextBox>(window).FirstOrDefault() is { } box) box.Text = text;
    }

    public static IEnumerable<T> Inside<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var inner in Inside<T>(child)) yield return inner;
        }
    }

    /// <summary>Long names, an archived account and an empty scene, for as long as the window is open.</summary>
    static MainWindow Odd(AppController c, MainWindow window)
    {
        var (work, old) = (c.Library.Profiles[1], c.Library.Profiles[^1]);
        var (name, rules, kinds, scenes) = (work.Name, c.Settings.LinkRules.Rules.ToList(), new Dictionary<LinkKind, string?>(c.Settings.LinkRules.ByKind), c.Library.Scenes.ToList());
        work.Name = "Norda Teknoloji ve Danışmanlık A.Ş.";
        c.Settings.LinkRules.Rules.Add(new LinkRule { SourceApps = ["ms-teams.exe", "discord.exe", "msedge.exe"], Kinds = [LinkKind.Resume, LinkKind.Code], Window = new LinkTimeWindow { StartMinute = 600, EndMinute = 600, Weekdays = [2, 4, 1] }, TargetProfileId = old.Id });
        c.Settings.LinkRules.Rules.Add(new LinkRule { Kinds = [LinkKind.Settings] });
        c.Settings.LinkRules.ByKind[LinkKind.Cowork] = old.Id;
        c.Library.AddScene(new ProfileScene { Name = L.S("Her sabah açtığım bütün hesaplar ve projeler", "Every account and project of my morning"), ProfileIds = [.. c.Library.Profiles.Select(p => p.Id)], Schedule = new SceneSchedule { MinuteOfDay = 1439, Weekdays = [2, 4, 1] } });
        c.Library.AddScene(new ProfileScene { Name = L.S("Boş", "Empty") });
        window.Closed += (_, _) => { work.Name = name; c.Settings.LinkRules.Rules = rules; c.Settings.LinkRules.ByKind = kinds; c.Library.Scenes = scenes; };
        return window;
    }

    /// <summary>So many accounts that the start page lists them in a table.</summary>
    static MainWindow Many(AppController c, MainWindow window)
    {
        var before = c.Library.Profiles.ToList();
        foreach (var name in new[] { "Kavak", L.S("Uzun adı olan bir müşterinin hesabı", "The account of a client with a long name"), L.S("Deneme", "Tests"), L.S("Okul", "School") })
            c.Library.Add(Profile.Create(name, ProfileColors.NextFree(c.Library.Profiles.Select(p => p.Color))));
        window.Closed += (_, _) => c.Library.Profiles = before;
        return window;
    }

    /// <summary>Clicks a dialog's main button once it is open, to show what it says about empty fields.</summary>
    static Dialog PressMain(Dialog dialog) => WhenLoaded(dialog, b => b.IsDefault);

    /// <summary>Opens the first menu of a dialog, or of a window's page.</summary>
    static Dialog PressMenu(Dialog dialog) => WhenLoaded(dialog, OpensMenu);
    static void PressMenu(Window window) => window.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => Press(window, OpensMenu));

    static bool OpensMenu(Button b) => b.Content is Glyph && b.ToolTip is string tip && (tip.EndsWith("diğer", StringComparison.Ordinal) || tip.EndsWith("more", StringComparison.Ordinal))
        || b.Content is StackPanel { Children: [.., Glyph] };

    static Dialog WhenLoaded(Dialog dialog, Func<Button, bool> which)
    {
        dialog.Loaded += (_, _) => dialog.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () => Press(dialog, which));
        return dialog;
    }

    static void Press(DependencyObject root, Func<Button, bool> which) => Inside<Button>(root).FirstOrDefault(which)?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    /// <summary>
    /// Paints the window's content over the window's own background, then the
    /// dialogs, menus and lists that are open over it, at the given scale.
    /// </summary>
    public static void Save(Window window, string file, double scale = 2)
    {
        window.UpdateLayout();
        var element = (FrameworkElement)window.Content;
        var margin = element.Margin;
        var width = element.ActualWidth + margin.Left + margin.Right;
        var height = element.ActualHeight + margin.Top + margin.Bottom;
        var bitmap = new RenderTargetBitmap(Math.Max(1, (int)Math.Ceiling(width * scale)), Math.Max(1, (int)Math.Ceiling(height * scale)), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        void Fill(string key, Rect rect)
        {
            var ground = new DrawingVisual();
            using (var dc = ground.RenderOpen()) dc.DrawRectangle(Ui.Res(key), null, rect);
            bitmap.Render(ground);
        }
        Fill(window is MainWindow or SingleWindow or TourWindow ? "WindowBackground" : "Pop", new Rect(0, 0, width, height));
        bitmap.Render(element);

        var origin = element.PointToScreen(new Point(0, 0));
        void Over(FrameworkElement top, bool solid)
        {
            var at = top.PointToScreen(new Point(0, 0)) - origin;
            var dpi = VisualTreeHelper.GetDpi(top);
            var rect = new Rect(at.X / dpi.DpiScaleX, at.Y / dpi.DpiScaleY, top.ActualWidth, top.ActualHeight);
            if (solid) Fill("Pop", rect);
            var picture = new DrawingVisual();
            using (var dc = picture.RenderOpen())
                dc.DrawRectangle(new VisualBrush(top) { Stretch = Stretch.None, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, top.ActualWidth, top.ActualHeight) }, null, rect);
            bitmap.Render(picture);
        }
        foreach (Window dialog in window.OwnedWindows) if (dialog.Content is FrameworkElement content) Over(content, solid: true);
        foreach (var popup in Popups()) Over(popup, solid: false);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(file);
        encoder.Save(stream);
    }

    /// <summary>The open menus and lists.</summary>
    static IEnumerable<FrameworkElement> Popups() => PresentationSource.CurrentSources.OfType<System.Windows.Interop.HwndSource>().Select(s => s.RootVisual).OfType<FrameworkElement>()
        .Where(r => r.GetType().Name == "PopupRoot" && r.IsVisible);

    static AppController DemoController(string root, string language, bool empty)
    {
        var paths = new ProfilePaths(Path.Combine(root, "Lanes"), Path.Combine(root, "Roaming"), Path.Combine(root, "Home"));
        Directory.CreateDirectory(paths.Root);
        var tr = L.Turkish = CoreText.Turkish = language != "en";
        var settings = new LanesSettings { Language = tr ? AppLanguage.Turkish : AppLanguage.English, FinishedTour = true };
        var demo = new DemoState();
        var library = new ProfileLibrary();
        var main = Profile.Create(tr ? "Ana hesap" : "Main account", ProfileColor.Blue, isDefault: true);
        main.Email = "deniz@example.com";
        library.Add(main);
        if (!empty) Fill(paths, settings, demo, library, main, tr);
        settings.Save(paths);
        new ProfileStore(paths.ProfilesFile).Save(library);
        var controller = new AppController(paths, sideEffects: false) { Demo = demo };
        controller.Start();
        return controller;
    }

    static void WriteText(string file, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
    }

    static void Fill(ProfilePaths paths, LanesSettings settings, DemoState demo, ProfileLibrary library, Profile main, bool tr)
    {
        var now = DateTime.Now;
        var work = Profile.Create(tr ? "İş" : "Work", ProfileColor.Orange);
        work.Email = "deniz@norda.example";
        work.DailyLimitMinutes = 360;
        work.IdleQuitMinutes = 120;
        work.DefaultProjectFolder = @"C:\Projeler\odeme-servisi";
        work.AllowedFolders = [@"C:\Projeler\odeme-servisi", @"C:\Projeler\yonetim-paneli"];
        work.AccountClass = "employer";
        work.Note = tr ? "Norda, e-ticaret ekibi" : "Norda, e-commerce team";
        work.ExpectedEmailDomains = ["norda.example"];
        var client = Profile.Create(tr ? "Müşteri" : "Client", ProfileColor.Green);
        client.Email = "deniz@kavak.example";
        client.Note = tr ? "Yalnız müşteri işleri" : "Client work only";
        client.AllowedFolders = [@"C:\Projeler\kavak"];
        client.AccountClass = "client";
        var home = Profile.Create(tr ? "Kişisel" : "Personal", ProfileColor.Purple);
        home.Email = "deniz.ozel@example.com";
        home.LimitedUntil = LimitWatch.Until(3, DateTimeOffset.Now);
        home.HidesFromTaskbar = true;
        var old = Profile.Create(tr ? "Eski proje" : "Old project", ProfileColor.Gray);
        old.IsArchived = true;
        foreach (var p in new[] { work, client, home, old }) library.Add(p);

        // Who is signed in: the same files the real apps write.
        foreach (var p in new[] { main, work, client })
        {
            WriteText(paths.ClaudeCodeAccountFile(p), new System.Text.Json.Nodes.JsonObject { ["oauthAccount"] = new System.Text.Json.Nodes.JsonObject { ["emailAddress"] = p.Email, ["accountUuid"] = p.Id } }.ToJsonString());
            WriteText(paths.DesktopConfigFile(p), new System.Text.Json.Nodes.JsonObject { ["lastKnownAccountUuid"] = p.Id }.ToJsonString());
        }

        demo.Running.Add(new(main.Id, 4120, null));
        demo.Running.Add(new(work.Id, 7344, null));
        demo.Running.Add(new(client.Id, 9012, null));
        demo.FrontProfileId = work.Id;
        demo.FrontSince = now.AddMinutes(-18);

        var morning = new ProfileScene { Name = tr ? "Sabah" : "Morning", ProfileIds = [main.Id, work.Id], OpensWhenLanesStarts = true, Schedule = new SceneSchedule { MinuteOfDay = 9 * 60, Weekdays = [2, 3, 4, 5, 6] } };
        var clientDay = new ProfileScene { Name = tr ? "Müşteri günü" : "Client day", ProfileIds = [client.Id, work.Id, home.Id] };
        library.AddScene(morning);
        library.AddScene(clientDay);
        settings.Shortcuts.Set(new KeyShortcut('S', ShortcutModifiers.Control | ShortcutModifiers.Alt, "S"), ShortcutTarget.Scene(morning.Id));

        demo.Browsers = [(BrowserHost.Browsers[0], BrowserRegistration.State.Current), (BrowserHost.Browsers[1], BrowserRegistration.State.Current)];
        settings.LastUpdateCheck = now.AddHours(-3);

        foreach (var folder in new[] { @"C:\Projeler\blog", @"C:\Projeler\kavak\katalog", @"C:\Projeler\odeme-servisi" }) settings.RecentFolders.Use(folder);
        settings.LinkRoutingEnabled = true;
        settings.LinkRules.ByKind[LinkKind.Code] = work.Id;
        settings.LinkRules.ByKind[LinkKind.NewChat] = null;
        settings.LinkRules.FallbackProfileId = main.Id;
        settings.LinkRules.Rules.Add(new LinkRule { Name = "slack.exe", SourceApps = ["slack.exe"], Window = new LinkTimeWindow { StartMinute = 9 * 60, EndMinute = 18 * 60, Weekdays = [2, 3, 4, 5, 6] }, TargetProfileId = work.Id });
        settings.LinkRules.Rules.Add(new LinkRule { Name = "outlook.exe", SourceApps = ["outlook.exe"], TargetProfileId = client.Id });
        settings.LinkRules.Rules.Add(new LinkRule { Name = tr ? "Akşam" : "Evening", IsEnabled = false, Kinds = [LinkKind.NewChat, LinkKind.Cowork], Window = new LinkTimeWindow { StartMinute = 19 * 60, EndMinute = 2 * 60 }, TargetProfileId = home.Id });
        settings.Shortcuts.Set(new KeyShortcut('1', ShortcutModifiers.Control | ShortcutModifiers.Alt, "1"), ShortcutTarget.Profile(main.Id));
        settings.Shortcuts.Set(new KeyShortcut('2', ShortcutModifiers.Control | ShortcutModifiers.Alt, "2"), ShortcutTarget.Profile(work.Id));

        (string Folder, string[] Titles)[] projects =
        [
            (@"C:\Projeler\odeme-servisi", tr ? ["İade akışına yeniden deneme ekle", "Webhook imzasını doğrula", "Kur çevriminde yuvarlama hatası"] : ["Add retries to the refund flow", "Verify webhook signatures", "Rounding bug in currency conversion"]),
            (@"C:\Projeler\yonetim-paneli", tr ? ["Kullanıcı tablosunu sayfala", "Koyu tema renkleri"] : ["Paginate the users table", "Dark theme colors"]),
            (@"C:\Projeler\kavak\katalog", tr ? ["Ürün aramasını hızlandır", "Görselleri WebP'ye çevir"] : ["Speed up product search", "Convert images to WebP"]),
            (@"C:\Projeler\blog", tr ? ["RSS beslemesi", "Yazı şablonunu sadeleştir"] : ["RSS feed", "Simplify the post template"]),
        ];
        foreach (var (folder, _) in projects)
            for (var p = folder; p.Length > 3; p = p[..Math.Max(2, p.LastIndexOf('\\'))]) demo.Folders.Add(p);
        demo.Folders.Add(@"C:\Users\demo\notlar");

        (Profile Who, int Project)[] owners = [(work, 0), (work, 1), (client, 2), (main, 3)];
        var minutesAgo = new[] { 6, 48, 95, 60 * 5, 60 * 21, 60 * 26, 60 * 47, 60 * 72, 60 * 98 };
        var next = 0;
        var account = Guid.NewGuid().ToString();
        for (var round = 0; round < 3; round++)
            foreach (var (who, index) in owners)
            {
                var (folder, titles) = projects[index];
                if (round >= titles.Length || next >= minutesAgo.Length) continue;
                var id = Guid.NewGuid().ToString();
                var name = ClaudeCodeSessionList.FolderName(folder);
                var file = Path.Combine(paths.ProjectsDirectory(who), name, id + ".jsonl");
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllText(file, "{}\n");
                File.SetLastWriteTime(file, now.AddMinutes(-minutesAgo[next++]));
                if (round == 2) continue;
                var records = Path.Combine(paths.EffectiveDesktopDataDirectory(who), DesktopSessionHandoff.RecordsFolderName, account, account);
                Directory.CreateDirectory(records);
                File.WriteAllText(Path.Combine(records, $"local_{Guid.NewGuid()}.json"),
                    new System.Text.Json.Nodes.JsonObject { ["cliSessionId"] = id, ["title"] = titles[round] }.ToJsonString());
            }

        var front = new FrontTimeLog();
        var code = new ProjectTimeLog();
        var pattern = new Dictionary<string, int[]>
        {
            [main.Id] = [64, 41, 88, 35, 52, 110, 74],
            [work.Id] = [285, 312, 246, 301, 268, 25, 0],
            [client.Id] = [92, 135, 160, 78, 141, 0, 0],
            [home.Id] = [18, 0, 32, 24, 41, 95, 120],
        };
        for (var back = 0; back < 60; back++)
        {
            var day = now.Date.AddDays(-back);
            var weekday = ((int)day.DayOfWeek + 6) % 7;
            foreach (var (id, minutes) in pattern)
            {
                var m = minutes[weekday] * (100 - back % 5 * 6) / 100.0;
                if (back == 0) m = Math.Min(m * 0.55, now.TimeOfDay.TotalMinutes / 3);
                if (back >= FrontTimeLog.KeptDays) continue;
                if (m > 0) front.Days.TryAdd(FrontTimeLog.DayKey(day), new());
                if (m > 0) front.Days[FrontTimeLog.DayKey(day)][id] = m * 60;
            }
            void Code(Profile who, int project, double minutes)
            {
                if (minutes <= 0) return;
                var key = FrontTimeLog.DayKey(day);
                if (!code.Days.TryGetValue(key, out var d)) code.Days[key] = d = new();
                if (!d.TryGetValue(who.Id, out var a)) d[who.Id] = a = new();
                a[ClaudeCodeSessionList.FolderName(projects[project].Folder)] = minutes * 60;
            }
            var share = back == 0 ? 0.5 : 1;
            Code(work, 0, pattern[work.Id][weekday] * 0.42 * share);
            Code(work, 1, pattern[work.Id][weekday] * 0.2 * share);
            Code(client, 2, pattern[client.Id][weekday] * 0.6 * share);
            Code(main, 3, weekday >= 5 ? pattern[main.Id][weekday] * 0.5 * share : 0);
        }
        // The archived account was still in use until ten days ago.
        for (var back = 10; back < 24; back++) front.Days[FrontTimeLog.DayKey(now.Date.AddDays(-back))][old.Id] = (20 + back * 7 % 45) * 60;
        Json.WriteAtomic(Path.Combine(paths.Root, "front-time.json"), front);
        Json.WriteAtomic(Path.Combine(paths.Root, "project-time.json"), code);

        var links = new LinkLog();
        void Link(int minutes, string kind, Profile to, string reason, string? source) => links.Entries.Add(new LinkLogEntry(Guid.NewGuid().ToString(), kind,
            DateTimeOffset.Now.AddMinutes(-minutes), tr ? $"{to.Name} hesabına iletildi." : $"Passed to {to.Name}.", to.Id, reason, source));
        static string Why(LinkReasonKind kind, string? rule = null) => new LinkReason(kind, rule).Describe();
        var byKind = Why(LinkReasonKind.Kind);
        var inFront = Why(LinkReasonKind.Frontmost);
        Link(12, "Claude Code", work, byKind, "chrome.exe");
        Link(74, tr ? "Yeni sohbet" : "New chat", work, Why(LinkReasonKind.Rule, "Slack"), "slack.exe");
        Link(190, tr ? "Sohbeti sürdür" : "Resume a chat", client, Why(LinkReasonKind.Rule, "Outlook"), "outlook.exe");
        Link(60 * 22, tr ? "Bağlayıcı girişi" : "Connector", main, Why(LinkReasonKind.FlowStarter), "msedge.exe");
        links.Entries.Add(new LinkLogEntry(Guid.NewGuid().ToString(), tr ? "Tanınmayan" : "Unknown", DateTimeOffset.Now.AddHours(-23), tr ? "Adres tanınmadı." : "The address isn't known.", Source: "notion.exe"));
        Link(60 * 26, tr ? "Yeni sohbet" : "New chat", main, inFront, null);
        Link(60 * 50, "Cowork", client, inFront, "chrome.exe");
        links.Save(Path.Combine(paths.Root, "link-log.json"));

        var moves = new SessionMoveLog();
        moves.Add(new SessionMove(Guid.NewGuid().ToString(), DateTimeOffset.Now.AddHours(-3), home.Id, work.Id, ClaudeCodeSessionList.FolderName(projects[3].Folder),
            tr ? "RSS beslemesi" : "RSS feed", true, []));
        Json.WriteAtomic(Path.Combine(paths.Root, "session-moves.json"), moves);
    }
}
