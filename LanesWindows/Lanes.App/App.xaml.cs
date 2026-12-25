using System.Diagnostics;
using System.IO.Pipes;
using System.Windows;
using Lanes.App.Platform;
using Lanes.Core;

namespace Lanes.App;

public partial class App : Application
{
    const string MutexName = "UmutKDev.Lanes.Instance";
    const string PipeName = "UmutKDev.Lanes.Pipe";

    Mutex? mutex;
    AppController? controller;
    TrayIcon? tray;
    MainWindow? window;
    Hotkeys? hotkeys;
    ForegroundWatcher? foreground;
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
                Dispatcher.BeginInvoke(() => { if (controller != null) Theme.Apply(controller.Settings.Theme); });
        };
        controller.Notify += (title, body, _) => tray?.ShowNotification(title, body);
        controller.ShowPage += ShowWindow;
        controller.ShowPalette += ShowPalette;
        controller.Changed += ApplyShortcutsIfChanged;
        controller.Start();
        Theme.Apply(controller.Settings.Theme);
        Theme.LoadTextMenu();
        tray = new TrayIcon(controller, () => ShowWindow(null), Quit);
        hotkeys = new Hotkeys(controller.Fire);
        ApplyShortcutsIfChanged();
        foreground = new ForegroundWatcher(controller.ForegroundChanged);
        _ = ListenAsync();
        if (controller.Settings.SingleWindow) ShowSingleWindow();

        if (args.OpenProfileId != null || args.Link != null || args.LanesAddress != null) Handle(args);
        else if (!controller.Settings.FinishedTour) ShowTour();
        else if (!args.StartHidden && !controller.Settings.SingleWindow) ShowWindow(args.Page);
        _ = Updater.CheckInBackground(controller, tray);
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

    void ShowTour()
    {
        var tour = new TourWindow(controller!);
        tour.Closed += (_, _) => ShowWindow(null);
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

    static void SendToRunning(string message)
    {
        try
        {
            // Lets the running Lanes bring a Claude window forward for us.
            Native.AllowSetForegroundWindow(Native.ASFW_ANY);
            using var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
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
                if (line != null) await Dispatcher.InvokeAsync(() => Handle(LanesArguments.FromMessage(line)));
            }
            catch (IOException) { await Task.Delay(500); }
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
