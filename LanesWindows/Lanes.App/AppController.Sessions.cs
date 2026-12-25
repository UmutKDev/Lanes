using Lanes.Core;

namespace Lanes.App;

sealed partial class AppController
{
    public sealed record SessionRow(Profile Profile, ClaudeCodeSessionList.Session Session, string? Title, string? ProjectPath);

    /// <summary>Claude Code sessions of every active account, newest first, with Code tab titles where the app has one.</summary>
    public List<SessionRow> Sessions(int limit = 300)
    {
        var rows = new List<SessionRow>();
        var pathCache = new Dictionary<string, string?>();
        foreach (var profile in Library.ActiveProfiles)
        {
            var titles = DesktopSessionHandoff.Titles(Paths.EffectiveDesktopDataDirectory(profile));
            foreach (var s in ClaudeCodeSessionList.Read(Paths.ProjectsDirectory(profile)).Sessions.Take(limit))
            {
                if (!pathCache.TryGetValue(s.ProjectFolderName, out var path))
                    pathCache[s.ProjectFolderName] = path = ClaudeCodeSessionList.ProjectPath(s.ProjectFolderName, FolderExists);
                rows.Add(new(profile, s, titles.GetValueOrDefault(s.Id.ToLowerInvariant()), path));
            }
        }
        return rows.OrderByDescending(r => r.Session.ModifiedAt).Take(limit).ToList();
    }

    public void ResumeSession(SessionRow row) =>
        OpenClaudeCode(row.Profile, row.ProjectPath, ["--resume", row.Session.Id], allowStandIn: false);

    /// <summary>
    /// Copies a session to another account: the transcript, and the Code tab
    /// record when the source app has one. The source keeps its copy. Returns
    /// an error text, or null.
    /// </summary>
    public string? MoveSession(SessionRow row, Profile target, bool continueInTerminal)
    {
        var handoff = SessionHandoff.Create(row.Session.Id, row.Session.ProjectFolderName, Paths.ProjectsDirectory(row.Profile), Paths.ProjectsDirectory(target));
        if (handoff == null) return L.S("Bu oturum taşınamaz.", "This session can't be moved.");
        var created = new List<string>();
        var existed = File.Exists(handoff.DestinationFile);
        if (!handoff.Copy(replaceEarlierPart: true) && !existed) return L.S("Oturum dosyası kopyalanamadı.", "Couldn't copy the session file.");
        if (!existed) created.Add(handoff.DestinationFile);
        if (!existed && Directory.Exists(handoff.DestinationFolder)) created.Add(handoff.DestinationFolder);

        var addedToCodeTab = false;
        var sourceData = Paths.EffectiveDesktopDataDirectory(row.Profile);
        var targetData = Paths.EffectiveDesktopDataDirectory(target);
        if (DesktopSessionHandoff.FindRecord(row.Session.Id, sourceData) is { } record
            && DesktopSessionHandoff.FindRecord(row.Session.Id, targetData) == null
            && DesktopSessionHandoff.RecordsFolder(targetData, DesktopAccount.ReadAccountUuid(Paths.DesktopConfigFile(target))) is { } folder)
        {
            try
            {
                var id = Guid.NewGuid();
                created.Add(DesktopSessionHandoff.Write(DesktopSessionHandoff.Transplant(record.Object, id, DateTimeOffset.Now), id, folder));
                addedToCodeTab = true;
            }
            catch (IOException) { }
        }
        Moves.Add(new SessionMove(Guid.NewGuid().ToString(), DateTimeOffset.Now, row.Profile.Id, target.Id, row.Session.ProjectFolderName, row.Title, addedToCodeTab, created));
        try { Json.WriteAtomic(DataFile("session-moves.json"), Moves); } catch (IOException) { }
        if (continueInTerminal) OpenClaudeCode(target, row.ProjectPath, SessionHandoff.ResumeArguments(row.Session.Id), allowStandIn: false);
        if (addedToCodeTab && IsRunning(target))
            Notify?.Invoke(target.Name, L.S("Oturum Code sekmesine eklendi. Görmek için bu hesabın Claude'unu yeniden başlat.",
                "The session was added to the Code tab. Restart this account's Claude to see it."), null);
        Changed?.Invoke();
        return null;
    }

    /// <summary>Removes what a move created, and only that.</summary>
    public void UndoMove(SessionMove move)
    {
        if (Library.Find(move.TargetId) is not { } target) return;
        var roots = new[] { Paths.ProjectsDirectory(target), WindowsPath.Join(Paths.EffectiveDesktopDataDirectory(target), DesktopSessionHandoff.RecordsFolderName) };
        foreach (var path in move.RemovablePaths(roots))
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
                else if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        Moves.Moves.RemoveAll(m => m.Id == move.Id);
        try { Json.WriteAtomic(DataFile("session-moves.json"), Moves); } catch (IOException) { }
        Changed?.Invoke();
    }
}
