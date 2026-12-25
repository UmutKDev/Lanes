using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Lanes.Core;

/// <summary>
/// "Bitti Haberi": Claude Code tells Lanes when it finishes a reply or waits
/// for an approval. Lanes passes a small settings file with <c>--settings</c>
/// to the sessions it starts; the account's own settings are never touched.
/// The hook is <c>Lanes.exe --hook &lt;id&gt; done|waiting</c>: it reads none of
/// what Claude Code sends and drops one small event file for the running Lanes.
/// </summary>
public static class ClaudeCodeHooks
{
    public enum Kind { Done, Waiting }

    public const string HookSwitch = "--hook";
    public const string FolderName = "ClaudeCodeHooks";
    public const string EventsFolderName = "Events";
    public const string EventHeader = "lanes-event 1";
    public const int MaximumEventSize = 4096;

    public static string Folder(ProfilePaths paths) => WindowsPath.Join(paths.Root, FolderName);
    public static string EventsFolder(ProfilePaths paths) => WindowsPath.Join(Folder(paths), EventsFolderName);
    public static string SettingsFile(ProfilePaths paths, string profileId) => WindowsPath.Join(Folder(paths), $"settings-{profileId}.json");

    public static string KindName(Kind kind) => kind == Kind.Done ? "done" : "waiting";
    public static Kind? ParseKind(string? s) => s switch { "done" => Kind.Done, "waiting" => Kind.Waiting, _ => null };

    static readonly Regex IdPattern = new("^[A-Za-z0-9-]{1,64}$");
    public static bool IsValidId(string? id) => id != null && IdPattern.IsMatch(id);

    /// <summary>
    /// The hook command. Claude Code on Windows runs hooks through Git Bash
    /// or cmd; a double-quoted path with forward slashes works in both.
    /// </summary>
    public static string Command(string lanesExecutable, string profileId, Kind kind) =>
        $"\"{lanesExecutable.Replace('\\', '/')}\" {HookSwitch} {profileId} {KindName(kind)}";

    public static string Settings(string lanesExecutable, string profileId, ISet<Kind> kinds)
    {
        JsonObject Hook(Kind k) => new() { ["type"] = "command", ["command"] = Command(lanesExecutable, profileId, k), ["timeout"] = 10 };
        var hooks = new JsonObject();
        if (kinds.Contains(Kind.Done)) hooks["Stop"] = new JsonArray(new JsonObject { ["hooks"] = new JsonArray(Hook(Kind.Done)) });
        if (kinds.Contains(Kind.Waiting))
            hooks["Notification"] = new JsonArray(new JsonObject { ["matcher"] = "permission_prompt", ["hooks"] = new JsonArray(Hook(Kind.Waiting)) });
        return new JsonObject { ["hooks"] = hooks }.ToJsonString(new() { WriteIndented = true });
    }

    public sealed record Event(string ProfileId, Kind Kind, string? TerminalSession = null, string? TerminalProgram = null, string? ProjectPath = null)
    {
        /// <summary>The file's text. Lines: header, id, kind, Windows Terminal session, TERM_PROGRAM, project folder.</summary>
        public string Contents() => string.Join('\n', EventHeader, ProfileId, KindName(Kind), TerminalSession ?? "", TerminalProgram ?? "", ProjectPath ?? "") + "\n";

        /// <summary>Reads an event file. Every field is checked: any program of this user could drop a file there.</summary>
        public static Event? Parse(string contents)
        {
            if (contents.Length > MaximumEventSize) return null;
            var lines = contents.Replace("\r", "").Split('\n');
            if (lines.Length < 6 || lines[0] != EventHeader || !IsValidId(lines[1]) || ParseKind(lines[2]) is not { } kind) return null;
            var session = Guid.TryParse(lines[3], out var g) ? g.ToString() : null;
            var program = lines[4].Length is > 0 and <= 64 && lines[4].All(c => char.IsAsciiLetterOrDigit(c) || "._-".Contains(c)) ? lines[4] : null;
            var path = lines[5];
            var absolute = Regex.IsMatch(path, @"^([A-Za-z]:[\\/]|\\\\[^\\])") && path.Length <= 4096 && !path.Any(c => c == '\0' || char.IsControl(c));
            return new(lines[1], kind, session, program, absolute ? path : null);
        }
    }

    /// <summary>Writes an event file under a temporary name and renames it, so Lanes never reads half of one.</summary>
    public static bool WriteEvent(string eventsFolder, Event e, DateTimeOffset now, int pid)
    {
        if (!Directory.Exists(eventsFolder)) return false;
        var temp = Path.Combine(eventsFolder, $".{pid}.tmp");
        try
        {
            File.WriteAllText(temp, e.Contents());
            File.Move(temp, Path.Combine(eventsFolder, $"{now.ToUnixTimeMilliseconds()}-{pid}.event"), overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Takes every waiting event, oldest first, and deletes the files.</summary>
    public static List<Event> TakeEvents(string eventsFolder)
    {
        var events = new List<Event>();
        if (!Directory.Exists(eventsFolder)) return events;
        foreach (var file in Directory.EnumerateFiles(eventsFolder, "*.event").Order(StringComparer.Ordinal).Take(200))
        {
            try
            {
                if (new FileInfo(file).Length <= MaximumEventSize && Event.Parse(File.ReadAllText(file)) is { } e) events.Add(e);
                File.Delete(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return events;
    }

    /// <summary>The arguments of <c>--hook &lt;id&gt; &lt;kind&gt;</c>, when that is what Lanes was started with.</summary>
    public static (string Id, Kind Kind)? ParseHookArguments(IReadOnlyList<string> args)
    {
        var i = args.ToList().IndexOf(HookSwitch);
        if (i < 0 || i + 2 >= args.Count || !IsValidId(args[i + 1]) || ParseKind(args[i + 2]) is not { } kind) return null;
        return (args[i + 1], kind);
    }
}
