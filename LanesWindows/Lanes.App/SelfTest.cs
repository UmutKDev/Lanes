using System.Runtime.InteropServices;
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
        try { ok &= await Keyboard(controller, log); }
        catch (Exception e) { ok = false; log($"Keyboard: {e}"); }
        try { ok &= await Single(controller, outDir, log); }
        catch (Exception e) { ok = false; log($"Single window: {e}"); }
        return ok;
    }

    /// <summary>Types in the main window as a user without a mouse does.</summary>
    static async Task<bool> Keyboard(AppController controller, Action<string> log)
    {
        var ok = true;
        void Check(string what, bool good) { ok &= good; log($"Keyboard, {what}: {(good ? "ok" : "FAILED")}, focus on {System.Windows.Input.Keyboard.FocusedElement?.GetType().Name ?? "nothing"}"); }
        async Task Type(string keys)
        {
            // From another thread: on this one WinForms' own message loop swallows Esc before WPF sees it.
            await Task.Run(() => System.Windows.Forms.SendKeys.SendWait(keys));
            await Task.Delay(400);
        }

        // A window that opens behind another program looks active to itself but gets no keys. A click brings it forward, as a user would.
        var window = new MainWindow(controller) { Width = 1120, Height = 740, Topmost = true, WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = 0, Top = 0 };
        window.Show();
        await Task.Delay(400);
        await Click(window.PointToScreen(new System.Windows.Point(500, 16)));
        Page? Shown() => Preview.Inside<Page>(window).FirstOrDefault();
        Check("the window is in front", InFront(window));

        // The window opens with the first page and without a focused control, so that page comes last.
        foreach (var key in MainWindow.PageKeys.Skip(1).Append(MainWindow.PageKeys[0]))
        {
            window.ShowPage(key);
            await Task.Delay(300);
            Check($"{key} has the focus", Shown()?.IsKeyboardFocusWithin == true);
        }
        window.ShowPage("settings");
        await Task.Delay(300);
        var first = System.Windows.Input.Keyboard.FocusedElement;
        await Type("{TAB}{TAB}{TAB}");
        Check("Tab moves on in the window", window.IsKeyboardFocusWithin && System.Windows.Input.Keyboard.FocusedElement != first);

        // A dialog holds up what opens it, so the keys come from the outside.
        _ = window.Dispatcher.BeginInvoke(window.AddAccount);
        await Task.Delay(800);
        var dialog = window.OwnedWindows.OfType<AddAccountDialog>().FirstOrDefault();
        await Type("Deneme");
        Check("the dialog takes the typed name", dialog?.Result.Name == "Deneme");
        await Type("{ESC}");
        Check("Esc closes the dialog", !window.OwnedWindows.OfType<AddAccountDialog>().Any());
        window.Close();

        // The search opens over another program and has the keyboard at once.
        var claude = controller.Library.Profiles.SelectMany(controller.WindowsOf).First(Native.IsMainWindow);
        Native.BringForward(claude);
        await Task.Delay(400);
        Native.GetWindowRect(claude, out var place);
        await Click(new System.Windows.Point((place.Left + place.Right) / 2, place.Top + 20));
        Check("Claude is in front", Native.GetForegroundWindow() == claude);
        CommandPalette? palette = null;
        using (var hotkeys = new Hotkeys(_ => { palette = new CommandPalette(controller, _ => { }); palette.Show(); palette.Activate(); }))
        {
            var bindings = new ShortcutBindings();
            bindings.Set(ShortcutBindings.Defaults().For(ShortcutTarget.Palette), ShortcutTarget.Palette);
            Check("the shortcut is free", hotkeys.Apply(bindings).Count == 0);
            await Type("^%k");
            await Task.Delay(400);
            Check("the shortcut opens the search in front", palette != null && InFront(palette));
            await Type("privacy");
            Check("the search takes what is typed", System.Windows.Input.Keyboard.FocusedElement is System.Windows.Controls.TextBox { Text: "privacy" });
            await Type("{ESC}");
            Check("Esc closes the search", palette is { IsVisible: false });
        }
        return ok;
    }

    static bool InFront(System.Windows.Window window) => Native.GetForegroundWindow() == new System.Windows.Interop.WindowInteropHelper(window).Handle;

    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern void mouse_event(uint flags, int dx, int dy, uint data, UIntPtr extra);

    static async Task Click(System.Windows.Point at)
    {
        SetCursorPos((int)at.X, (int)at.Y);
        mouse_event(0x0002, 0, 0, 0, UIntPtr.Zero);
        mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero);
        await Task.Delay(600);
    }

    /// <summary>Shows a real Claude in the single window and looks whether it lies over the content area.</summary>
    static async Task<bool> Single(AppController controller, string outDir, Action<string> log)
    {
        var work = controller.Library.Profiles[1];
        var window = new SingleWindow(controller, work.Id) { Left = 0, Top = 0, WindowStartupLocation = System.Windows.WindowStartupLocation.Manual };
        window.Show();
        window.Activate();
        await Task.Delay(TimeSpan.FromSeconds(4));
        await ScreenOf(window, Path.Combine(outDir, "screen-single.png"), onTop: false);
        Native.GetWindowRect(new System.Windows.Interop.WindowInteropHelper(window).Handle, out var lanes);
        var ok = false;
        foreach (var hwnd in controller.WindowsOf(work).Where(Native.IsMainWindow))
        {
            Native.GetWindowRect(hwnd, out var claude);
            log($"Single window: Lanes {lanes.Left},{lanes.Top},{lanes.Right},{lanes.Bottom}, Claude {claude.Left},{claude.Top},{claude.Right},{claude.Bottom}, minimised {Native.IsIconic(hwnd)}");
            // Both have an invisible border of a few pixels.
            ok |= !Native.IsIconic(hwnd) && claude.Left > lanes.Left + 32 && claude.Top > lanes.Top + 16 && claude.Right <= lanes.Right + 12 && claude.Bottom <= lanes.Bottom + 12 && claude.Right > claude.Left + 400;
        }
        window.Close();
        log($"Single window with Claude: {(ok ? "ok" : "FAILED")}");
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
    static async Task ScreenOf(System.Windows.Window window, string file, bool onTop = true)
    {
        window.Topmost = onTop;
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
