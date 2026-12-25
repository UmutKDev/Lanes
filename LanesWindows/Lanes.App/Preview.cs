using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Lanes.Core;

namespace Lanes.App;

/// <summary>
/// <c>Lanes.exe --preview &lt;folder&gt; [--lang en] [--only overview,settings] [--theme dark] [--size 1120x740] [--scale 2]</c>:
/// draws every page and window with made-up accounts to PNG files. It reads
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
    }

    sealed record Shot(string Name, Func<AppController, Window> Make, Action<Window>? Prepare = null);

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
        try
        {
            var full = DemoController(Path.Combine(root, "full"), Option(args, "--lang") ?? "tr", empty: false);
            var empty = DemoController(Path.Combine(root, "empty"), Option(args, "--lang") ?? "tr", empty: true);
            foreach (var theme in themes)
            {
                Theme.Apply(theme);
                foreach (var shot in Shots(size[0], size[1]))
                {
                    if (only != null && !only.Contains(shot.Name)) continue;
                    try
                    {
                        var window = shot.Make(shot.Name.StartsWith("empty", StringComparison.Ordinal) ? empty : full);
                        window.ShowActivated = false;
                        window.WindowStartupLocation = WindowStartupLocation.Manual;
                        window.Left = window.Top = 0;
                        window.Show();
                        shot.Prepare?.Invoke(window);
                        await Task.Delay(150);
                        Save(window, Path.Combine(outDir, $"{shot.Name}-{theme.ToString().ToLowerInvariant()}.png"), scale);
                        window.Close();
                        Log($"{shot.Name} {theme}: ok");
                    }
                    catch (Exception e) { failures++; Log($"{shot.Name} {theme}: {e}"); }
                }
            }
        }
        catch (Exception e) { failures++; Log(e.ToString()); }
        finally { try { Directory.Delete(root, recursive: true); } catch (IOException) { } }
        Log(failures == 0 ? "PASS" : "FAIL");
        return failures == 0 ? 0 : 1;
    }

    static IEnumerable<Shot> Shots(double width, double height)
    {
        MainWindow Main(AppController c) => new(c) { Width = width, Height = height };
        foreach (var page in MainWindow.PageKeys)
            yield return new(page, Main, w => ((MainWindow)w).ShowPage(page));
        foreach (var page in new[] { "overview", "sessions", "links", "scenes", "timesheet" })
            yield return new("empty-" + page, Main, w => ((MainWindow)w).ShowPage(page));
        yield return new("palette", c => new CommandPalette(c, _ => { }));
        yield return new("tour", c => new TourWindow(c));
        yield return new("editor-new", c => new AccountEditor(Profile.Create(L.T("NewAccountName"), ProfileColor.Teal), isNew: true));
        yield return new("editor", c => new AccountEditor(c.Library.Profiles[1].Clone(), isNew: false));
        yield return new("single", c => new SingleWindow(c) { Width = width, Height = height });
    }

    /// <summary>Paints the window's content, with the window's own background behind it, at the given scale.</summary>
    public static void Save(Window window, string file, double scale = 2)
    {
        window.UpdateLayout();
        var element = (FrameworkElement)window.Content;
        var margin = element.Margin;
        var width = element.ActualWidth + margin.Left + margin.Right;
        var height = element.ActualHeight + margin.Top + margin.Bottom;
        var bitmap = new RenderTargetBitmap(Math.Max(1, (int)Math.Ceiling(width * scale)), Math.Max(1, (int)Math.Ceiling(height * scale)), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        var background = new DrawingVisual();
        using (var dc = background.RenderOpen()) dc.DrawRectangle(Ui.Res("WindowBackground"), null, new Rect(0, 0, width, height));
        bitmap.Render(background);
        bitmap.Render(element);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(file);
        encoder.Save(stream);
    }

    static AppController DemoController(string root, string language, bool empty)
    {
        var paths = new ProfilePaths(Path.Combine(root, "Lanes"), Path.Combine(root, "Roaming"), Path.Combine(root, "Home"));
        Directory.CreateDirectory(paths.Root);
        var tr = language != "en";
        var settings = new LanesSettings { Language = tr ? AppLanguage.Turkish : AppLanguage.English, FinishedTour = true };
        var demo = new DemoState();
        var library = new ProfileLibrary();
        var main = Profile.Create(tr ? "Ana hesap" : "Main account", ProfileColor.Blue, isDefault: true);
        main.Email = "umut@example.com";
        library.Add(main);
        if (!empty) Fill(paths, settings, demo, library, main, tr);
        settings.Save(paths);
        new ProfileStore(paths.ProfilesFile).Save(library);
        var controller = new AppController(paths, sideEffects: false) { Demo = demo };
        controller.Start();
        return controller;
    }

    static void Fill(ProfilePaths paths, LanesSettings settings, DemoState demo, ProfileLibrary library, Profile main, bool tr)
    {
        var now = DateTime.Now;
        var work = Profile.Create(tr ? "İş" : "Work", ProfileColor.Orange);
        work.Email = "umut@sirket.example";
        work.DailyLimitMinutes = 360;
        work.IdleQuitMinutes = 120;
        work.DefaultProjectFolder = @"C:\Projeler\odeme-servisi";
        work.LinkedFolders = [@"C:\Projeler\odeme-servisi", @"C:\Projeler\yonetim-paneli"];
        work.ExpectedEmailDomains = ["sirket.example"];
        var client = Profile.Create(tr ? "Müşteri" : "Client", ProfileColor.Green);
        client.Email = "ekip@musteri.example";
        client.Note = tr ? "Yalnız müşteri işleri" : "Client work only";
        client.AllowedFolders = [@"C:\Projeler\musteri"];
        var home = Profile.Create(tr ? "Kişisel" : "Personal", ProfileColor.Purple);
        home.Email = "umut@ev.example";
        home.LimitedUntil = LimitWatch.Until(3, DateTimeOffset.Now);
        home.HidesFromTaskbar = true;
        var old = Profile.Create(tr ? "Eski proje" : "Old project", ProfileColor.Gray);
        old.IsArchived = true;
        foreach (var p in new[] { work, client, home, old }) library.Add(p);

        demo.Running.Add(new(main.Id, 4120, null));
        demo.Running.Add(new(work.Id, 7344, null));
        demo.Running.Add(new(client.Id, 9012, null));
        demo.FrontProfileId = work.Id;
        demo.FrontSince = now.AddMinutes(-18);

        var morning = new ProfileScene { Name = tr ? "Sabah" : "Morning", ProfileIds = [main.Id, work.Id], OpensWhenLanesStarts = true, Schedule = new SceneSchedule { MinuteOfDay = 9 * 60, Weekdays = [2, 3, 4, 5, 6] } };
        var clientDay = new ProfileScene { Name = tr ? "Müşteri günü" : "Client day", ProfileIds = [client.Id, work.Id, home.Id] };
        library.AddScene(morning);
        library.AddScene(clientDay);

        settings.LinkRoutingEnabled = true;
        settings.LinkRules.ByKind[LinkKind.Code] = work.Id;
        settings.LinkRules.Rules.Add(new LinkRule { Name = "slack.exe", SourceApps = ["slack.exe"], Window = new LinkTimeWindow { StartMinute = 9 * 60, EndMinute = 18 * 60 }, TargetProfileId = work.Id });
        settings.LinkRules.Rules.Add(new LinkRule { Name = "outlook.exe", SourceApps = ["outlook.exe"], TargetProfileId = client.Id });
        settings.Shortcuts.Set(new KeyShortcut('1', ShortcutModifiers.Control | ShortcutModifiers.Alt, "1"), ShortcutTarget.Profile(main.Id));
        settings.Shortcuts.Set(new KeyShortcut('2', ShortcutModifiers.Control | ShortcutModifiers.Alt, "2"), ShortcutTarget.Profile(work.Id));

        (string Folder, string[] Titles)[] projects =
        [
            (@"C:\Projeler\odeme-servisi", tr ? ["İade akışına yeniden deneme ekle", "Webhook imzasını doğrula", "Kur çevriminde yuvarlama hatası"] : ["Add retries to the refund flow", "Verify webhook signatures", "Rounding bug in currency conversion"]),
            (@"C:\Projeler\yonetim-paneli", tr ? ["Kullanıcı tablosunu sayfala", "Koyu tema renkleri"] : ["Paginate the users table", "Dark theme colours"]),
            (@"C:\Projeler\musteri\katalog", tr ? ["Ürün aramasını hızlandır", "Görselleri WebP'ye çevir"] : ["Speed up product search", "Convert images to WebP"]),
            (@"C:\Projeler\blog", tr ? ["RSS beslemesi", "Yazı şablonunu sadeleştir"] : ["RSS feed", "Simplify the post template"]),
        ];
        foreach (var (folder, _) in projects)
            for (var p = folder; p.Length > 3; p = p[..Math.Max(2, p.LastIndexOf('\\'))]) demo.Folders.Add(p);
        demo.Folders.Add(@"C:\Users\umut\notlar");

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
        for (var back = 0; back < 30; back++)
        {
            var day = now.Date.AddDays(-back);
            var weekday = ((int)day.DayOfWeek + 6) % 7;
            foreach (var (id, minutes) in pattern)
            {
                var m = minutes[weekday] * (100 - back % 5 * 6) / 100.0;
                if (back == 0) m = Math.Min(m * 0.55, now.TimeOfDay.TotalMinutes / 3);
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
        Json.WriteAtomic(Path.Combine(paths.Root, "front-time.json"), front);
        Json.WriteAtomic(Path.Combine(paths.Root, "project-time.json"), code);

        var links = new LinkLog();
        void Link(int minutes, string kind, Profile to, string reason, string? source) => links.Entries.Add(new LinkLogEntry(Guid.NewGuid().ToString(), kind,
            DateTimeOffset.Now.AddMinutes(-minutes), tr ? $"{to.Name} hesabına iletildi." : $"Passed to {to.Name}.", to.Id, reason, source));
        Link(12, "Claude Code", work, tr ? "Claude Code bağlantıları bu hesaba gider." : "Claude Code links go to this account.", "chrome.exe");
        Link(74, tr ? "Yeni sohbet" : "New chat", work, tr ? "slack.exe kuralı" : "slack.exe rule", "slack.exe");
        Link(190, tr ? "Sohbete dön" : "Resume", client, tr ? "outlook.exe kuralı" : "outlook.exe rule", "outlook.exe");
        Link(60 * 22, tr ? "Bağlayıcı girişi" : "Connector sign-in", main, tr ? "Girişi bu hesap başlattı." : "This account started the sign-in.", "msedge.exe");
        links.Save(Path.Combine(paths.Root, "link-log.json"));

        var moves = new SessionMoveLog();
        moves.Add(new SessionMove(Guid.NewGuid().ToString(), DateTimeOffset.Now.AddHours(-3), home.Id, work.Id, ClaudeCodeSessionList.FolderName(projects[3].Folder),
            tr ? "RSS beslemesi" : "RSS feed", true, []));
        Json.WriteAtomic(Path.Combine(paths.Root, "session-moves.json"), moves);
    }
}
