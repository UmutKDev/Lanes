using Microsoft.Win32;
using Lanes.Core;

namespace Lanes.App.Platform;

/// <summary>Run by the uninstaller. Account folders and settings stay; only what Lanes registered with Windows goes.</summary>
static class Uninstall
{
    public static void Cleanup(ProfilePaths paths)
    {
        var settings = LanesSettings.Load(paths);
        Try(() => ProtocolRegistry.ReturnClaudeLinks(settings.ClaudeLinkCommand, (ClaudeProcesses.DetectInstallation() as ClaudeInstallation.Standard)?.LauncherPath));
        Try(() => Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\" + LanesUrl.Scheme, throwOnMissingSubKey: false));
        Try(() => BrowserRegistration.Uninstall(paths));
        Try(() => StartupEntry.Set(false));
    }

    static void Try(Action action)
    {
        try { action(); } catch (Exception e) { System.Diagnostics.Trace.WriteLine(e.Message); }
    }
}
