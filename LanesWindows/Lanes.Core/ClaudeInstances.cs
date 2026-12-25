namespace Lanes.Core;

/// <summary>A running <c>claude.exe</c> as Windows reports it.</summary>
public sealed record ClaudeProcess(int Pid, string CommandLine, string? ExecutablePath = null, int ParentPid = 0)
{
    /// <summary>
    /// Whether this is the Claude desktop app. Claude Code's own CLI is also
    /// named <c>claude.exe</c>; it lives outside the app's install folder.
    /// </summary>
    public bool IsDesktopApp => ExecutablePath is not { } path
        || path.Contains(@"\AnthropicClaude\", StringComparison.OrdinalIgnoreCase)
        || ClaudeInstallation.PackageNames.Any(name => path.Contains(@"\WindowsApps\" + name + "_", StringComparison.OrdinalIgnoreCase));
}

/// <summary>A running Claude main process and the account it belongs to.</summary>
public sealed record RunningInstance(string ProfileId, int Pid, string? DataDirectory);

public static class ClaudeInstances
{
    public const string UserDataDirSwitch = "--user-data-dir";

    /// <summary>
    /// Matches Claude's main processes to accounts. Helper processes carry
    /// <c>--type=</c> and are skipped. A main process with no
    /// <c>--user-data-dir</c> belongs to the default account; one whose
    /// folder no account owns is left out, so Lanes never touches a copy it
    /// did not start.
    /// </summary>
    public static List<RunningInstance> Match(IEnumerable<ClaudeProcess> processes, ProfileLibrary library, ProfilePaths paths)
    {
        var result = new List<RunningInstance>();
        var mains = processes.Where(p => p.IsDesktopApp && !CommandLine.Split(p.CommandLine).Skip(1)
            .Any(a => a.StartsWith("--type=", StringComparison.OrdinalIgnoreCase) || a.StartsWith("--squirrel", StringComparison.OrdinalIgnoreCase))).ToList();
        var mainPids = mains.Select(p => p.Pid).ToHashSet();
        foreach (var process in mains)
        {
            // A main process started by another one (a relaunch or a hand-off) belongs to its parent.
            if (process.ParentPid != 0 && mainPids.Contains(process.ParentPid)) continue;
            var args = CommandLine.Split(process.CommandLine);
            var dataDir = CommandLine.SwitchValue(args, UserDataDirSwitch);
            Profile? owner;
            if (string.IsNullOrWhiteSpace(dataDir))
            {
                owner = library.DefaultProfile;
            }
            else
            {
                owner = library.Profiles.FirstOrDefault(p => WindowsPath.Same(paths.DesktopDataDirectory(p) ?? paths.ClaudeDesktopDefaultDataDirectory, dataDir));
            }
            if (owner != null) result.Add(new RunningInstance(owner.Id, process.Pid, dataDir));
        }
        return result;
    }
}

/// <summary>Which Claude for Windows is installed, and how Lanes can start it.</summary>
public abstract record ClaudeInstallation
{
    /// <summary>A Claude that Lanes can start.</summary>
    /// <param name="LauncherPath">
    /// The <c>claude.exe</c> that takes the arguments. The older installer has one that starts the newest version.
    /// A package's is in a folder named after its version, so the path is looked up again after an update.
    /// </param>
    /// <param name="PackageFamily">The Windows package Claude came as. Null for the older installer.</param>
    public sealed record Standard(string LauncherPath, string? PackageFamily = null) : ClaudeInstallation;

    public sealed record Missing : ClaudeInstallation;

    /// <summary>The package from claude.ai/download, and the one from the Microsoft Store.</summary>
    public static readonly string[] PackageFamilies = ["Claude_pzs8sxrjxfjjc", "AnthropicPBC.Claude_fnn82j28hfe8t"];

    /// <summary>The packages' names, which their folders in WindowsApps begin with.</summary>
    public static readonly string[] PackageNames = [.. PackageFamilies.Select(family => family[..family.LastIndexOf('_')])];

    /// <param name="packageFolder">Where Windows installed the package of a family, or null when it isn't installed.</param>
    public static ClaudeInstallation Detect(string localAppData, Func<string, bool> fileExists, Func<string, string?> packageFolder)
    {
        // The package first: its setup removes the older installer's Claude, and Windows gives it the links.
        foreach (var family in PackageFamilies)
            if (packageFolder(family) is { } folder) return new Standard(WindowsPath.Join(folder, "app", "Claude.exe"), family);
        var launcher = WindowsPath.Join(localAppData, "AnthropicClaude", "claude.exe");
        return fileExists(launcher) ? new Standard(launcher) : new Missing();
    }
}
