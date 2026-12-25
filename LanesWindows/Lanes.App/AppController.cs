using System.Diagnostics;
using System.Windows.Threading;
using Lanes.App.Platform;
using Lanes.Core;

namespace Lanes.App;

/// <summary>
/// Lanes' state: the account list, which accounts are running, and the
/// actions on them. Every two seconds it looks for Claude windows, gives each
/// its account's taskbar identity, keeps the claude:// handler, reads Claude
/// Code's events and keeps the time logs.
/// </summary>
sealed partial class AppController
{
    public ProfilePaths Paths { get; }
    public ProfileStore Store { get; }
    public ProfileLibrary Library { get; private set; } = new();
    public LanesSettings Settings { get; private set; } = new();
    public ClaudeInstallation Installation { get; private set; } = new ClaudeInstallation.Missing();
    public IReadOnlyList<RunningInstance> Running { get; private set; } = [];
    public string? LoadError { get; private set; }
    public FrontTimeLog FrontTime { get; private set; } = new();
    public ProjectTimeLog ProjectTime { get; private set; } = new();
    public LinkLog LinkLog { get; private set; } = new();
    public SessionMoveLog Moves { get; private set; } = new();
    public List<string> HotkeyConflicts { get; private set; } = [];

    /// <summary>Raised whenever the account list, running state or settings change.</summary>
    public event Action? Changed;
    /// <summary>Raised to show a notification: title, body, and what clicking it does.</summary>
    public event Action<string, string, Action?>? Notify;
    /// <summary>Raised when a shortcut or address asks for a Lanes window or page.</summary>
    public event Action<string?>? ShowPage;
    public event Action? ShowPalette;

    /// <summary>Set by <see cref="Preview"/>: pretend accounts instead of this computer's processes and folders.</summary>
    public Preview.DemoState? Demo { get; init; }

    public bool FolderExists(string path) => Demo?.Folders.Contains(path) ?? Directory.Exists(path);

    readonly TaskbarStamp stamp = new();
    readonly DispatcherTimer timer;
    readonly bool sideEffects;
    public string LanesExecutable { get; } = Environment.ProcessPath!;

    public AppController(ProfilePaths paths, bool sideEffects = true)
    {
        Paths = paths;
        this.sideEffects = sideEffects;
        Store = new ProfileStore(paths.ProfilesFile);
        timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        timer.Tick += (_, _) => Tick();
    }

    string DataFile(string name) => WindowsPath.Join(Paths.Root, name);

    public void Start()
    {
        Settings = LanesSettings.Load(Paths);
        ApplyLanguage();
        Load();
        FrontTime = Json.LoadOrNew<FrontTimeLog>(DataFile("front-time.json"));
        ProjectTime = Json.LoadOrNew<ProjectTimeLog>(DataFile("project-time.json"));
        LinkLog = LinkLog.Load(DataFile("link-log.json"), DateTimeOffset.Now);
        Moves = Json.LoadOrNew<SessionMoveLog>(DataFile("session-moves.json"));
        Installation = Demo != null ? new ClaudeInstallation.Standard(@"C:\Users\demo\AppData\Local\AnthropicClaude\claude.exe") : ClaudeProcesses.DetectInstallation();
        Directory.CreateDirectory(ClaudeCodeHooks.EventsFolder(Paths));
        if (sideEffects)
        {
            try { ProtocolRegistry.EnsureLanesScheme(LanesExecutable); } catch (Exception e) { Trace.WriteLine(e.Message); }
            ApplyIntegrations();
        }
        Refresh();
        if (Demo == null) timer.Start();
    }

    public void ApplyLanguage()
    {
        var turkish = Settings.UsesTurkish(System.Globalization.CultureInfo.CurrentUICulture.Name);
        L.Turkish = turkish;
        CoreText.Turkish = turkish;
    }

    void Load()
    {
        try
        {
            Library = Store.Load();
        }
        catch (Exception e) when (e is System.Text.Json.JsonException or ProfileStoreException)
        {
            LoadError = e.Message;
            Library = new ProfileLibrary();
        }
        if (Library.EnsureDefaultProfile(L.T("MainAccount"))) Save();
    }

    public void Save()
    {
        Store.Save(Library);
        if (sideEffects) ApplyIntegrations();
        Changed?.Invoke();
    }

    public void SaveSettings()
    {
        Settings.Save(Paths);
        ApplyLanguage();
        if (sideEffects) ApplyIntegrations();
        Changed?.Invoke();
    }

    public void RecheckInstallation()
    {
        Installation = ClaudeProcesses.DetectInstallation();
        Changed?.Invoke();
    }

    public bool IsRunning(Profile profile) => Running.Any(r => r.ProfileId == profile.Id);

