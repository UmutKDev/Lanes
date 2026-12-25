using Microsoft.Win32;
using Lanes.Core;

namespace Lanes.App.Platform;

/// <summary>Run by the uninstaller. Account folders and settings stay; only what Lanes registered with Windows goes.</summary>
static class Uninstall
{
    public static void Cleanup(ProfilePaths paths)
    {
        var settings = LanesSettings.Load(paths);
        Try(() =>
        {
            // A packaged Claude has its links from Windows, so there is no command to put back.
            var claude = ClaudeProcesses.DetectInstallation() is ClaudeInstallation.Standard { PackageFamily: null } older ? older.LauncherPath : null;
            ProtocolRegistry.ReturnClaudeLinks(claude != null ? settings.ClaudeLinkCommand : null, claude);
        });
        Try(ProtocolRegistry.WithdrawOffer);
        Try(() => Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\" + LanesUrl.Scheme, throwOnMissingSubKey: false));
        Try(() => BrowserRegistration.Uninstall(paths));
        Try(() => StartupEntry.Set(false));
    }

    static void Try(Action action)
    {
        try { action(); } catch (Exception e) { System.Diagnostics.Trace.WriteLine(e.Message); }
    }
}
