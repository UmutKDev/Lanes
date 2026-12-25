namespace Lanes.Core;

/// <summary>
/// What Lanes writes on each Claude window so Windows shows every account as
/// its own taskbar button with its own icon. Windows groups buttons by
/// AppUserModelID; Claude leaves it unset, so each window takes the account's.
/// </summary>
public sealed record TaskbarIdentity(string AppUserModelId, string RelaunchCommand, string RelaunchDisplayName, string IconPath)
{
    public const string AppIdPrefix = "UmutKDev.Lanes.Account.";

    public static TaskbarIdentity For(Profile profile, string lanesExecutable, string iconPath) => new(
        AppIdPrefix + profile.Id.Replace("-", ""),
        $"{CommandLine.Quote(lanesExecutable)} {LanesArguments.OpenSwitch} {profile.Id}",
        profile.Name,
        iconPath);
}

/// <summary>Lanes' own command line.</summary>
public sealed record LanesArguments(string? OpenProfileId, string? SelfTestDirectory, bool StartHidden,
    string? Link = null, string? LanesAddress = null, string? Source = null, string? Page = null)
{
    public const string OpenSwitch = "--open";
    public const string SelfTestSwitch = "--self-test";
    public const string HiddenSwitch = "--hidden";
    public const string LinkSwitch = "--link";
    public const string LanesUrlSwitch = "--lanes-url";
    public const string PageSwitch = "--page";

    public static LanesArguments Parse(IReadOnlyList<string> args)
    {
        string? open = null, selfTest = null, link = null, lanes = null, page = null;
        var hidden = false;
        for (var i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case OpenSwitch when i + 1 < args.Count: open = args[++i]; break;
                case SelfTestSwitch when i + 1 < args.Count: selfTest = args[++i]; break;
                case LinkSwitch when i + 1 < args.Count: link = args[++i]; break;
                case LanesUrlSwitch when i + 1 < args.Count: lanes = args[++i]; break;
                case PageSwitch when i + 1 < args.Count: page = args[++i]; break;
                case HiddenSwitch: hidden = true; break;
            }
        }
        return new LanesArguments(open, selfTest, hidden, link, lanes, null, page);
    }

    /// <summary>The line a second Lanes sends to the running one before it quits. Fields are tab-separated.</summary>
    public string ToMessage() =>
        Link != null ? $"link\t{Clean(Source)}\t{Clean(Link)}"
        : LanesAddress != null ? $"lanes\t{Clean(LanesAddress)}"
        : OpenProfileId != null ? $"open {OpenProfileId}"
        : Page != null ? $"page\t{Clean(Page)}"
        : "show";

    static string Clean(string? s) => (s ?? "").Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ');

    public static LanesArguments FromMessage(string message)
    {
        var parts = message.Split('\t');
        return parts[0] switch
        {
            "link" when parts.Length >= 3 => new(null, null, false, parts[2], null, parts[1].Length > 0 ? parts[1] : null),
            "lanes" when parts.Length >= 2 => new(null, null, false, null, parts[1]),
            "page" when parts.Length >= 2 => new(null, null, false, Page: parts[1]),
            _ when message.StartsWith("open ", StringComparison.Ordinal) => new(message[5..].Trim(), null, false),
            _ => new(null, null, false),
        };
    }
}
