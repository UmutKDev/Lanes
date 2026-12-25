using System.Text.Json;
using System.Text.Json.Serialization;

namespace Lanes.Core;

/// <summary>A saved group of accounts that open together. Same JSON as the Mac app.</summary>
public sealed class ProfileScene
{
    [JsonPropertyName("id")] public string Id { get; set; } = Profile.NewId();
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("profileIDs")] public List<string> ProfileIds { get; set; } = new();
    [JsonPropertyName("opensWhenLanesStarts")] public bool OpensWhenLanesStarts { get; set; }

    /// <summary>Where each account's window goes, by account id. Screen coordinates in device-independent pixels.</summary>
    [JsonPropertyName("windowFrames"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, SceneWindowFrame>? WindowFrames { get; set; }

    [JsonPropertyName("schedule"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SceneSchedule? Schedule { get; set; }

    [JsonExtensionData] public Dictionary<string, JsonElement>? KeptFields { get; set; }

    public IEnumerable<Profile> Profiles(ProfileLibrary library) => ProfileIds.Select(library.Find).OfType<Profile>();

    public SceneWindowFrame? FrameFor(string profileId) =>
        WindowFrames != null && WindowFrames.TryGetValue(profileId, out var frame) ? frame : null;

    public void PruneWindowFrames()
    {
        if (WindowFrames == null) return;
        foreach (var key in WindowFrames.Keys.Where(k => !ProfileIds.Contains(k)).ToList()) WindowFrames.Remove(key);
        if (WindowFrames.Count == 0) WindowFrames = null;
    }

    public ProfileScene Clone() => JsonSerializer.Deserialize<ProfileScene>(JsonSerializer.Serialize(this, ProfileJson.Options), ProfileJson.Options)!;
}

public sealed record SceneWindowFrame(
    [property: JsonPropertyName("x")] double X,
    [property: JsonPropertyName("y")] double Y,
    [property: JsonPropertyName("width")] double Width,
    [property: JsonPropertyName("height")] double Height);

/// <summary>Opens a scene at a time of day, on some weekdays or every day.</summary>
public sealed class SceneSchedule
{
    public static readonly TimeSpan LateWindow = TimeSpan.FromHours(2);

    int minute;
    [JsonPropertyName("minuteOfDay")] public int MinuteOfDay { get => minute; set => minute = Math.Clamp(value, 0, 1439); }

    /// <summary>1 is Sunday, 7 is Saturday. Empty means every day.</summary>
    [JsonPropertyName("weekdays")] public List<int> Weekdays { get; set; } = new();

    public DateTime? Occurrence(DateTime day)
    {
        var weekdays = Weekdays.Where(d => d is >= 1 and <= 7).ToHashSet();
        if (weekdays.Count > 0 && !weekdays.Contains(CoreText.Weekday(day))) return null;
        return day.Date.AddMinutes(MinuteOfDay);
    }

    /// <summary>When the scene opens next. A time that is just now counts as passed.</summary>
    public DateTime Next(DateTime now) => Enumerable.Range(0, 8).Select(i => Occurrence(now.Date.AddDays(i))).OfType<DateTime>().First(time => time > now);

    /// <summary>Whether the scene should open now: its time passed less than two hours ago and it has not opened since.</summary>
    public bool IsDue(DateTime now, DateTime? lastOpened)
    {
        foreach (var day in new[] { now, now.AddDays(-1) })
        {
            if (Occurrence(day) is not { } time) continue;
            if (now >= time && now - time <= LateWindow && (lastOpened ?? DateTime.MinValue) < time) return true;
        }
        return false;
    }
}
