using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Lanes.Core;

/// <summary>JSON settings for Lanes' own Windows files, and an atomic write.</summary>
public static class Json
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        PropertyNameCaseInsensitive = true,
    };

    public static void WriteAtomic<T>(string path, T value, JsonSerializerOptions? options = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + ".tmp";
        using (var file = new FileStream(temporary, FileMode.Create, FileAccess.Write))
        {
            file.Write(new UTF8Encoding(false).GetBytes(JsonSerializer.Serialize(value, options ?? Options) + "\n"));
            // On the disk before it takes the old file's place, so that a power cut leaves one of the two.
            file.Flush(flushToDisk: true);
        }
        File.Move(temporary, path, overwrite: true);
    }

    /// <summary>
    /// Reads one of Lanes' own files. A file that is locked for a moment, by a
    /// backup for example, is tried again. One that can't be understood is kept
    /// under another name, because the next save would destroy it.
    /// </summary>
    /// <param name="setAside">Gets the new name of a file that couldn't be understood.</param>
    /// <param name="instead">What to use when the file is there but can't be read, such as a backup. Otherwise a new one.</param>
    public static T LoadOrNew<T>(string path, Action<string>? setAside = null, Func<T>? instead = null) where T : new()
    {
        instead ??= () => new T();
        for (var tries = 1; ; tries++)
        {
            try { return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options) ?? new T() : new T(); }
            catch (JsonException)
            {
                var kept = Path.Combine(Path.GetDirectoryName(path)!, $"{Path.GetFileNameWithoutExtension(path)}-unreadable-{DateTime.Now:yyyy-MM-dd-HHmmss}.json");
                try
                {
                    File.Move(path, kept, overwrite: true);
                    setAside?.Invoke(kept);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                return instead();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (tries == 5) return instead();
                Thread.Sleep(150);
            }
        }
    }
}
