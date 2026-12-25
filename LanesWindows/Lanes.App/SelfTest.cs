using System.Text.Json;
using Lanes.App.Platform;
using Lanes.Core;

namespace Lanes.App;

/// <summary>
/// <c>Lanes.exe --self-test &lt;folder&gt;</c>: opens three accounts with the
/// real code paths, checks each Claude window got its own taskbar identity,
/// and writes a report and a screenshot to the folder. CI runs it on Windows
/// with the real Claude app.
/// </summary>
static class SelfTest
{
    public static async Task<int> Run(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var log = new List<string>();
        void Log(string line) { log.Add($"{DateTime.Now:HH:mm:ss} {line}"); File.WriteAllLines(Path.Combine(outDir, "selftest.log"), log); }
        try
        {
            var standard = ProfilePaths.Standard();
            var paths = standard with { Root = Path.Combine(outDir, "LanesRoot") };
            var controller = new AppController(paths, sideEffects: false);
            controller.Start();
            Log($"Installation: {controller.Installation}");
            if (controller.Installation is not ClaudeInstallation.Standard) return 2;

            var work = Profile.Create("İş", ProfileColor.Red);
            var client = Profile.Create("Müşteri", ProfileColor.Green);
            controller.Add(work);
            controller.Add(client);
            var main = controller.Library.DefaultProfile!;
            Log($"Accounts: {string.Join(", ", controller.Library.Profiles.Select(p => $"{p.Name}={p.Id}"))}");

            foreach (var profile in controller.Library.Profiles)
            {
                controller.Open(profile);
                Log($"Opened {profile.Name}");
                await Task.Delay(TimeSpan.FromSeconds(12));
            }
            await WaitFor(() => controller.Library.Profiles.All(p => WindowsOf(controller, p).Count > 0), TimeSpan.FromSeconds(60));
            controller.Refresh();
            await Task.Delay(TimeSpan.FromSeconds(3));

            var pidsBefore = controller.Running.Select(r => r.Pid).ToHashSet();
            controller.Open(work);
            await Task.Delay(TimeSpan.FromSeconds(8));
            controller.Refresh();
            var reopenedMakesNoNewCopy = controller.Running.Count(r => r.ProfileId == work.Id) == 1
                && controller.Running.Select(r => r.Pid).ToHashSet().SetEquals(pidsBefore);
            Log($"Reopen keeps one copy: {reopenedMakesNoNewCopy}");

            var accounts = new List<object>();
            var ok = reopenedMakesNoNewCopy;
            var seenIds = new HashSet<string>();
            foreach (var profile in controller.Library.Profiles)
            {
                var expected = TaskbarIdentity.For(profile, Environment.ProcessPath!, paths.IconFile(profile)).AppUserModelId;
                var windows = WindowsOf(controller, profile).Select(h => new
                {
                    Title = Native.WindowText(h),
                    Class = Native.ClassName(h),
                    AppId = TaskbarStamp.ReadAppId(h),
                    HasIcon = Native.SendMessage(h, Native.WM_GETICON, Native.ICON_BIG, IntPtr.Zero) != IntPtr.Zero,
                }).ToList();
                var dataDir = paths.EffectiveDesktopDataDirectory(profile);
                var entries = Directory.Exists(dataDir) ? Directory.GetFileSystemEntries(dataDir).Length : 0;
                var good = windows.Count > 0 && windows.All(w => w.AppId == expected && w.HasIcon) && File.Exists(paths.IconFile(profile)) && entries > 0;
                ok &= good && seenIds.Add(expected);
                accounts.Add(new { profile.Name, profile.Id, Expected = expected, Windows = windows, DataDirectory = dataDir, DataEntries = entries, IconFile = File.Exists(paths.IconFile(profile)), Good = good });
                Log($"{profile.Name}: windows={windows.Count} good={good}");
            }

            Screenshot(outDir);
            ok &= await RenderPages(controller, outDir, Log);
            File.WriteAllText(Path.Combine(outDir, "report.json"), JsonSerializer.Serialize(new
            {
                Ok = ok,
                ReopenKeepsOneCopy = reopenedMakesNoNewCopy,
                Running = controller.Running,
                Processes = ClaudeProcesses.List().Select(p => new { p.Pid, p.ParentPid, p.ExecutablePath, CommandLine = p.CommandLine.Length > 300 ? p.CommandLine[..300] : p.CommandLine }),
                Accounts = accounts,
                ClaudeCodeScript = ClaudeCodeCommand.PowerShellScript(work, paths, null),
            }, new JsonSerializerOptions { WriteIndented = true }));
            Log(ok ? "PASS" : "FAIL");
            return ok ? 0 : 1;
        }
        catch (Exception e)
        {
            Log("ERROR " + e);
            return 3;
        }
    }

