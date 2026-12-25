using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Lanes.Core;

public enum LinkKind { NewChat, Code, Resume, Cowork, Settings }

public enum LinkClass { SignIn, OAuthCallback, Routable, Unknown }

/// <summary>A <c>claude://</c> or claude.ai link and what kind it is. Same rules as the Mac app.</summary>
public sealed record ClaudeLink(string Url, LinkClass Class, LinkKind? Kind, string? SessionId)
{
    static readonly HashSet<string> ClaudeHosts = ["claude.ai", "www.claude.ai"];

    public bool IsRoutable => Class == LinkClass.Routable;

    /// <summary>Sign-in and connector sign-in links finish a flow that one account started.</summary>
    public bool FinishesAFlow => Class is LinkClass.SignIn or LinkClass.OAuthCallback;

    public static ClaudeLink? Parse(string url)
    {
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)) return null;
        var scheme = uri.Scheme.ToLowerInvariant();
        var host = uri.Host.ToLowerInvariant();
        var path = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.UnescapeDataString);
        List<string> segments;
        switch (scheme)
        {
            case "claude":
                segments = ClaudeHosts.Contains(host) ? path.ToList() : new[] { host }.Concat(path).ToList();
                break;
            case "https" or "http":
                if (!ClaudeHosts.Contains(host)) return null;
                segments = path.ToList();
                break;
            default:
                return null;
        }
        segments = segments.Where(s => s.Length > 0).Select(s => s.ToLowerInvariant()).ToList();
        var query = ParseQuery(uri.Query);
        string? Q(string name) => query.TryGetValue(name, out var v) ? v : null;
        if (segments.Count == 0) return new(url, LinkClass.Unknown, null, null);
        return segments[0] switch
        {
            // Anything that looks like sign-in is sign-in.
            "login" or "magic-link" or "sso-callback" or "sso" or "oauth" or "auth" => new(url, LinkClass.SignIn, null, null),
            "mcp-auth-callback" => new(url, LinkClass.OAuthCallback, null, null),
            "new" => new(url, LinkClass.Routable, LinkKind.NewChat, null),
            "resume" => new(url, LinkClass.Routable, LinkKind.Resume, Q("session")),
            "code" => segments.ElementAtOrDefault(1) is "new" or "continue" or "needs-input"
                ? new(url, LinkClass.Routable, LinkKind.Code, Q("session"))
                : new(url, LinkClass.Unknown, null, null),
            "cowork" => new(url, LinkClass.Routable, LinkKind.Cowork, null),
            "settings" => new(url, LinkClass.Routable, LinkKind.Settings, null),
            // A chat or project page belongs to one account, so it follows the "resume" choice. A bare "chat" is unknown.
            "chat" or "project" => segments.Count > 1 ? new(url, LinkClass.Routable, LinkKind.Resume, null) : new(url, LinkClass.Unknown, null, null),
            _ => new(url, LinkClass.Unknown, null, null),
        };
    }

    static Dictionary<string, string> ParseQuery(string query)
    {
        var result = new Dictionary<string, string>();
        foreach (var part in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = part.IndexOf('=');
            var key = Uri.UnescapeDataString(eq < 0 ? part : part[..eq]);
            var value = eq < 0 ? "" : Uri.UnescapeDataString(part[(eq + 1)..].Replace('+', ' '));
            result.TryAdd(key, value);
        }
        return result;
    }
}

/// <summary>Where a link goes: the account in front, or a fixed account.</summary>
public sealed record LinkTarget(string? ProfileId)
{
    public static readonly LinkTarget Frontmost = new((string?)null);
    public static LinkTarget Profile(string id) => new(id);
    public bool IsFrontmost => ProfileId == null;
}

/// <summary>A time of day range on some weekdays. A range whose end is before its start crosses midnight.</summary>
public sealed class LinkTimeWindow
{
    int start, end;
    [JsonPropertyName("startMinute")] public int StartMinute { get => start; set => start = Math.Clamp(value, 0, 1439); }
    [JsonPropertyName("endMinute")] public int EndMinute { get => end; set => end = Math.Clamp(value, 0, 1439); }
    /// <summary>1 is Sunday. Empty means every day.</summary>
    [JsonPropertyName("weekdays")] public List<int> Weekdays { get; set; } = new();

    bool IsOn(int weekday) => Weekdays.Count == 0 || Weekdays.Contains(weekday);

    public bool Contains(DateTime date)
    {
        var minute = date.Hour * 60 + date.Minute;
        var weekday = CoreText.Weekday(date);
        if (StartMinute == EndMinute) return IsOn(weekday);
        if (StartMinute < EndMinute) return IsOn(weekday) && minute >= StartMinute && minute < EndMinute;
        if (minute >= StartMinute) return IsOn(weekday);
        if (minute < EndMinute) return IsOn(weekday == 1 ? 7 : weekday - 1);
        return false;
    }
}

