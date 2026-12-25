using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Lanes.Core;

/// <summary>Claude Code sessions of one account: the <c>.jsonl</c> files under <c>projects\&lt;folder&gt;\</c>.</summary>
public sealed class ClaudeCodeSessionList
{
    public sealed record Session(string Id, string ProjectFolderName, DateTime ModifiedAt);

    public List<Session> Sessions { get; }

    public ClaudeCodeSessionList(IEnumerable<Session> sessions) => Sessions = sessions.OrderByDescending(s => s.ModifiedAt).ToList();

    public static ClaudeCodeSessionList Read(string projectsDirectory)
    {
        var sessions = new List<Session>();
        if (!Directory.Exists(projectsDirectory)) return new(sessions);
        foreach (var folder in SafeDirectories(projectsDirectory))
        {
            foreach (var file in SafeFiles(folder, "*.jsonl"))
            {
                try { sessions.Add(new(Path.GetFileNameWithoutExtension(file), Path.GetFileName(folder), File.GetLastWriteTime(file))); }
                catch (IOException) { }
            }
        }
        return new(sessions);
    }

    internal static IEnumerable<string> SafeDirectories(string dir)
    {
        try
        {
            return Directory.EnumerateDirectories(dir).Where(d => !Path.GetFileName(d).StartsWith('.') && !new DirectoryInfo(d).Attributes.HasFlag(FileAttributes.ReparsePoint)).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    internal static IEnumerable<string> SafeFiles(string dir, string pattern)
    {
        try { return Directory.EnumerateFiles(dir, pattern).Where(f => !Path.GetFileName(f).StartsWith('.')).ToList(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>
    /// The project path a folder name stands for. Claude Code turns every
    /// character but letters and digits into '-', so <c>C:\Users\u\my app</c>
    /// becomes <c>C--Users-u-my-app</c>. The name alone is ambiguous, so the
    /// path is rebuilt piece by piece from folders that exist.
    /// </summary>
    public static string? ProjectPath(string folderName, Func<string, bool> exists)
    {
        var match = Regex.Match(folderName, "^([A-Za-z])--(.*)$");
        if (!match.Success) return null;
        var root = char.ToUpperInvariant(match.Groups[1].Value[0]) + ":\\";
        var rest = match.Groups[2].Value;
        if (rest.Length == 0) return root;
        var parts = rest.Split('-');
        if (parts.Length > 24) return null;
        var path = root;
        var index = 0;
        while (index < parts.Length)
        {
            (string Name, int End)? best = null;
            for (var next = index + 1; next <= parts.Length; next++)
            {
                var pieces = parts[index..next];
                var candidates = new List<string> { string.Join('-', pieces) };
                foreach (var joiner in new[] { " ", ".", "_" })
                {
                    candidates.Add(string.Join(joiner, pieces));
                    for (var cut = 1; cut < pieces.Length; cut++)
                        candidates.Add(string.Join('-', pieces[..cut]) + joiner + string.Join('-', pieces[cut..]));
                }
                var found = candidates.Distinct().FirstOrDefault(c => exists(WindowsPath.Join(path, c)));
                if (found != null) best = (found, next);
            }
            if (best is not { } b) return null;
            path = WindowsPath.Join(path, b.Name);
            index = b.End;
        }
        return path;
    }

    /// <summary>Claude Code's folder name for a project path.</summary>
    public static string FolderName(string projectPath) =>
        string.Concat(projectPath.TrimEnd('\\', '/').Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-'));

    public List<(DateTime Day, int Sessions)> Activity(int days, DateTime now) =>
        Enumerable.Range(0, days).Reverse().Select(offset =>
        {
            var day = now.Date.AddDays(-offset);
            return (day, Sessions.Count(s => s.ModifiedAt >= day && s.ModifiedAt < day.AddDays(1)));
        }).ToList();
}

/// <summary>The files that make up one Claude Code session, in a source and a target account.</summary>
public sealed record SessionHandoff(string SourceFile, string SourceFolder, string DestinationFile, string DestinationFolder)
{
    public static SessionHandoff? Create(string sessionId, string projectFolderName, string fromProjects, string toProjects)
    {
        if (!IsPlainName(sessionId) || !IsPlainName(projectFolderName) || WindowsPath.Same(fromProjects, toProjects)) return null;
        var from = WindowsPath.Join(fromProjects, projectFolderName);
        var to = WindowsPath.Join(toProjects, projectFolderName);
        return new(WindowsPath.Join(from, sessionId + ".jsonl"), WindowsPath.Join(from, sessionId),
            WindowsPath.Join(to, sessionId + ".jsonl"), WindowsPath.Join(to, sessionId));
    }

    public static string[] ResumeArguments(string sessionId) => ["--resume", sessionId, "--fork-session"];

    public static bool IsPlainName(string name) =>
        name.Length is > 0 and <= 255 && name is not "." and not ".." && name.IndexOfAny(['/', '\\', '\0', ':']) < 0 && !name.StartsWith('.');

    /// <summary>Whether <paramref name="earlier"/> is a byte prefix of <paramref name="later"/>: the later file only grew since it was copied.</summary>
    public static bool IsEarlierPart(string earlier, string later)
    {
        try
        {
            using var a = File.OpenRead(earlier);
            using var b = File.OpenRead(later);
            if (a.Length > b.Length) return false;
            var bufA = new byte[1 << 16];
            var bufB = new byte[1 << 16];
            int read;
            while ((read = a.Read(bufA, 0, bufA.Length)) > 0)
            {
                var got = 0;
                while (got < read)
                {
                    var n = b.Read(bufB, got, read - got);
                    if (n == 0) return false;
                    got += n;
                }
                if (!bufA.AsSpan(0, read).SequenceEqual(bufB.AsSpan(0, read))) return false;
            }
            return true;
        }
        catch (IOException) { return false; }
    }

    /// <summary>Copies the session into the target through a temporary name, so a half copy never looks like a session.</summary>
    public bool Copy(bool replaceEarlierPart = false)
    {
        var parent = Path.GetDirectoryName(DestinationFile)!;
        var partialFile = Path.Combine(parent, "." + Path.GetFileName(DestinationFile) + ".lanes-partial");
        var partialFolder = Path.Combine(parent, "." + Path.GetFileName(DestinationFolder) + ".lanes-partial");
        var exists = File.Exists(DestinationFile);
        if (exists && !(replaceEarlierPart && IsEarlierPart(DestinationFile, SourceFile))) return false;
        try
        {
            Directory.CreateDirectory(parent);
            File.Copy(SourceFile, partialFile, overwrite: true);
            if (Directory.Exists(SourceFolder) && !Directory.Exists(DestinationFolder))
            {
                CopyDirectory(SourceFolder, partialFolder);
                Directory.Move(partialFolder, DestinationFolder);
            }
            File.Move(partialFile, DestinationFile, overwrite: true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(partialFile); } catch (IOException) { }
            try { if (Directory.Exists(partialFolder)) Directory.Delete(partialFolder, true); } catch (IOException) { }
            return false;
        }
    }

    internal static void CopyDirectory(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.EnumerateFiles(from)) File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        foreach (var dir in Directory.EnumerateDirectories(from))
        {
            if (new DirectoryInfo(dir).Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
            CopyDirectory(dir, Path.Combine(to, Path.GetFileName(dir)));
        }
    }
}

/// <summary>The Claude app's Code tab keeps one record per session in <c>claude-code-sessions\&lt;account&gt;\&lt;org&gt;\local_&lt;uuid&gt;.json</c>.</summary>
public static class DesktopSessionHandoff
{
    public const string RecordsFolderName = "claude-code-sessions";
    public const int MaxRecordSize = 16 << 20;
    public const int MaxRecordCount = 5000;
    const string RecordPrefix = "local_";

    static readonly string[] DroppedKeys =
    [
        "enabledMcpTools", "bridgeSessionIds", "remoteControlSpawn", "envScopeId", "startedFromEnvironmentId",
        "toolSurfaceSnapshot", "scheduledTaskId", "forkedFromSessionId", "spawnedFrom", "publishedArtifacts",
        "sideSessionNotes", "error", "errorAt",
    ];
    static readonly string[] EmptiedKeys = ["remoteMcpServersConfig", "alwaysAllowedReasons", "sessionPermissionUpdates"];
    static readonly string[] NulledKeys = ["interruptedAwaitingPerson", "steeredByRemoteClient"];

    public sealed record Record(string Path, byte[] Data, JsonObject Object);

    static IEnumerable<(string Path, byte[] Data)> Records(string dataDirectory)
    {
        var root = Path.Combine(dataDirectory, RecordsFolderName);
        if (!Directory.Exists(root)) yield break;
        var read = 0;
        IEnumerable<string> files;
        try { files = Directory.EnumerateFiles(root, RecordPrefix + "*.json", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Hidden, MaxRecursionDepth = 3 }).ToList(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { yield break; }
        foreach (var file in files)
        {
            if (read >= MaxRecordCount) yield break;
            byte[] data;
            try
            {
                if (new FileInfo(file).Length > MaxRecordSize) continue;
                data = File.ReadAllBytes(file);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            read++;
            yield return (file, data);
        }
    }

    public static Record? FindRecord(string cliSessionId, string dataDirectory)
    {
        var wanted = cliSessionId.ToLowerInvariant();
        var needle = Encoding.UTF8.GetBytes(wanted);
        var upper = Encoding.UTF8.GetBytes(cliSessionId.ToUpperInvariant());
        foreach (var (path, data) in Records(dataDirectory))
        {
            if (data.AsSpan().IndexOf(needle) < 0 && data.AsSpan().IndexOf(upper) < 0) continue;
            if (Parse(data) is { } obj && (obj["cliSessionId"]?.GetValue<string>())?.ToLowerInvariant() == wanted) return new(path, data, obj);
        }
        return null;
    }

    /// <summary>Code tab titles by Claude Code session id. Read in memory only; nothing else of the record is kept.</summary>
    public static Dictionary<string, string> Titles(string dataDirectory)
    {
        var titles = new Dictionary<string, string>();
        foreach (var (_, data) in Records(dataDirectory))
        {
            if (Parse(data) is not { } obj) continue;
            if (obj["cliSessionId"] is not JsonValue id || obj["isArchived"] is JsonValue a && a.TryGetValue<bool>(out var archived) && archived) continue;
            if ((obj["title"] as JsonValue)?.TryGetValue<string>(out var title) != true || string.IsNullOrWhiteSpace(title)) continue;
            var t = title!.Trim();
            titles[id.GetValue<string>().ToLowerInvariant()] = t.Length > 200 ? t[..200] : t;
        }
        return titles;
    }

    static JsonObject? Parse(byte[] data)
    {
        try { return JsonNode.Parse(data) as JsonObject; }
        catch (JsonException) { return null; }
    }

    /// <summary>The folder new records go in: the signed-in account's, then its most recently used organisation.</summary>
    public static string? RecordsFolder(string dataDirectory, string? accountUuid)
    {
        var root = Path.Combine(dataDirectory, RecordsFolderName);
        static List<string> Uuids(string dir) => ClaudeCodeSessionList.SafeDirectories(dir).Where(d => Guid.TryParse(Path.GetFileName(d), out _)).ToList();
        if (!Directory.Exists(root)) return null;
        var accounts = Uuids(root);
        var account = accountUuid != null
            ? accounts.FirstOrDefault(a => string.Equals(Path.GetFileName(a), accountUuid, StringComparison.OrdinalIgnoreCase))
            : accounts.Count == 1 ? accounts[0] : null;
        if (account == null) return null;
        var orgs = Uuids(account);
        return orgs.Count <= 1 ? orgs.FirstOrDefault() : orgs.MaxBy(NewestRecord);
    }

    static DateTime NewestRecord(string folder) =>
        ClaudeCodeSessionList.SafeFiles(folder, RecordPrefix + "*.json").Select(File.GetLastWriteTimeUtc).DefaultIfEmpty(DateTime.MinValue).Max();

    /// <summary>A copy of a record for another account: account-bound keys go, it gets a new id and shows as fresh.</summary>
    public static JsonObject Transplant(JsonObject record, Guid localId, DateTimeOffset now)
    {
        var copy = (JsonObject)record.DeepClone();
        foreach (var key in DroppedKeys) copy.Remove(key);
        foreach (var key in EmptiedKeys) if (copy.ContainsKey(key)) copy[key] = new JsonArray();
        foreach (var key in NulledKeys) if (copy.ContainsKey(key)) copy[key] = null;
        copy["sessionId"] = RecordPrefix + localId.ToString().ToLowerInvariant();
        copy["isArchived"] = false;
        copy.Remove("isStarred");
        copy["lastActivityAt"] = now.ToUnixTimeMilliseconds();
        return copy;
    }

    public static string FileName(Guid localId) => RecordPrefix + localId.ToString().ToLowerInvariant() + ".json";

    public static string Write(JsonObject record, Guid localId, string folder)
    {
        var destination = Path.Combine(folder, FileName(localId));
        if (File.Exists(destination)) throw new IOException("Record exists: " + destination);
        var partial = Path.Combine(folder, "." + Path.GetFileName(destination) + ".lanes-partial");
        File.WriteAllText(partial, record.ToJsonString());
        File.Move(partial, destination);
        return destination;
    }

    /// <summary>Sub-agent and other session ids the record mentions, besides the main one.</summary>
    public static HashSet<string> RelatedSessionIds(Record record, string mainSessionId)
    {
        var ids = SharedSessionCopy.Uuids(Encoding.UTF8.GetString(record.Data));
        ids.Remove(mainSessionId.ToLowerInvariant());
        return ids;
    }
}

/// <summary>Copies the Code tab's sessions out of <c>~\.claude</c> when an account stops sharing it.</summary>
public static class SharedSessionCopy
{
    static readonly Regex UuidPattern = new("(?<![0-9A-Fa-f-])[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}(?![0-9A-Fa-f-])", RegexOptions.Compiled);

    public static HashSet<string> Uuids(string text) => UuidPattern.Matches(text).Select(m => m.Value.ToLowerInvariant()).ToHashSet();

    public static HashSet<string> SessionIds(string dataDirectory)
    {
        var root = Path.Combine(dataDirectory, DesktopSessionHandoff.RecordsFolderName);
        var ids = new HashSet<string>();
        if (!Directory.Exists(root)) return ids;
        try
        {
            foreach (var file in Directory.EnumerateFiles(root, "*.json", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Hidden }).Take(DesktopSessionHandoff.MaxRecordCount))
            {
                if (new FileInfo(file).Length > 1 << 20) continue;
                ids.UnionWith(Uuids(File.ReadAllText(file)));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return ids;
    }

    public static List<SessionHandoff> Plan(ISet<string> sessionIds, string sharedProjects, string targetProjects)
    {
        var items = new List<SessionHandoff>();
        if (sessionIds.Count == 0 || WindowsPath.Same(sharedProjects, targetProjects) || !Directory.Exists(sharedProjects)) return items;
        foreach (var folder in ClaudeCodeSessionList.SafeDirectories(sharedProjects).Order(StringComparer.Ordinal))
        {
            foreach (var file in ClaudeCodeSessionList.SafeFiles(folder, "*.jsonl").Order(StringComparer.Ordinal))
            {
                var id = Path.GetFileNameWithoutExtension(file);
                if (!sessionIds.Contains(id.ToLowerInvariant())) continue;
                if (SessionHandoff.Create(id, Path.GetFileName(folder), sharedProjects, targetProjects) is not { } h) continue;
                if (File.Exists(h.DestinationFile) || Directory.Exists(h.DestinationFolder)) continue;
                items.Add(h);
            }
        }
        return items;
    }
}

/// <summary>A session move between accounts, kept so it can be undone.</summary>
public sealed record SessionMove(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("date")] DateTimeOffset Date,
    [property: JsonPropertyName("sourceID")] string SourceId,
    [property: JsonPropertyName("targetID")] string TargetId,
    [property: JsonPropertyName("project")] string Project,
    [property: JsonPropertyName("title")] string? Title,
    [property: JsonPropertyName("addedToCodeTab")] bool AddedToCodeTab,
    [property: JsonPropertyName("created")] List<string> Created)
{
    /// <summary>The files Lanes made that lie inside the given folders. Undo removes only these.</summary>
    public List<string> RemovablePaths(IEnumerable<string> allowedRoots)
    {
        var roots = allowedRoots.Select(r => WindowsPath.Normalize(r) + "\\").ToList();
        return Created.Where(path =>
        {
            if (path.Contains("\\..\\") || path.Contains("/../")) return false;
            var n = WindowsPath.Normalize(path);
            return roots.Any(r => n.StartsWith(r, StringComparison.Ordinal) && n.Length > r.Length);
        }).ToList();
    }
}

public sealed class SessionMoveLog
{
    public const int Limit = 20;
    public List<SessionMove> Moves { get; set; } = new();

    public void Add(SessionMove move)
    {
        Moves.RemoveAll(m => m.Id == move.Id);
        Moves.Insert(0, move);
        if (Moves.Count > Limit) Moves.RemoveRange(Limit, Moves.Count - Limit);
    }
}
