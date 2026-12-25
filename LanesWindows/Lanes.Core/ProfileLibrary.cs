using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Lanes.Core;

internal static class ProfileJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };
}

/// <summary>What <c>profiles.json</c> holds. The order of <see cref="Profiles"/> is the order the user sees.</summary>
public sealed class ProfileLibrary
{
    public const int CurrentVersion = 1;

    [JsonPropertyName("version")] public int Version { get; set; } = CurrentVersion;
    [JsonPropertyName("profiles")] public List<Profile> Profiles { get; set; } = new();

    /// <summary>Saved groups of accounts. Written only when there is one, like the Mac app does.</summary>
    [JsonIgnore] public List<ProfileScene> Scenes { get; set; } = new();

    [JsonPropertyName("scenes"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<ProfileScene>? ScenesForJson
    {
        get => Scenes.Count == 0 ? null : Scenes;
        set => Scenes = value ?? new();
    }

    /// <summary>Top-level fields this build does not know, such as the Mac app's scenes.</summary>
    [JsonExtensionData] public Dictionary<string, JsonElement>? KeptFields { get; set; }

    [JsonIgnore] public Profile? DefaultProfile => Profiles.FirstOrDefault(p => p.IsDefault);
    [JsonIgnore] public IEnumerable<Profile> ActiveProfiles => Profiles.Where(p => !p.IsArchived);

    public Profile? Find(string id) => Profiles.FirstOrDefault(p => p.Id == id);

    public void Add(Profile profile)
    {
        if (Find(profile.Id) != null) throw new ProfileStoreException($"Duplicate account id {profile.Id}");
        if (profile.IsDefault && DefaultProfile != null) throw new ProfileStoreException("More than one default account");
        Profiles.Add(profile);
    }

    public void Update(Profile profile)
    {
        var index = Profiles.FindIndex(p => p.Id == profile.Id);
        if (index < 0) throw new ProfileStoreException($"Unknown account {profile.Id}");
        if (profile.IsDefault && DefaultProfile is { } current && current.Id != profile.Id)
            throw new ProfileStoreException("More than one default account");
        Profiles[index] = profile;
    }

    public void Remove(string id)
    {
        if (Profiles.RemoveAll(p => p.Id == id) == 0) throw new ProfileStoreException($"Unknown account {id}");
        foreach (var scene in Scenes)
        {
            scene.ProfileIds.RemoveAll(p => p == id);
            scene.PruneWindowFrames();
        }
    }

    [JsonIgnore] public IEnumerable<Profile> ArchivedProfiles => Profiles.Where(p => p.IsArchived);

    /// <summary>The keyboard number (1 to 9) of an account that is not archived.</summary>
    public int? ShortcutNumber(string id)
    {
        var index = ActiveProfiles.ToList().FindIndex(p => p.Id == id);
        return index is >= 0 and < 9 ? index + 1 : null;
    }

    public ProfileScene? FindScene(string id) => Scenes.FirstOrDefault(s => s.Id == id);

    public void AddScene(ProfileScene scene)
    {
        if (FindScene(scene.Id) != null) throw new ProfileStoreException($"Duplicate scene id {scene.Id}");
        Scenes.Add(scene);
    }

    public void UpdateScene(ProfileScene scene)
    {
        var index = Scenes.FindIndex(s => s.Id == scene.Id);
        if (index < 0) throw new ProfileStoreException($"Unknown scene {scene.Id}");
        Scenes[index] = scene;
    }

    public void RemoveScene(string id) => Scenes.RemoveAll(s => s.Id == id);

    public void MoveScene(string id, int newIndex)
    {
        var index = Scenes.FindIndex(s => s.Id == id);
        if (index < 0) throw new ProfileStoreException($"Unknown scene {id}");
        var scene = Scenes[index];
        Scenes.RemoveAt(index);
        Scenes.Insert(Math.Clamp(newIndex, 0, Scenes.Count), scene);
    }

    public void Move(string id, int newIndex)
    {
        var index = Profiles.FindIndex(p => p.Id == id);
        if (index < 0) throw new ProfileStoreException($"Unknown account {id}");
        var profile = Profiles[index];
        Profiles.RemoveAt(index);
        Profiles.Insert(Math.Clamp(newIndex, 0, Profiles.Count), profile);
    }

    /// <summary>
    /// On first launch, the Claude app's own account becomes "Ana hesap", so
    /// the user sees it at once. Returns true when it added one.
    /// </summary>
    public bool EnsureDefaultProfile(string name)
    {
        if (DefaultProfile != null) return false;
        Profiles.Insert(0, Profile.Create(name, ProfileColors.NextFree(Profiles.Select(p => p.Color)), isDefault: true));
        return true;
    }

    internal void Validate()
    {
        var seen = new HashSet<string>();
        foreach (var profile in Profiles)
        {
            if (!seen.Add(profile.Id)) throw new ProfileStoreException($"Duplicate account id {profile.Id}");
        }
        if (Profiles.Count(p => p.IsDefault) > 1) throw new ProfileStoreException("More than one default account");
        var scenes = new HashSet<string>();
        foreach (var scene in Scenes)
        {
            if (!scenes.Add(scene.Id)) throw new ProfileStoreException($"Duplicate scene id {scene.Id}");
        }
    }
}

public sealed class ProfileStoreException(string message) : Exception(message);

/// <summary>
/// Reads and writes <c>profiles.json</c>. Writes go to a temporary file first,
/// so a crash halfway never leaves a broken file. The last list that read is
/// kept as <c>profiles.backup.json</c>, and a file that does not read is set
/// aside instead of overwritten.
/// </summary>
public sealed class ProfileStore(string filePath)
{
    public string FilePath { get; } = filePath;
    public string BackupPath => Path.Combine(Path.GetDirectoryName(FilePath)!, "profiles.backup.json");

    public ProfileLibrary Load()
    {
        if (!File.Exists(FilePath)) return new ProfileLibrary();
        var library = JsonSerializer.Deserialize<ProfileLibrary>(File.ReadAllText(FilePath), ProfileJson.Options)
            ?? throw new ProfileStoreException("profiles.json is empty");
        if (library.Version > ProfileLibrary.CurrentVersion)
            throw new ProfileStoreException($"profiles.json version {library.Version} is newer than this Lanes");
        library.Validate();
        return library;
    }

    /// <summary>The list as it was one change earlier, for when the file can't be understood. Null when there is none.</summary>
    public ProfileLibrary? LoadBackup()
    {
        try { return File.Exists(BackupPath) ? new ProfileStore(BackupPath).Load() : null; }
        catch (Exception e) when (e is JsonException or ProfileStoreException or IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Saves the library. Returns where an unreadable old file was moved, or null.</summary>
    public string? Save(ProfileLibrary library, DateTime? now = null)
    {
        library.Validate();
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        string? setAside = null;
        if (File.Exists(FilePath))
        {
            try
            {
                Load();
                File.Copy(FilePath, BackupPath, overwrite: true);
            }
            catch (Exception e) when (e is JsonException or ProfileStoreException)
            {
                setAside = SetAsideUnreadable(now ?? DateTime.Now);
            }
        }
        Json.WriteAtomic(FilePath, library, ProfileJson.Options);
        return setAside;
    }

    /// <summary>Renames the file to <c>profiles-unreadable-&lt;date&gt;-&lt;time&gt;.json</c>, adding a counter if taken.</summary>
    public string SetAsideUnreadable(DateTime now)
    {
        var directory = Path.GetDirectoryName(FilePath)!;
        var stem = $"profiles-unreadable-{now:yyyy-MM-dd-HHmmss}";
        var target = Path.Combine(directory, stem + ".json");
        for (var n = 2; File.Exists(target); n++) target = Path.Combine(directory, $"{stem}-{n}.json");
        File.Move(FilePath, target);
        return target;
    }
}