/// <summary>A link rule: when the kind, the app the link came from and the time match, the link goes to the target.</summary>
public sealed class LinkRule
{
    [JsonPropertyName("id")] public string Id { get; set; } = Guid.NewGuid().ToString();
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("isEnabled")] public bool IsEnabled { get; set; } = true;
    [JsonPropertyName("kinds")] public List<LinkKind> Kinds { get; set; } = new();
    /// <summary>Program names such as <c>outlook.exe</c>. Empty means any program.</summary>
    [JsonPropertyName("sourceApps")] public List<string> SourceApps { get; set; } = new();
    [JsonPropertyName("window")] public LinkTimeWindow? Window { get; set; }
    [JsonPropertyName("target")] public string? TargetProfileId { get; set; }

    public bool Matches(LinkKind kind, string? sourceApp, DateTime at)
    {
        if (!IsEnabled) return false;
        if (Kinds.Count > 0 && !Kinds.Contains(kind)) return false;
        if (SourceApps.Count > 0 && (sourceApp == null || !SourceApps.Any(a => string.Equals(a, sourceApp, StringComparison.OrdinalIgnoreCase)))) return false;
        if (Window != null && !Window.Contains(at)) return false;
        return true;
    }

    /// <summary>Program names from what the user typed: "Slack; C:\Apps\Outlook.exe" gives slack.exe and outlook.exe.</summary>
    /// <param name="known">The program behind a name typed without .exe, if it isn't the name itself.</param>
    public static List<string> ReadPrograms(string text, Func<string, string?>? known = null) =>
        Regex.Split(text, @"[,;\r\n]|(?<=\.exe)\s", RegexOptions.IgnoreCase)
            .Select(part => WindowsPath.FileName(part.Trim(' ', '"')).ToLowerInvariant())
            .Where(name => name.Length > 0)
            .Select(name => name.EndsWith(".exe", StringComparison.Ordinal) ? name : known?.Invoke(name) ?? name + ".exe")
            .Distinct().ToList();
}

public enum LinkReasonKind { Rule, Kind, Fallback, Frontmost, DefaultAccount, FlowStarter }

public sealed record LinkReason(LinkReasonKind Kind, string? RuleName = null, LinkKind? LinkKind = null)
{
    public string Describe() => Kind switch
    {
        LinkReasonKind.Rule => CoreText.L($"Kural: {RuleName}", $"Rule: {RuleName}"),
        LinkReasonKind.Kind => CoreText.L("Bağlantı türüne göre seçilen hesap", "Account chosen for this kind of link"),
        LinkReasonKind.Fallback => CoreText.L("Genel kural", "General rule"),
        LinkReasonKind.Frontmost => CoreText.L("Öndeki hesap", "Account in front"),
        LinkReasonKind.FlowStarter => CoreText.L("Girişi başlatan hesap", "Account that started it"),
        _ => CoreText.L("Ana hesap", "Main account"),
    };
}

/// <summary>The user's link routing settings.</summary>
public sealed class LinkRules
{
    [JsonPropertyName("fallback")] public string? FallbackProfileId { get; set; }
    [JsonPropertyName("byKind")] public Dictionary<LinkKind, string?> ByKind { get; set; } = new();
    [JsonPropertyName("rules")] public List<LinkRule> Rules { get; set; } = new();

    public LinkTarget TargetFor(LinkKind kind) =>
        ByKind.TryGetValue(kind, out var id) ? new LinkTarget(id) : new LinkTarget(FallbackProfileId);

    /// <summary>
    /// Picks the account for a link. Rules come first, then the choice for
    /// the kind, then the fallback. "The account in front" means the Lanes
    /// account that was in front last; with none, the main account.
    /// </summary>
    /// <param name="title">What the user knows a rule by, when that isn't its stored name.</param>
    public (Profile? Profile, LinkReason Reason) Decide(LinkKind kind, string? sourceApp, DateTime now, string? frontmost, ProfileLibrary library, Func<LinkRule, string>? title = null)
    {
        title ??= rule => rule.Name;
        foreach (var rule in Rules.Where(r => r.Matches(kind, sourceApp, now)))
        {
            if (rule.TargetProfileId == null) return FrontOrDefault(frontmost, library, new(LinkReasonKind.Rule, title(rule)));
            if (Usable(library.Find(rule.TargetProfileId)) is { } p) return (p, new(LinkReasonKind.Rule, title(rule)));
        }
        LinkReason? reason = ByKind.ContainsKey(kind) ? new(LinkReasonKind.Kind, LinkKind: kind) : FallbackProfileId == null ? null : new(LinkReasonKind.Fallback);
        var target = TargetFor(kind);
        if (!target.IsFrontmost && Usable(library.Find(target.ProfileId!)) is { } chosen) return (chosen, reason ?? new(LinkReasonKind.Fallback));
        // An account that is in the archive can't take the link: the general rule steps in.
        return target.IsFrontmost ? FrontOrDefault(frontmost, library, reason) : General(frontmost, library);
    }

