using Lanes.Core;

namespace Lanes.App;

sealed partial class AppController
{
    /// <param name="Sharing">Every account that uses the same Claude Code folder, <paramref name="Profile"/> among them. Nearly always it is the only one.</param>
    public sealed record SessionRow(Profile Profile, ClaudeCodeSessionList.Session Session, string? Title, string? ProjectPath, IReadOnlyList<Profile> Sharing)
    {
        public bool IsOf(string accountId) => Sharing.Any(p => p.Id == accountId);
    }

    readonly object sessionsLock = new();
    List<SessionRow>? sessionsRead;
    DateTime sessionsFrom;

    /// <summary>
    /// Claude Code sessions of every active account, newest first, with Code tab titles where the
    /// app has one. They are read from the disk at most every ten seconds.
    /// </summary>
    /// <param name="of">Only the sessions of this account.</param>
    public List<SessionRow> Sessions(int limit = 300, string? of = null)
    {
        lock (sessionsLock)
        {
            if (sessionsRead == null || DateTime.Now - sessionsFrom > TimeSpan.FromSeconds(10) || DateTime.Now < sessionsFrom)
            {
                sessionsRead = ReadSessions();
                sessionsFrom = DateTime.Now;
            }
            return sessionsRead.Where(r => of == null || r.IsOf(of)).Take(limit).ToList();
        }
    }

    /// <summary>The next look at the sessions reads them again.</summary>
    public void ForgetSessions() { lock (sessionsLock) sessionsRead = null; }

    List<SessionRow> ReadSessions()
    {
        var rows = new List<SessionRow>();
        foreach (var (projects, sharing) in ProjectFolders())
        {
            var titles = sharing.Select(p => (Account: p, Titles: DesktopSessionHandoff.Titles(Paths.EffectiveDesktopDataDirectory(p)))).ToList();
            foreach (var session in ClaudeCodeSessionList.Read(projects).Sessions)
            {
                var id = session.Id.ToLowerInvariant();
                // In a shared folder the session belongs to the account whose app knows it.
                var known = titles.FirstOrDefault(t => t.Titles.ContainsKey(id));
                rows.Add(new(known.Account ?? sharing[0], session, known.Titles?.GetValueOrDefault(id), ProjectPath(session.ProjectFolderName), sharing));
            }
        }
        return rows.OrderByDescending(r => r.Session.ModifiedAt).ToList();
    }

    /// <summary>The active accounts by the Claude Code folder they use, so that a shared one is read once. The main account comes first.</summary>
    List<(string Projects, List<Profile> Sharing)> ProjectFolders() => Library.ActiveProfiles
        .GroupBy(Paths.ProjectsDirectory, StringComparer.OrdinalIgnoreCase).Select(g => (g.Key, g.OrderByDescending(p => p.IsDefault).ToList())).ToList();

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
        if (handoff == null || !File.Exists(handoff.SourceFile)) return L.S("Bu oturum kopyalanamaz. Dosyası silinmiş olabilir.", "This session can't be copied. Its file may be gone.");
        var created = new List<string>();
        var existed = File.Exists(handoff.DestinationFile);
        // A copy that has all of this session, and perhaps more, needs no new one.
        if (!handoff.Copy(replaceEarlierPart: true) && !(existed && SessionHandoff.IsEarlierPart(handoff.SourceFile, handoff.DestinationFile)))
            return existed && !SessionHandoff.IsEarlierPart(handoff.DestinationFile, handoff.SourceFile)
                ? L.S($"Oturum {Format.Account(target.Name, "ında")} ayrıca sürdürülmüş. O kopyanın üzerine yazılmadı.", $"This session went on separately in {target.Name}. That copy wasn't overwritten.")
                : L.S("Dosyası yazılamadı. Diskte boş yer olduğundan emin ol, sonra yeniden dene.", "Its file couldn't be written. Make sure the disk has room, then try again.");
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
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        // Nothing new, nothing to undo.
        if (created.Count > 0) Moves.Add(new SessionMove(Guid.NewGuid().ToString(), DateTimeOffset.Now, row.Profile.Id, target.Id, row.Session.ProjectFolderName, row.Title, addedToCodeTab, created));
        try { Json.WriteAtomic(DataFile("session-moves.json"), Moves); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        ForgetSessions();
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
        var records = Paths.DesktopDataPlaces(target).Select(place => WindowsPath.Join(place, DesktopSessionHandoff.RecordsFolderName)).ToList();
        foreach (var path in move.RemovablePaths([Paths.ProjectsDirectory(target)]).Concat(move.RemovableRecords(records)))
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
                else if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        Moves.Moves.RemoveAll(m => m.Id == move.Id);
        ForgetSessions();
        try { Json.WriteAtomic(DataFile("session-moves.json"), Moves); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        Changed?.Invoke();
    }
}