    /// <summary>Opens every page of the main window, the palette and the tour, and saves a picture of each.</summary>
    static async Task<bool> RenderPages(AppController controller, string outDir, Action<string> log)
    {
        var ok = true;
        Theme.Apply(AppTheme.Light);
        if (Theme.FontProblems() is { Count: > 0 } problems) { ok = false; log("Fonts: " + string.Join("; ", problems)); }
        var window = new MainWindow(controller) { Width = 1120, Height = 740 };
        window.Show();
        foreach (var key in MainWindow.PageKeys.Append("account:" + controller.Library.Profiles.Last().Id))
        {
            try
            {
                window.ShowPage(key);
                await Task.Delay(400);
                Preview.Save(window, Path.Combine(outDir, $"page-{key.Split(':')[0]}.png"));
                if (key is "overview" or "settings") await ScreenOf(window, Path.Combine(outDir, $"screen-{key}.png"));
                log($"Page {key}: ok");
            }
            catch (Exception e) { ok = false; log($"Page {key}: {e}"); }
        }
        // The same pages in dark mode.
        Theme.Apply(AppTheme.Dark);
        foreach (var key in new[] { "overview", "sessions", "integrations", "settings" })
        {
            try
            {
                window.ShowPage(key);
                await Task.Delay(400);
                Preview.Save(window, Path.Combine(outDir, $"page-{key}-dark.png"));
                if (key == "overview") await ScreenOf(window, Path.Combine(outDir, "screen-overview-dark.png"));
                log($"Page {key} dark: ok");
            }
            catch (Exception e) { ok = false; log($"Page {key} dark: {e}"); }
        }
        Theme.Apply(AppTheme.Light);
        window.Close();
        foreach (var (name, make) in new (string, Func<System.Windows.Window>)[]
        {
            ("palette", () => new CommandPalette(controller, _ => { })),
            ("tour", () => new TourWindow(controller)),
            ("add", () => new AddAccountDialog(controller)),
            ("single", () => new SingleWindow(controller)),
        })
        {
            try
            {
                var w = make();
                w.Show();
                await Task.Delay(400);
                Preview.Save(w, Path.Combine(outDir, $"window-{name}.png"));
                await ScreenOf(w, Path.Combine(outDir, $"screen-{name}.png"));
                w.Close();
                log($"Window {name}: ok");
            }
            catch (Exception e) { ok = false; log($"Window {name}: {e}"); }
        }
        return ok;
    }

    static List<IntPtr> WindowsOf(AppController controller, Profile profile) =>
        controller.Running.Where(r => r.ProfileId == profile.Id).SelectMany(r => Native.TopLevelWindows(r.Pid)).ToList();

    static async Task WaitFor(Func<bool> condition, TimeSpan timeout)
    {
        var end = DateTime.Now + timeout;
        while (!condition() && DateTime.Now < end) await Task.Delay(1000);
    }

    /// <summary>The window as it really looks on the screen, with its frame, its title bar buttons and its text at the screen's own scale.</summary>
    static async Task ScreenOf(System.Windows.Window window, string file)
    {
        window.Topmost = true;
        window.Left = window.Top = 0;
        window.Activate();
        await Task.Delay(500);
        var screen = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
        var from = window.PointToScreen(new System.Windows.Point(0, 0));
        var to = window.PointToScreen(new System.Windows.Point(window.ActualWidth, window.ActualHeight));
        var area = System.Drawing.Rectangle.Intersect(screen, System.Drawing.Rectangle.FromLTRB((int)from.X - 8, (int)from.Y - 8, (int)to.X + 8, (int)to.Y + 8));
        using var bitmap = new System.Drawing.Bitmap(area.Width, area.Height);
        using (var g = System.Drawing.Graphics.FromImage(bitmap)) g.CopyFromScreen(area.Location, System.Drawing.Point.Empty, area.Size);
        bitmap.Save(file, System.Drawing.Imaging.ImageFormat.Png);
        window.Topmost = false;
    }

    static void Screenshot(string outDir)
    {
        var bounds = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
        using var bitmap = new System.Drawing.Bitmap(bounds.Width, bounds.Height);
        using (var g = System.Drawing.Graphics.FromImage(bitmap)) g.CopyFromScreen(bounds.Location, System.Drawing.Point.Empty, bounds.Size);
        bitmap.Save(Path.Combine(outDir, "screen.png"), System.Drawing.Imaging.ImageFormat.Png);
        var bar = new System.Drawing.Rectangle(0, Math.Max(0, bounds.Height - 64), bounds.Width, Math.Min(64, bounds.Height));
        using var taskbar = bitmap.Clone(bar, bitmap.PixelFormat);
        taskbar.Save(Path.Combine(outDir, "taskbar.png"), System.Drawing.Imaging.ImageFormat.Png);
    }
}
