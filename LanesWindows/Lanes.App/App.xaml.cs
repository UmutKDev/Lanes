using System.Diagnostics;
using System.IO.Pipes;
using System.Windows;
using Lanes.App.Platform;
using Lanes.Core;

namespace Lanes.App;

public partial class App : Application
{
    const string MutexName = "UmutKDev.Lanes.Instance";
    /// <summary>Pipes are shared by everyone who is signed in to this computer, so the name carries the session.</summary>
    static readonly string PipeName = "UmutKDev.Lanes.Pipe." + Process.GetCurrentProcess().SessionId;
    const string QuitMessage = "quit";

    Mutex? mutex;
    AppController? controller;
    TrayIcon? tray;
    MainWindow? window;
    Hotkeys? hotkeys;
    WindowWatcher? foreground;
    CommandPalette? palette;
    SingleWindow? single;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Claude Code's hook: drop the event and leave at once, before anything else.
        if (ClaudeCodeHooks.ParseHookArguments(e.Args) is { } hook)
        {
            Shutdown(RunHook(hook.Id, hook.Kind));
            return;
        }

        // The uninstaller: give claude:// back to Claude and remove what Lanes registered.
        if (e.Args.Contains("--uninstall-cleanup"))
        {
            QuitRunning();
            Uninstall.Cleanup(ProfilePaths.Standard());
            Shutdown(0);
            return;
        }

        Theme.LoadFonts();
        if (e.Args.Contains("--preview"))
        {
            _ = Preview.Run(e.Args).ContinueWith(t => Dispatcher.Invoke(() => Shutdown(t.Result)));
            return;
        }

        var args = LanesArguments.Parse(e.Args);
        Native.SetCurrentProcessExplicitAppUserModelID("UmutKDev.Lanes");

        if (args.SelfTestDirectory != null)
        {
            _ = SelfTest.Run(args.SelfTestDirectory).ContinueWith(t => Dispatcher.Invoke(() => Shutdown(t.Result)));
            return;
        }

        if (args.Link != null) args = args with { Source = ParentProcessName() };
        // The installer of an update stopped halfway and started the old Lanes again.
        var updateFailed = e.Args.Contains(Updater.FailedSwitch);
        if (updateFailed) args = args with { Page = "settings:updates" };

        mutex = new Mutex(true, MutexName, out var first);
        if (!first)
        {
            SendToRunning(args.ToMessage());
            Shutdown();
            return;
        }

        controller = new AppController(ProfilePaths.Standard());
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += (_, ev) =>
        {
            // Light or dark, transparency and contrast themes all arrive here, some of them twice.
            if (ev.Category is Microsoft.Win32.UserPreferenceCategory.General or Microsoft.Win32.UserPreferenceCategory.Accessibility or Microsoft.Win32.UserPreferenceCategory.Color)
                Dispatcher.BeginInvoke(() => { if (controller != null) Theme.SystemChanged(controller.Settings.Theme); });
        };
        Microsoft.Win32.SystemEvents.SessionSwitch += (_, ev) => Dispatcher.BeginInvoke(() => SessionSwitched(ev.Reason));
        controller.Notify += (title, body, clicked) => tray?.ShowNotification(title, body, clicked);
        controller.ShowPage += ShowWindow;
        controller.ShowPalette += ShowPalette;
        controller.Changed += ApplyShortcutsIfChanged;
        controller.Start();
        Theme.Apply(controller.Settings.Theme);
        Theme.LoadTextMenu();
        tray = new TrayIcon(controller, () => ShowWindow(null), Quit);
        hotkeys = new Hotkeys(controller.Fire);
        ApplyShortcutsIfChanged();
        ShortcutBox.RecordingChanged += PauseShortcuts;
        foreground = new WindowWatcher(Native.EVENT_SYSTEM_FOREGROUND, Native.EVENT_SYSTEM_FOREGROUND, (_, hwnd) => controller.ForegroundChanged(hwnd));
        _ = ListenAsync();
        if (controller.Settings.SingleWindow && !args.StartHidden) ShowSingleWindow();

