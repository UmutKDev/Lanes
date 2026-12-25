using System.Collections.Concurrent;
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
    /// <summary>Why the account list isn't the saved one, as a sentence for the user.</summary>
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

    readonly Dictionary<string, string?> projectPaths = new();
    readonly ConcurrentDictionary<string, List<string>> foldersIn = new();
    readonly Dictionary<char, DateTime> silentDrives = new();
    DateTime projectPathsFrom;

    /// <summary>The folder a Claude Code project folder name stands for. Looked up on the disk at most once a minute.</summary>
    public string? ProjectPath(string folderName)
    {
        if (folderName.Length == 0) return null;
        lock (projectPaths)
        {
            var now = DateTime.Now;
            if (now - projectPathsFrom > TimeSpan.FromMinutes(1))
            {
                projectPaths.Clear();
                foldersIn.Clear();
                projectPathsFrom = now;
            }
            if (projectPaths.TryGetValue(folderName, out var path)) return path;
            // A network drive that doesn't answer is waited for once, not for each of its folders.
            var drive = char.ToUpperInvariant(folderName[0]);
            if (silentDrives.TryGetValue(drive, out var since) && now - since < TimeSpan.FromMinutes(5)) return null;
            var look = Task.Run(() => ClaudeCodeSessionList.ProjectPath(folderName, name => foldersIn.GetOrAdd(name, FoldersIn)));
            if (look.Wait(TimeSpan.FromSeconds(1.5))) return projectPaths[folderName] = look.Result;
            silentDrives[drive] = now;
            // A disk that only had to wake up still answers, and then it counts again.
            look.ContinueWith(late =>
            {
                if (late.Result == null) return;
                lock (projectPaths) { projectPaths[folderName] = late.Result; silentDrives.Remove(drive); }
                ForgetSessions();
            }, TaskContinuationOptions.OnlyOnRanToCompletion);
            return null;
        }
    }

    List<string> FoldersIn(string path)
    {
        if (Demo != null) return Demo.Folders.Where(f => f.Length > path.Length && WindowsPath.Same(WindowsPath.Join(path, WindowsPath.FileName(f)), f)).Select(WindowsPath.FileName).ToList();
        try { return new DirectoryInfo(path).EnumerateDirectories().Select(d => d.Name).ToList(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return []; }
    }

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
        FindClaude();
        LookWhereLinksGo();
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
        for (var tries = 1; ; tries++)
        {
            try { Library = Store.Load(); break; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // A backup or a virus scanner has it for a moment. The list is fine, so nothing may take its place.
                Trace.WriteLine("Account list: " + e.Message);
                if (tries < 5) { Thread.Sleep(150); continue; }
                listHeld = true;
                LoadError = L.S("Başka bir program dosyayı kullanıyor. Lanes yeniden deniyor.", "Another program is using the file. Lanes keeps trying.");
                Library = Store.LoadBackup() ?? new ProfileLibrary();
                Library.EnsureDefaultProfile(L.T("MainAccount"));
                return;
            }
            catch (Exception e) when (e is System.Text.Json.JsonException or ProfileStoreException)
            {
                Trace.WriteLine("Account list: " + e.Message);
                var backup = Store.LoadBackup();
                LoadError = backup != null ? L.S("Lanes eski dosyayı kendi klasöründe sakladı ve son yedeği kullandı.", "Lanes kept the old file in its folder and used its last backup.")
                    : L.S("Lanes eski dosyayı kendi klasöründe sakladı ve boş bir listeyle başladı.", "Lanes kept the old file in its folder and started with an empty list.");
                Library = backup ?? new ProfileLibrary();
                Library.EnsureDefaultProfile(L.T("MainAccount"));
                Save();
                return;
            }
        }
        if (Library.EnsureDefaultProfile(L.T("MainAccount"))) Save();
    }

    /// <summary>The list is there but another program holds it. Nothing is saved over it meanwhile.</summary>
    bool listHeld;

    void ReadHeldList()
    {
        if (!listHeld) return;
        try { Library = Store.Load(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or ProfileStoreException) { return; }
        (listHeld, LoadError) = (false, null);
        if (sideEffects) ApplyIntegrations();
        Changed?.Invoke();
    }

    /// <summary>False when the list couldn't be written. The user has been told then.</summary>
    public bool Save()
    {
        var saved = Write(() =>
        {
            if (listHeld) throw new IOException("The account list hasn't been read yet.");
            Store.Save(Library);
        });
        ForgetSessions();
        if (sideEffects) ApplyIntegrations();
        Changed?.Invoke();
        return saved;
    }

    public void SaveSettings()
    {
        StoreSettings();
        ApplyLanguage();
        if (sideEffects) ApplyIntegrations();
        Changed?.Invoke();
    }

    /// <summary>Writes the settings and nothing else, for what the user doesn't see at once.</summary>
    void StoreSettings() => Write(() => Settings.Save(Paths));

    DateTime toldUnwritable;

    /// <summary>A file that can't be written, because the disk is full or another program holds it, must not end Lanes.</summary>
    bool Write(Action save)
    {
        try { save(); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Trace.WriteLine("Save: " + e.Message);
            if (DateTime.Now - toldUnwritable < TimeSpan.FromMinutes(1)) return false;
            toldUnwritable = DateTime.Now;
            Notify?.Invoke(L.S("Değişiklik kaydedilemedi", "The change wasn't saved"),
                L.S("Diskte yer olduğunu ve Lanes klasörüne yazılabildiğini denetle.", "Check that the disk has room and that Lanes can write to its folder."), null);
            return false;
        }
    }

    public void RecheckInstallation()
    {
        FindClaude();
        Changed?.Invoke();
    }

    /// <summary>Looks where Claude is now. An update of the package moves it, and it can come and go while Lanes runs.</summary>
    /// <returns>Whether it isn't where it was.</returns>
    bool FindClaude()
    {
        var before = Installation;
        Installation = Demo != null ? new ClaudeInstallation.Standard(@"C:\Users\demo\AppData\Local\AnthropicClaude\claude.exe") : ClaudeProcesses.DetectInstallation();
        Paths.ClaudePackageFamily = (Installation as ClaudeInstallation.Standard)?.PackageFamily;
        return Installation != before;
    }

    /// <summary>What the health page asks for: looks for Claude again, and repeats what Lanes registers with Windows and the browsers.</summary>
    public void CheckAgain()
    {
        if (sideEffects) ApplyIntegrations();
        RecheckInstallation();
    }

    DateTime toldMissing;

    /// <summary>Whether Claude can be started. When it can't, Lanes says what is missing, once for a scene with several accounts.</summary>
    /// <param name="first">What didn't happen because of it, as a sentence.</param>
    bool HasClaude(string? first = null)
    {
        if (FindClaude()) Changed?.Invoke();
        if (Installation is ClaudeInstallation.Standard) return true;
        if (first == null && DateTime.Now - toldMissing < TimeSpan.FromSeconds(10)) return false;
        toldMissing = DateTime.Now;
        var what = L.S("Claude'un Windows sürümünü claude.ai/download adresinden kur.", "Install Claude for Windows from claude.ai/download.");
        Notify?.Invoke(L.T("ClaudeMissingTitle"), first == null ? what : first + " " + what, () => ShowPage?.Invoke("overview"));
        return false;
    }

    public bool IsRunning(Profile profile) => Running.Any(r => r.ProfileId == profile.Id);

    public Profile? ProfileOfProcess(int pid) =>
        Running.FirstOrDefault(r => r.Pid == pid) is { } r ? Library.Find(r.ProfileId) : null;

    public IEnumerable<IntPtr> WindowsOf(Profile profile) =>
        Demo != null ? [] : Running.Where(r => r.ProfileId == profile.Id).SelectMany(r => Native.TopLevelWindows(r.Pid));

    void Tick()
    {
        NoticeGap();
        ReadHeldList();
        if (FindClaude()) Changed?.Invoke();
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

    /// <summary>Brings the account's Claude forward, or starts it. Says why when it can't, and returns false.</summary>
    public bool Open(Profile profile, string? link = null)
    {
        if (!HasClaude() || Installation is not ClaudeInstallation.Standard standard) return false;
        var instance = Running.FirstOrDefault(r => r.ProfileId == profile.Id);
        if (instance != null && link == null)
        {
            var window = Native.TopLevelWindows(instance.Pid).FirstOrDefault();
            if (window != IntPtr.Zero)
            {
                Native.BringForward(window);
                NoteFront(profile);
                return true;
            }
            // Closed to the notification area: starting it again with the
            // same folder makes the running copy show its window.
        }
        Native.AllowSetForegroundWindow(Native.ASFW_ANY);
        var plan = LaunchPlanner.Plan(profile, standard.LauncherPath, Paths);
        if (link != null) plan = plan with { Arguments = [.. plan.Arguments, link] };
        try { ClaudeProcesses.Start(plan); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException)
        {
            // Claude was removed, or is just being replaced by an update of its own.
            Trace.WriteLine("Start: " + e.Message);
            RecheckInstallation();
            if (HasClaude())
                Notify?.Invoke(L.S($"{profile.Name} açılamadı", $"{profile.Name} didn't open"), L.S("Claude başlatılamadı. Biraz sonra yeniden dene.", "Claude couldn't be started. Try again in a moment."), null);
            return false;
        }
        NoteFront(profile);
        // The window shows up a moment later; stamp it soon instead of waiting a full tick.
        var soon = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        var tries = 0;
        soon.Tick += (_, _) => { Refresh(); if (++tries >= 10) soon.Stop(); };
        soon.Start();
        return true;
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
        if (profile.IsDefault) return;
        // Nothing opens an archived account, so its keys are free for others.
        if (archived && Settings.Shortcuts.For(ShortcutTarget.Profile(profile.Id)) != null)
        {
            Settings.Shortcuts.Set(null, ShortcutTarget.Profile(profile.Id));
            StoreSettings();
        }
        Edit(profile.Id, p => p.IsArchived = archived);
    }

    /// <summary>Removes the account and moves its folders to the Recycle Bin.</summary>
    public void Delete(Profile profile)
    {
        if (profile.IsDefault || IsRunning(profile)) return;
        var place = Library.Profiles.FindIndex(p => p.Id == profile.Id);
        Library.Remove(profile.Id);
        if (!Save())
        {
            // The list on the disk still has the account, so it keeps its place, its rules and its folders.
            Library.Profiles.Insert(place, profile);
            Changed?.Invoke();
            return;
        }
        Settings.LinkRules.Prune(Library.Profiles.Select(p => p.Id).ToHashSet());
        Settings.Shortcuts.Prune(Library.Profiles.Select(p => p.Id).ToHashSet(), Library.Scenes.Select(s => s.Id).ToHashSet());
        SaveSettings();
        foreach (var dir in new[] { Paths.DesktopDataDirectory(profile), Paths.ProfileDirectory(profile.Id) }.OfType<string>().Concat(Paths.PackageFolders(profile)))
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

    /// <summary>Opens a folder in Explorer. One of the user's that is gone, or on a drive that isn't there, stays gone.</summary>
    /// <param name="ours">A folder of Lanes or Claude: it is made when nothing has been put in it yet.</param>
    public void ShowFolder(string path, bool ours = false)
    {
        try
        {
            if (ours) Directory.CreateDirectory(path);
            if (!Directory.Exists(path)) throw new DirectoryNotFoundException(path);
            Process.Start(new ProcessStartInfo("explorer.exe", CommandLine.Quote(path)) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            Notify?.Invoke(L.S("Klasör açılamadı", "The folder didn't open"), L.S($"{path} bulunamadı.", $"{path} wasn't found."), null);
        }
    }

    public static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception e) { Trace.WriteLine("Open address: " + e.Message); }
    }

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
                L.S($"Claude Code {Format.Account(effective.Name, "ıyla")} açılıyor.", $"Claude Code opens with {effective.Name} instead."), null);
        folder ??= StartFolder(effective);
        if (folder != null && !effective.AllowsFolder(folder))
        {
            Notify?.Invoke(effective.Name, L.S("Bu hesap o klasörde Claude Code açamaz. İzinli klasörleri hesap sayfasının Klasörler sekmesinde değiştirebilirsin.",
                "This account can't open Claude Code in that folder. Change its allowed folders in the Folders tab of its page."), () => ShowPage?.Invoke($"account:{effective.Id}:folders"));
            return false;
        }
        var args = new List<string>(arguments ?? []);
        if (HookSettingsFile(effective) is { } settings) args.InsertRange(0, ["--settings", settings]);
        Terminal.OpenClaudeCode(effective, Paths, folder, args);
        if (folder != null) { Settings.RecentFolders.Use(folder); StoreSettings(); }
        return true;
    }

    /// <summary>Where Claude Code opens when no folder is named: the account's start folder, else the first one it may use. Null is the user's own folder.</summary>
    public static string? StartFolder(Profile account) => account.DefaultProjectFolder ?? account.AllowedFolders.FirstOrDefault();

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
            Notify?.Invoke(profile.Name + (project != null ? ", " + project : ""), body, null);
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
            try
            {
                ReturnClaudeLinks();
                ProtocolRegistry.WithdrawOffer();
            }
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
                if (target.StartsWith("profile:", StringComparison.Ordinal) && Library.Find(target[8..]) is { IsArchived: false } profile) Open(profile);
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
