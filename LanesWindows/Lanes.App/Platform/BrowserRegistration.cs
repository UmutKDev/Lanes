using Microsoft.Win32;
using Lanes.Core;

namespace Lanes.App.Platform;

/// <summary>
/// Puts the native messaging host's manifest in Lanes' folder and points each
/// Chrome-based browser's registry key at it. Keys that another program
/// wrote are left alone.
/// </summary>
static class BrowserRegistration
{
    public enum State { Missing, Current, Outdated, Foreign }

    public static string HostExecutable => Path.Combine(AppContext.BaseDirectory, BrowserHost.ExecutableName);
    public static string ManifestFile(ProfilePaths paths) => WindowsPath.Join(paths.Root, "BrowserHost", BrowserHost.ManifestFileName);
    public static string AccountsFile(ProfilePaths paths) => WindowsPath.Join(paths.Root, BrowserHost.AccountsFileName);

    public static bool HostAvailable => File.Exists(HostExecutable);

    public static State StateOf(BrowserHost.Browser browser, ProfilePaths paths)
    {
        using var key = Registry.CurrentUser.OpenSubKey(browser.RegistryKey);
        if (key?.GetValue(null) is not string value) return State.Missing;
        if (!WindowsPath.Same(value, ManifestFile(paths))) return State.Foreign;
        try { return File.Exists(value) && File.ReadAllText(value) == BrowserHost.Manifest(HostExecutable) ? State.Current : State.Outdated; }
        catch (IOException) { return State.Outdated; }
    }

    public static bool IsInstalled(BrowserHost.Browser browser)
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Directory.Exists(Path.Combine(local, browser.DataFolder));
    }

    /// <summary>Writes the manifest and the keys for installed browsers. Returns how many browsers are set up.</summary>
    public static int Install(ProfilePaths paths)
    {
        if (!HostAvailable) return 0;
        var manifest = ManifestFile(paths);
        Directory.CreateDirectory(Path.GetDirectoryName(manifest)!);
        var text = BrowserHost.Manifest(HostExecutable);
        if (!File.Exists(manifest) || File.ReadAllText(manifest) != text) File.WriteAllText(manifest, text);
        var count = 0;
        foreach (var browser in BrowserHost.Browsers)
        {
            if (!IsInstalled(browser) || StateOf(browser, paths) == State.Foreign) continue;
            using var key = Registry.CurrentUser.CreateSubKey(browser.RegistryKey);
            key.SetValue(null, manifest);
            count++;
        }
        return count;
    }

    public static void Uninstall(ProfilePaths paths)
    {
        foreach (var browser in BrowserHost.Browsers)
        {
            if (StateOf(browser, paths) is State.Current or State.Outdated)
                Registry.CurrentUser.DeleteSubKeyTree(browser.RegistryKey, throwOnMissingSubKey: false);
        }
        foreach (var file in new[] { ManifestFile(paths), AccountsFile(paths) })
        {
            try { File.Delete(file); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    public static void WriteAccounts(ProfilePaths paths, string json)
    {
        var file = AccountsFile(paths);
        try
        {
            if (File.Exists(file) && StripDate(File.ReadAllText(file)) == StripDate(json)) return;
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file + ".tmp", json);
            File.Move(file + ".tmp", file, overwrite: true);
        }
        catch (IOException) { }
    }

    static string StripDate(string json) => System.Text.RegularExpressions.Regex.Replace(json, "\"updatedAt\"\\s*:\\s*\"[^\"]*\"", "");
}
