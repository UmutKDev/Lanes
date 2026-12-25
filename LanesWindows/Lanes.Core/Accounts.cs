using System.Text.Json;
using System.Text.Json.Nodes;

namespace Lanes.Core;

/// <summary>Who Claude Code is signed in as, from <c>.claude.json</c>'s <c>oauthAccount</c>.</summary>
public sealed record ClaudeCodeAccount(string Email, string? DisplayName, string? OrganizationName, string? AccountUuid)
{
    public static ClaudeCodeAccount? Parse(string json)
    {
        try
        {
            if (JsonNode.Parse(json) is not JsonObject root || root["oauthAccount"] is not JsonObject account) return null;
            var email = Clean(account["emailAddress"]);
            if (email == null || !email.Contains('@')) return null;
            return new(email, Clean(account["displayName"]), Clean(account["organizationName"]), DesktopAccount.NormalizedUuid(account["accountUuid"]));
        }
        catch (JsonException) { return null; }
    }

    public static ClaudeCodeAccount? Read(string path)
    {
        try { return File.Exists(path) && new FileInfo(path).Length <= 8 << 20 ? Parse(File.ReadAllText(path)) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    static string? Clean(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? s.Trim() : null;
}

/// <summary>The Claude app's last signed-in account id, from <c>config.json</c>'s <c>lastKnownAccountUuid</c>.</summary>
public static class DesktopAccount
{
    public static string? ParseAccountUuid(string json)
    {
        try { return JsonNode.Parse(json) is JsonObject root ? NormalizedUuid(root["lastKnownAccountUuid"]) : null; }
        catch (JsonException) { return null; }
    }

    public static string? ReadAccountUuid(string configPath)
    {
        try { return File.Exists(configPath) && new FileInfo(configPath).Length <= 2 << 20 ? ParseAccountUuid(File.ReadAllText(configPath)) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    internal static string? NormalizedUuid(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue<string>(out var s) && Guid.TryParse(s.Trim(), out var g) ? g.ToString() : null;
}

public enum AccountMatch { Same, Different, Unknown }

public static class AccountMatcher
{
    public static AccountMatch Compare(string? claudeCodeUuid, string? desktopUuid) =>
        claudeCodeUuid == null || desktopUuid == null ? AccountMatch.Unknown
        : string.Equals(claudeCodeUuid, desktopUuid, StringComparison.OrdinalIgnoreCase) ? AccountMatch.Same : AccountMatch.Different;
}

public static class AccountFiles
{
    public static string ClaudeCodeAccountFile(this ProfilePaths paths, Profile profile) =>
        paths.ClaudeCodeConfigDirectory(profile) is { } dir ? WindowsPath.Join(dir, ".claude.json") : WindowsPath.Join(paths.Home, ".claude.json");

    public static string DesktopConfigFile(this ProfilePaths paths, Profile profile) =>
        WindowsPath.Join(paths.EffectiveDesktopDataDirectory(profile), "config.json");

    public static string ProjectsDirectory(this ProfilePaths paths, Profile profile) =>
        WindowsPath.Join(paths.EffectiveClaudeCodeConfigDirectory(profile), "projects");
}