    /// <summary>The general rule, for links that nothing else decides.</summary>
    public (Profile? Profile, LinkReason Reason) General(string? frontmost, ProfileLibrary library) =>
        FallbackProfileId != null && Usable(library.Find(FallbackProfileId)) is { } general ? (general, new(LinkReasonKind.Fallback)) : FrontOrDefault(frontmost, library, null);

    static Profile? Usable(Profile? p) => p is { IsArchived: false } ? p : null;

    static (Profile?, LinkReason) FrontOrDefault(string? frontmost, ProfileLibrary library, LinkReason? reason)
    {
        if (frontmost != null && Usable(library.Find(frontmost)) is { } front) return (front, reason ?? new(LinkReasonKind.Frontmost));
        return (library.DefaultProfile, reason ?? new(LinkReasonKind.DefaultAccount));
    }

    /// <summary>Drops targets that point at deleted accounts.</summary>
    public void Prune(ISet<string> profileIds)
    {
        if (FallbackProfileId != null && !profileIds.Contains(FallbackProfileId)) FallbackProfileId = null;
        foreach (var key in ByKind.Where(kv => kv.Value != null && !profileIds.Contains(kv.Value)).Select(kv => kv.Key).ToList()) ByKind.Remove(key);
        Rules.RemoveAll(r => r.TargetProfileId != null && !profileIds.Contains(r.TargetProfileId));
    }

    /// <summary>
    /// Sign-in and connector sign-in links go to the account that started
    /// the flow: the Lanes account that was last in front, when it was in
    /// front at most this long ago. Otherwise they go to the main account.
    /// </summary>
    public static readonly TimeSpan FlowWindow = TimeSpan.FromMinutes(10);

    public static (Profile? Profile, LinkReason Reason) FlowTarget(string? lastFront, DateTime lastFrontAt, DateTime now, ProfileLibrary library)
    {
        if (lastFront != null && now - lastFrontAt <= FlowWindow && Usable(library.Find(lastFront)) is { } p)
            return (p, new(LinkReasonKind.FlowStarter));
        return (library.DefaultProfile, new(LinkReasonKind.DefaultAccount));
    }
}

public sealed record LinkLogEntry(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("receivedAt")] DateTimeOffset ReceivedAt,
    [property: JsonPropertyName("outcome")] string Outcome,
    [property: JsonPropertyName("target")] string? Target = null,
    [property: JsonPropertyName("reason")] string? Reason = null,
    [property: JsonPropertyName("source")] string? Source = null);

/// <summary>The last 30 days of received links, at most 2000.</summary>
public sealed class LinkLog
{
    public static readonly TimeSpan Retention = TimeSpan.FromDays(30);
    public const int MaximumEntries = 2000;

    [JsonPropertyName("entries")] public List<LinkLogEntry> Entries { get; set; } = new();

    public void Add(LinkLogEntry entry, DateTimeOffset now)
    {
        Entries.Insert(0, entry);
        Prune(now);
    }

    /// <summary>Drops what is too old. True when there was something to drop.</summary>
    public bool Prune(DateTimeOffset now)
    {
        var (cutoff, before) = (now - Retention, Entries.Count);
        Entries = Entries.Where(e => e.ReceivedAt >= cutoff).OrderByDescending(e => e.ReceivedAt).Take(MaximumEntries).ToList();
        return Entries.Count < before;
    }

    public static LinkLog Load(string path, DateTimeOffset now)
    {
        var log = Json.LoadOrNew<LinkLog>(path);
        try { if (log.Prune(now)) log.Save(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* the next save drops them */ }
        return log;
    }

    public void Save(string path) => Json.WriteAtomic(path, this);

    public static string KindName(ClaudeLink? link) => link switch
    {
        null => CoreText.L("Tanınmayan", "Unknown"),
        { Class: LinkClass.SignIn } => CoreText.L("Giriş", "Sign-in"),
        { Class: LinkClass.OAuthCallback } => CoreText.L("Bağlayıcı girişi", "Connector"),
        { Kind: LinkKind.NewChat } => CoreText.L("Yeni sohbet", "New chat"),
        { Kind: LinkKind.Code } => "Claude Code",
        { Kind: LinkKind.Resume } => CoreText.L("Sohbeti sürdür", "Resume a chat"),
        { Kind: LinkKind.Cowork } => "Cowork",
        { Kind: LinkKind.Settings } => CoreText.L("Claude ayarları", "Claude settings"),
        _ => CoreText.L("Tanınmayan", "Unknown"),
    };
}