        if (args.OpenProfileId != null || args.Link != null || args.LanesAddress != null) Handle(args);
        else if (!controller.Settings.FinishedTour && !updateFailed) ShowTour();
        else if (!args.StartHidden && (updateFailed || !controller.Settings.SingleWindow)) ShowWindow(args.Page);
        if (updateFailed) _ = Updater.ReportFailure(controller);
        _ = Updater.CheckInBackground(controller, (title, body) => tray.ShowNotification(title, body, () => ShowWindow("settings:updates")));
        DispatcherUnhandledException += Survive;
    }

    void SessionSwitched(Microsoft.Win32.SessionSwitchReason reason)
    {
        switch (reason)
        {
            case Microsoft.Win32.SessionSwitchReason.SessionLock or Microsoft.Win32.SessionSwitchReason.ConsoleDisconnect or Microsoft.Win32.SessionSwitchReason.RemoteDisconnect:
                controller?.ScreenLocked(true);
                break;
            case Microsoft.Win32.SessionSwitchReason.SessionUnlock or Microsoft.Win32.SessionSwitchReason.ConsoleConnect or Microsoft.Win32.SessionSwitchReason.RemoteConnect:
                controller?.ScreenLocked(false);
                break;
        }
    }

    readonly Queue<DateTime> faults = new();

    /// <summary>
    /// An error nobody expected must not take the notification area icon, the shortcuts and the
    /// link routing with it. One that comes back again and again still ends Lanes.
    /// </summary>
    void Survive(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
    {
        Trace.WriteLine(e.Exception);
        var now = DateTime.Now;
        while (faults.TryPeek(out var old) && now - old > TimeSpan.FromSeconds(10)) faults.Dequeue();
        faults.Enqueue(now);
        if (faults.Count > 20) return;
        e.Handled = true;
        if (faults.Count == 1)
            tray?.ShowNotification(L.S("Beklenmedik bir sorun oldu", "Something unexpected went wrong"),
                L.S($"Lanes çalışmaya devam ediyor. Ayrıntı: {e.Exception.Message}", $"Lanes keeps running. Details: {e.Exception.Message}"));
    }

    static int RunHook(string id, ClaudeCodeHooks.Kind kind)
    {
        // Claude Code sends JSON on stdin; it is thrown away unread.
        var drain = Task.Run(() => { try { Console.OpenStandardInput().CopyTo(Stream.Null); } catch (IOException) { } });
        drain.Wait(TimeSpan.FromSeconds(1));
        var paths = ProfilePaths.Standard();
        var e = new ClaudeCodeHooks.Event(id, kind,
            Environment.GetEnvironmentVariable("WT_SESSION"),
            Environment.GetEnvironmentVariable("TERM_PROGRAM"),
            Environment.GetEnvironmentVariable("CLAUDE_PROJECT_DIR") ?? Environment.CurrentDirectory);
        ClaudeCodeHooks.WriteEvent(ClaudeCodeHooks.EventsFolder(paths), e, DateTimeOffset.Now, Environment.ProcessId);
        return 0;
    }

    /// <summary>The program that asked Windows to open the link (a browser, Slack…), for link rules.</summary>
    static string? ParentProcessName()
    {
        try
        {
            using var searcher = new System.Management.ManagementObjectSearcher($"SELECT ParentProcessId FROM Win32_Process WHERE ProcessId = {Environment.ProcessId}");
            foreach (var item in searcher.Get())
            {
                using (item)
                {
                    if (item["ParentProcessId"] is uint parent)
                    {
                        using var p = Process.GetProcessById((int)parent);
                        var name = p.ProcessName + ".exe";
                        return name.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase) ? null : name;
                    }
                }
            }
        }
        catch (Exception) { }
        return null;
    }

    string shortcutsApplied = "";

    void ApplyShortcutsIfChanged()
    {
        if (controller == null || hotkeys == null) return;
        var key = System.Text.Json.JsonSerializer.Serialize(controller.Settings.Shortcuts, Json.Options);
        if (key == shortcutsApplied) return;
        shortcutsApplied = key;
        var failed = hotkeys.Apply(controller.Settings.Shortcuts);
        controller.SetHotkeyConflicts(failed);
    }

    /// <summary>Asks Windows again for the shortcuts another program held.</summary>
    public void RetryShortcuts()
    {
        shortcutsApplied = "";
        ApplyShortcutsIfChanged();
    }

    /// <summary>While a new shortcut is recorded Windows must not act on the old ones, so that every key reaches the field.</summary>
    void PauseShortcuts(bool pause)
    {
        if (pause) hotkeys?.Apply(new ShortcutBindings()); else RetryShortcuts();
    }

    void Handle(LanesArguments args)
    {
        if (args.Link != null) controller!.ReceiveLink(args.Link, args.Source);
        else if (args.LanesAddress != null) controller!.HandleLanesUrl(args.LanesAddress);
        else if (args.OpenProfileId != null && controller!.Library.Find(args.OpenProfileId) is { } profile) controller.Open(profile);
        else ShowWindow(args.Page);
    }

    void ShowWindow(string? page)
    {
        if (controller!.Settings.SingleWindow && page == null)
        {
            ShowSingleWindow();
            return;
        }
        window ??= new MainWindow(controller!);
        window.Closed -= WindowClosed;
        window.Closed += WindowClosed;
        window.Show();
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
        if (page != null) window.ShowPage(page);
    }

    void WindowClosed(object? sender, EventArgs e) => window = null;

    public void ShowSingleWindow()
    {
        if (single == null)
        {
            single = new SingleWindow(controller!);
            single.Closed += (_, _) => single = null;
        }
        single.Show();
        if (single.WindowState == WindowState.Minimized) single.WindowState = WindowState.Normal;
        single.Activate();
    }

    void ShowPalette()
    {
        palette?.Close();
        palette = new CommandPalette(controller!, page => ShowWindow(page));
        palette.Closed += (_, _) => palette = null;
        palette.Show();
        palette.Activate();
    }

    /// <param name="over">The window it was opened from. Without one, Lanes' window follows when the tour ends.</param>
    public void ShowTour(Window? over = null)
    {
        if (Windows.OfType<TourWindow>().FirstOrDefault() is { } open) { open.Activate(); return; }
        var tour = new TourWindow(controller!) { Owner = over };
        if (over == null) tour.Closed += (_, _) => ShowWindow(null);
        tour.Show();
    }

    /// <summary>Shows the main window and asks for a new account, for the end of the tour.</summary>
    public void AddAccount()
    {
        ShowWindow("overview");
        Dispatcher.BeginInvoke(window!.AddAccount);
    }

    void Quit()
    {
        controller?.Shutdown();
        tray?.Dispose();
        Shutdown();
    }

    /// <summary>
    /// Before an uninstall: a Lanes that kept running would take claude:// links back at once, and
    /// its file couldn't be deleted.
    /// </summary>
    static void QuitRunning()
    {
        static bool IsLanes(Process p)
        {
            try { return p.Id != Environment.ProcessId && string.Equals(p.MainModule?.FileName, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase); }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { return false; }
        }
        var running = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Environment.ProcessPath!)).Where(IsLanes).ToList();
        if (running.Count == 0) return;
        SendToRunning(QuitMessage);
        foreach (var p in running)
        {
            try { if (!p.WaitForExit(TimeSpan.FromSeconds(10))) p.Kill(); }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
        }
    }

    static void SendToRunning(string message)
    {
        try
        {
            // Lets the running Lanes bring a Claude window forward for us.
            Native.AllowSetForegroundWindow(Native.ASFW_ANY);
            // To a Lanes started as administrator the pipe looks like someone else's. The server only takes this user's programs either way.
            using var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.Out, Environment.IsPrivilegedProcess ? PipeOptions.None : PipeOptions.CurrentUserOnly);
            pipe.Connect(2000);
            using var writer = new StreamWriter(pipe);
            writer.WriteLine(message);
        }
        catch (Exception) { /* the running Lanes is busy quitting */ }
    }

    async Task ListenAsync()
    {
        while (true)
        {
            try
            {
                await using var pipe = new NamedPipeServerStream(PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync();
                using var reader = new StreamReader(pipe);
                var line = await reader.ReadLineAsync();
                if (line == QuitMessage) { Quit(); return; }
                // Not waited for: what the message opens may be a dialog, and the next message comes meanwhile.
                if (line != null) _ = Dispatcher.BeginInvoke(() => Handle(LanesArguments.FromMessage(line)));
            }
            catch (Exception e)
            {
                Trace.WriteLine("Message: " + e.Message);
                await Task.Delay(500);
            }
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        controller?.Shutdown();
        hotkeys?.Dispose();
        foreground?.Dispose();
        tray?.Dispose();
        mutex?.Dispose();
        base.OnExit(e);
    }
}
