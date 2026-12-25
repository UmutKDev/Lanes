using System.Text.Json.Serialization;

namespace Lanes.Core;

public enum AppLanguage { System, Turkish, English }

public enum AppTheme { System, Light, Dark }

/// <summary>Lanes for Windows' own settings, in <c>settings.json</c> next to <c>profiles.json</c>.</summary>
public sealed class LanesSettings
{
    [JsonPropertyName("language")] public AppLanguage Language { get; set; } = AppLanguage.System;
    [JsonPropertyName("theme")] public AppTheme Theme { get; set; } = AppTheme.System;
    [JsonPropertyName("linkRoutingEnabled")] public bool LinkRoutingEnabled { get; set; }
    /// <summary>Claude's own <c>claude://</c> command, kept so turning routing off can put it back.</summary>
    [JsonPropertyName("claudeLinkCommand")] public string? ClaudeLinkCommand { get; set; }
    [JsonPropertyName("linkRules")] public LinkRules LinkRules { get; set; } = new();
    [JsonPropertyName("shortcuts")] public ShortcutBindings Shortcuts { get; set; } = ShortcutBindings.Defaults();
    [JsonPropertyName("doneNotifications")] public bool DoneNotifications { get; set; } = true;
    [JsonPropertyName("waitingNotifications")] public bool WaitingNotifications { get; set; } = true;
    [JsonPropertyName("notifyWhenTerminalInFront")] public bool NotifyWhenTerminalInFront { get; set; }
    [JsonPropertyName("singleWindow")] public bool SingleWindow { get; set; }
    [JsonPropertyName("browserHostEnabled")] public bool BrowserHostEnabled { get; set; } = true;
    [JsonPropertyName("startsWithWindows")] public bool StartsWithWindows { get; set; }
    [JsonPropertyName("tracksFrontTime")] public bool TracksFrontTime { get; set; } = true;
    [JsonPropertyName("tracksProjectTime")] public bool TracksProjectTime { get; set; } = true;
    [JsonPropertyName("checksForUpdates")] public bool ChecksForUpdates { get; set; } = true;
    /// <summary>When GitHub last answered an update check.</summary>
    [JsonPropertyName("lastUpdateCheck")] public DateTime? LastUpdateCheck { get; set; }
    [JsonPropertyName("finishedTour")] public bool FinishedTour { get; set; }
    [JsonPropertyName("recentFolders")] public RecentFolders RecentFolders { get; set; } = new();
    [JsonPropertyName("sceneLastOpened")] public Dictionary<string, DateTime> SceneLastOpened { get; set; } = new();

    public static string FileFor(ProfilePaths paths) => WindowsPath.Join(paths.Root, "settings.json");

    public static LanesSettings Load(ProfilePaths paths) => Json.LoadOrNew<LanesSettings>(FileFor(paths));

    public void Save(ProfilePaths paths) => Json.WriteAtomic(FileFor(paths), this);

    public bool UsesTurkish(string uiCulture) => Language switch
    {
        AppLanguage.Turkish => true,
        AppLanguage.English => false,
        _ => uiCulture.StartsWith("tr", StringComparison.OrdinalIgnoreCase),
    };
}