    public Profile? ProfileOfProcess(int pid) =>
        Running.FirstOrDefault(r => r.Pid == pid) is { } r ? Library.Find(r.ProfileId) : null;

    public IEnumerable<IntPtr> WindowsOf(Profile profile) =>
        Demo != null ? [] : Running.Where(r => r.ProfileId == profile.Id).SelectMany(r => Native.TopLevelWindows(r.Pid));

    void Tick()
    {
        Refresh();
        if (!sideEffects) return;
        KeepClaudeLinks();
        ReadHookEvents();
        WatchLimits();
        OpenDueScenes();
        RecordProjectTime();
    }

    /// <summary>Looks for running Claude copies and stamps their windows.</summary>
    public void Refresh()
    {
        if (Demo != null)
        {
            Running = Demo.Running;
            frontNow = Demo.FrontProfileId;
            frontSince = Demo.FrontSince;
            Changed?.Invoke();
            return;
        }
        var running = ClaudeInstances.Match(ClaudeProcesses.List(), Library, Paths);
        foreach (var instance in running)
        {
            if (Library.Find(instance.ProfileId) is not { } profile) continue;
            var identity = TaskbarIdentity.For(profile, LanesExecutable, IconFactory.Ensure(profile, Paths));
            foreach (var hwnd in Native.TopLevelWindows(instance.Pid))
            {
                try
                {
                    stamp.Apply(hwnd, identity);
                    if (profile.HidesFromTaskbar || SingleWindowHidden(profile)) Native.SetTaskbarButton(hwnd, false);
                }
                catch (Exception e) { Trace.WriteLine($"Taskbar stamp failed for {instance.Pid}: {e.Message}"); }
            }
        }
        var changed = !running.SequenceEqual(Running);
        Running = running;
        if (changed) Changed?.Invoke();
    }

    /// <summary>Brings the account's Claude forward, or starts it. An account that rests opens its stand-in.</summary>
    public void Open(Profile profile, string? link = null)
    {
        if (Installation is not ClaudeInstallation.Standard standard)
        {
            RecheckInstallation();
            if (Installation is not ClaudeInstallation.Standard again) return;
            standard = again;
        }
        var instance = Running.FirstOrDefault(r => r.ProfileId == profile.Id);
        if (instance != null && link == null)
        {
            var window = Native.TopLevelWindows(instance.Pid).FirstOrDefault();
            if (window != IntPtr.Zero)
            {
                Native.BringForward(window);
                NoteFront(profile);
                return;
            }
            // Closed to the notification area: starting it again with the
            // same folder makes the running copy show its window.
        }
        Native.AllowSetForegroundWindow(Native.ASFW_ANY);
        var plan = LaunchPlanner.Plan(profile, standard.LauncherPath, Paths);
        if (link != null) plan = plan with { Arguments = [.. plan.Arguments, link] };
        ClaudeProcesses.Start(plan);
        NoteFront(profile);
        // The window shows up a moment later; stamp it soon instead of waiting a full tick.
        var soon = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        var tries = 0;
        soon.Tick += (_, _) => { Refresh(); if (++tries >= 10) soon.Stop(); };
        soon.Start();
    }

    public void Quit(Profile profile)
    {
        foreach (var instance in Running.Where(r => r.ProfileId == profile.Id))
        {
            try { using var p = Process.GetProcessById(instance.Pid); p.Kill(entireProcessTree: true); }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
        }
        Refresh();
    }

    public void Add(Profile profile)
    {
        Library.Add(profile);
        Save();
    }

    public void Update(Profile profile)
    {
        var showsAgain = Library.Find(profile.Id) is { HidesFromTaskbar: true } && !profile.HidesFromTaskbar;
        Library.Update(profile);
        if (showsAgain && Demo == null)
            foreach (var hwnd in WindowsOf(profile)) Native.SetTaskbarButton(hwnd, true);
        Save();
        Refresh();
    }

    /// <summary>Changes one account: the change is made on a copy, then saved.</summary>
    public void Edit(string id, Action<Profile> change)
    {
        if (Library.Find(id) is not { } current) return;
        var copy = current.Clone();
        change(copy);
        Update(copy);
    }

    public void SetArchived(Profile profile, bool archived)
    {
        if (!profile.IsDefault) Edit(profile.Id, p => p.IsArchived = archived);
    }

