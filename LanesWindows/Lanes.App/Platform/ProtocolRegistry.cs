using Microsoft.Win32;
using Lanes.Core;

namespace Lanes.App.Platform;

/// <summary>
/// The <c>claude://</c> and <c>lanes://</c> handlers under
/// <c>HKCU\Software\Classes</c>. Claude re-registers itself as the
/// <c>claude://</c> handler every time it starts, so Lanes checks on every
/// refresh and takes it back while routing is on.
/// When Claude is a Windows package, Windows doesn't look there: the links go
/// to the package until the user chooses another app in the Windows settings.
/// Lanes then only offers itself as such an app.
/// </summary>
static class ProtocolRegistry
{
    const string Classes = @"Software\Classes\";

    public static string LinkCommand(string lanesExe) => $"{CommandLine.Quote(lanesExe)} {LanesArguments.LinkSwitch} \"%1\"";
    public static string LanesCommand(string lanesExe) => $"{CommandLine.Quote(lanesExe)} {LanesArguments.LanesUrlSwitch} \"%1\"";

    public static string? Command(string scheme)
    {
        using var key = Registry.CurrentUser.OpenSubKey(Classes + scheme + @"\shell\open\command");
        return key?.GetValue(null) as string;
    }

    public static void SetCommand(string scheme, string description, string command, string? icon = null)
    {
        using var root = Registry.CurrentUser.CreateSubKey(Classes + scheme);
        root.SetValue(null, "URL:" + description);
        root.SetValue("URL Protocol", "");
        if (icon != null)
        {
            using var iconKey = root.CreateSubKey("DefaultIcon");
            iconKey.SetValue(null, icon);
        }
        using var key = root.CreateSubKey(@"shell\open\command");
        key.SetValue(null, command);
    }

    public static bool IsOurs(string? command) =>
        command != null && command.Contains(LanesArguments.LinkSwitch, StringComparison.Ordinal)
        && command.Contains("Lanes", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Makes Lanes the <c>claude://</c> handler. Returns Claude's own command
    /// when it was just replaced, so the caller can keep it.
    /// </summary>
    public static string? TakeClaudeLinks(string lanesExe)
    {
        var current = Command("claude");
        var ours = LinkCommand(lanesExe);
        if (current == ours) return null;
        SetCommand("claude", "claude", ours, CommandLine.Quote(lanesExe) + ",0");
        return IsOurs(current) ? null : current;
    }

    /// <summary>Gives <c>claude://</c> back to Claude.</summary>
    public static void ReturnClaudeLinks(string? claudeCommand, string? claudeExe)
    {
        if (!IsOurs(Command("claude"))) return;
        var command = claudeCommand ?? (claudeExe != null ? $"{CommandLine.Quote(claudeExe)} \"%1\"" : null);
        if (command != null) SetCommand("claude", "claude", command);
        else Registry.CurrentUser.DeleteSubKeyTree(Classes + "claude", throwOnMissingSubKey: false);
    }

    // MARK: With Claude as a Windows package

    const string Offer = "Lanes.ClaudeLink";
    const string Capabilities = @"Software\Lanes\Capabilities";
    const string OfferedApps = @"Software\RegisteredApplications";

    /// <summary>The page of the Windows settings where the user chooses Lanes for claude:// links.</summary>
    public const string ChoicePage = "ms-settings:defaultapps?registeredAppUser=Lanes";

    /// <summary>Makes Lanes one of the apps the user can choose for claude:// links. Does nothing when it already is.</summary>
    public static void OfferForClaudeLinks(string lanesExe)
    {
        var command = LinkCommand(lanesExe);
        using (var apps = Registry.CurrentUser.OpenSubKey(OfferedApps))
            if (Command(Offer) == command && apps?.GetValue("Lanes") is Capabilities) return;
        var icon = CommandLine.Quote(lanesExe) + ",0";
        SetCommand(Offer, "claude", command, icon);
        using (var app = Registry.CurrentUser.CreateSubKey(Classes + Offer + @"\Application"))
        {
            app.SetValue("ApplicationName", "Lanes");
            app.SetValue("ApplicationIcon", icon);
        }
        using (var able = Registry.CurrentUser.CreateSubKey(Capabilities))
        {
            able.SetValue("ApplicationName", "Lanes");
            able.SetValue("ApplicationDescription", "Lanes");
            able.SetValue("ApplicationIcon", icon);
            using var links = able.CreateSubKey("UrlAssociations");
            links.SetValue("claude", Offer);
        }
        using (var apps = Registry.CurrentUser.CreateSubKey(OfferedApps)) apps.SetValue("Lanes", Capabilities);
        Native.AssociationsChanged();
    }

    /// <summary>Takes the offer back, so Windows gives the links to Claude again.</summary>
    public static void WithdrawOffer()
    {
        using (var apps = Registry.CurrentUser.OpenSubKey(OfferedApps, writable: true))
        {
            if (apps?.GetValue("Lanes") == null && Command(Offer) == null) return;
            apps?.DeleteValue("Lanes", throwOnMissingValue: false);
        }
        Registry.CurrentUser.DeleteSubKeyTree(@"Software\Lanes", throwOnMissingSubKey: false);
        Registry.CurrentUser.DeleteSubKeyTree(Classes + Offer, throwOnMissingSubKey: false);
        Native.AssociationsChanged();
    }

    /// <summary>Whether the user chose Lanes in the Windows settings.</summary>
    public static bool IsChosenForClaudeLinks() => Native.SchemeOwner("claude") == Offer;

    public static void EnsureLanesScheme(string lanesExe)
    {
        if (Command(LanesUrl.Scheme) != LanesCommand(lanesExe))
            SetCommand(LanesUrl.Scheme, "Lanes", LanesCommand(lanesExe), CommandLine.Quote(lanesExe) + ",0");
    }
}