    /// <summary>Removes the account and moves its folders to the Recycle Bin.</summary>
    public void Delete(Profile profile)
    {
        if (profile.IsDefault || IsRunning(profile)) return;
        Library.Remove(profile.Id);
        Settings.LinkRules.Prune(Library.Profiles.Select(p => p.Id).ToHashSet());
        Settings.Shortcuts.Prune(Library.Profiles.Select(p => p.Id).ToHashSet(), Library.Scenes.Select(s => s.Id).ToHashSet());
        Settings.Save(Paths);
        Save();
        foreach (var dir in new[] { Paths.DesktopDataDirectory(profile), Paths.ProfileDirectory(profile.Id) }.OfType<string>())
        {
            if (!Directory.Exists(dir)) continue;
            try
            {
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(dir,
                    Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                    Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
            }
            catch (Exception e) { Trace.WriteLine($"Could not recycle {dir}: {e.Message}"); }
        }
    }

    /// <summary>Moves the account past its neighbour in the list the user sees, which has no archived accounts.</summary>
    public void Move(Profile profile, int delta)
    {
        var active = Library.ActiveProfiles.ToList();
        var to = active.FindIndex(p => p.Id == profile.Id) + delta;
        if (to < 0 || to >= active.Count) return;
        Library.Move(profile.Id, Library.Profiles.IndexOf(active[to]));
        Save();
    }

    public void ShowFolder(Profile profile) => OpenInExplorer(Paths.EffectiveDesktopDataDirectory(profile));

    public static void OpenInExplorer(string dir)
    {
        Directory.CreateDirectory(dir);
        Process.Start(new ProcessStartInfo("explorer.exe", CommandLine.Quote(dir)) { UseShellExecute = true })?.Dispose();
    }

    public static void OpenUrl(string url) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();

    // MARK: Claude Code

    /// <summary>
    /// Opens Claude Code with the account, in a folder it may use, with
    /// Lanes' hooks. A resting account's stand-in takes over, and Lanes says
    /// so; a session that lives in this account's folder must stay with it.
    /// </summary>
    public bool OpenClaudeCode(Profile profile, string? folder = null, IReadOnlyList<string>? arguments = null, bool allowStandIn = true)
    {
        var effective = allowStandIn ? LimitWatch.Effective(profile, Library, DateTimeOffset.Now) : profile;
        if (effective.Id != profile.Id)
            Notify?.Invoke(L.S($"{profile.Name} dinleniyor", $"{profile.Name} is resting"),
                L.S($"Claude Code {effective.Name} hesabıyla açıldı.", $"Claude Code opened with {effective.Name}."), null);
        folder ??= effective.DefaultProjectFolder;
        if (folder != null && !effective.AllowsFolder(folder))
        {
            Notify?.Invoke(effective.Name, L.S("Bu hesap o klasörde Claude Code açamaz. İzinli klasörleri hesap ayarlarında değiştirebilirsin.",
                "This account can't open Claude Code in that folder. Change its allowed folders in the account settings."), null);
            return false;
        }
        var args = new List<string>(arguments ?? []);
        if (HookSettingsFile(effective) is { } settings) args.InsertRange(0, ["--settings", settings]);
        Terminal.OpenClaudeCode(effective, Paths, folder, args);
        if (folder != null) { Settings.RecentFolders.Use(folder); Settings.Save(Paths); }
        return true;
    }

    string? HookSettingsFile(Profile profile)
    {
        var kinds = new HashSet<ClaudeCodeHooks.Kind>();
        if (Settings.DoneNotifications) kinds.Add(ClaudeCodeHooks.Kind.Done);
        if (Settings.WaitingNotifications) kinds.Add(ClaudeCodeHooks.Kind.Waiting);
        if (kinds.Count == 0) return null;
        var file = ClaudeCodeHooks.SettingsFile(Paths, profile.Id);
        try
        {
            var text = ClaudeCodeHooks.Settings(LanesExecutable, profile.Id, kinds);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            if (!File.Exists(file) || File.ReadAllText(file) != text) File.WriteAllText(file, text);
            return file;
        }
        catch (IOException) { return null; }
    }

    void ReadHookEvents()
    {
        foreach (var e in ClaudeCodeHooks.TakeEvents(ClaudeCodeHooks.EventsFolder(Paths)))
        {
            if (Library.Find(e.ProfileId) is not { } profile) continue;
            if (e.Kind == ClaudeCodeHooks.Kind.Done && !Settings.DoneNotifications) continue;
            if (e.Kind == ClaudeCodeHooks.Kind.Waiting && !Settings.WaitingNotifications) continue;
            if (!Settings.NotifyWhenTerminalInFront && TerminalInFront()) continue;
            var project = e.ProjectPath != null ? WindowsPath.FileName(e.ProjectPath) : null;
            var body = e.Kind == ClaudeCodeHooks.Kind.Done
                ? L.S("Claude Code yanıtını bitirdi", "Claude Code finished its reply")
                : L.S("Claude Code onayını bekliyor", "Claude Code is waiting for your approval");
            Notify?.Invoke(profile.Name + (project != null ? " · " + project : ""), body, null);
        }
    }

    static readonly HashSet<string> TerminalProcesses = new(StringComparer.OrdinalIgnoreCase)
    { "WindowsTerminal", "OpenConsole", "conhost", "pwsh", "powershell", "cmd", "Code", "wezterm-gui", "alacritty", "mintty" };

    static bool TerminalInFront()
    {
        try
        {
            using var p = Process.GetProcessById(Native.ProcessOf(Native.GetForegroundWindow()));
            return TerminalProcesses.Contains(p.ProcessName);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return false; }
    }

    // MARK: Integrations

    /// <summary>Whether the small program the browser extension talks to came with this install.</summary>
    public bool HasBrowserHelper => Demo != null ? !Demo.LacksHelper : BrowserRegistration.HostAvailable;

    /// <summary>The browsers on this computer that can use the Lanes extension, and whether they know the helper.</summary>
    public List<(BrowserHost.Browser Browser, BrowserRegistration.State State)> Browsers() => Demo?.Browsers
        ?? BrowserHost.Browsers.Where(BrowserRegistration.IsInstalled).Select(b => (b, BrowserRegistration.StateOf(b, Paths))).ToList();

    void ApplyIntegrations()
    {
        try
        {
            if (Settings.BrowserHostEnabled && BrowserRegistration.HostAvailable)
            {
                BrowserRegistration.Install(Paths);
                BrowserRegistration.WriteAccounts(Paths, BrowserHost.AccountList(Library.Profiles, Identities(), DateTimeOffset.Now));
            }
            else if (!Settings.BrowserHostEnabled) BrowserRegistration.Uninstall(Paths);
        }
        catch (Exception e) { Trace.WriteLine("Browser host: " + e.Message); }
        try { StartupEntry.Set(Settings.StartsWithWindows); } catch (Exception e) { Trace.WriteLine(e.Message); }
        if (!Settings.LinkRoutingEnabled)
        {
            try { ProtocolRegistry.ReturnClaudeLinks(Settings.ClaudeLinkCommand, (Installation as ClaudeInstallation.Standard)?.LauncherPath); }
            catch (Exception e) { Trace.WriteLine(e.Message); }
        }
        KeepClaudeLinks();
    }

    /// <summary>The e-mail and account number each account is signed in with, as far as Lanes can tell from Claude Code.</summary>
    public Dictionary<string, (string? Email, string? AccountUuid)> Identities()
    {
        var result = new Dictionary<string, (string?, string?)>();
        foreach (var p in Library.Profiles)
        {
            var cc = ClaudeCodeAccount.Read(Paths.ClaudeCodeAccountFile(p));
            var desktop = DesktopAccount.ReadAccountUuid(Paths.DesktopConfigFile(p));
            result[p.Id] = (cc?.Email ?? p.Email, desktop ?? cc?.AccountUuid);
        }
        return result;
    }

    // MARK: Shortcuts

    public void Fire(string target)
    {
        switch (target)
        {
            case ShortcutTarget.Panel: ShowPage?.Invoke(null); break;
            case ShortcutTarget.Palette: ShowPalette?.Invoke(); break;
            case ShortcutTarget.NextAccount or ShortcutTarget.PreviousAccount:
                var open = Running.Select(r => r.ProfileId).ToHashSet();
                var next = AccountCycle.Target(lastFrontId, open, Library.Profiles.Select(p => p.Id).ToList(), target == ShortcutTarget.NextAccount);
                if (next != null && Library.Find(next) is { } p) Open(p);
                break;
            default:
                if (target.StartsWith("profile:", StringComparison.Ordinal) && Library.Find(target[8..]) is { } profile) Open(profile);
                else if (target.StartsWith("scene:", StringComparison.Ordinal) && Library.FindScene(target[6..]) is { } scene) OpenScene(scene);
                break;
        }
    }

    // MARK: Lanes addresses

    public void HandleLanesUrl(string url)
    {
        switch (LanesUrl.Parse(url))
        {
            case { Action: "open", Account: { } account }:
                var profile = Library.ActiveProfiles.FirstOrDefault(p => p.Id == account)
                    ?? Library.ActiveProfiles.FirstOrDefault(p => string.Equals(p.Name, account, StringComparison.CurrentCultureIgnoreCase))
                    ?? Library.ActiveProfiles.FirstOrDefault(p => string.Equals(p.Email, account, StringComparison.OrdinalIgnoreCase));
                if (profile != null) Open(profile); else ShowPage?.Invoke(null);
                break;
            case { Action: "show", Page: var page }:
                ShowPage?.Invoke(page);
                break;
            default:
                ShowPage?.Invoke(null);
                break;
        }
    }
}
