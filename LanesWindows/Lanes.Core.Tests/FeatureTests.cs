using System.Text.Json;
using System.Text.Json.Nodes;
using Lanes.Core;

public class LinkTests
{
    static ProfileLibrary Library(out Profile main, out Profile work, out Profile client)
    {
        main = new Profile { Id = "main", Name = "Ana", IsDefault = true };
        work = new Profile { Id = "work", Name = "İş" };
        client = new Profile { Id = "client", Name = "Müşteri", AccountClass = "client" };
        var lib = new ProfileLibrary();
        lib.Profiles.AddRange([main, work, client]);
        return lib;
    }

    [Theory]
    [InlineData("claude://login?token=x", LinkClass.SignIn)]
    [InlineData("claude://claude.ai/magic-link#abc", LinkClass.SignIn)]
    [InlineData("claude://mcp-auth-callback?code=1", LinkClass.OAuthCallback)]
    [InlineData("claude://new?q=hi", LinkClass.Routable)]
    [InlineData("claude://code/new?folder=x", LinkClass.Routable)]
    [InlineData("claude://code/whatever", LinkClass.Unknown)]
    [InlineData("https://claude.ai/new", LinkClass.Routable)]
    [InlineData("claude://claude.ai/chat/abc", LinkClass.Routable)]
    [InlineData("claude://claude.ai/project/abc", LinkClass.Routable)]
    [InlineData("claude://claude.ai/chat", LinkClass.Unknown)]
    public void ClassifiesLinks(string url, LinkClass expected) => Assert.Equal(expected, ClaudeLink.Parse(url)!.Class);

    [Fact]
    public void RejectsOtherHosts()
    {
        Assert.Null(ClaudeLink.Parse("https://evil.example/new"));
        Assert.Null(ClaudeLink.Parse("file:///C:/x"));
    }

    [Fact]
    public void ReadsResumeSession() => Assert.Equal("abc", ClaudeLink.Parse("claude://resume?session=abc")!.SessionId);

    [Fact]
    public void FrontmostFallsBackToMainAccountNotPlainClaude()
    {
        var lib = Library(out var main, out _, out _);
        var (p, reason) = new LinkRules().Decide(LinkKind.NewChat, null, DateTime.Now, null, lib);
        Assert.Same(main, p);
        Assert.Equal(LinkReasonKind.DefaultAccount, reason.Kind);
    }

    [Fact]
    public void RuleBeatsKindAndSkipsArchived()
    {
        var lib = Library(out _, out var work, out var client);
        var rules = new LinkRules { ByKind = { [LinkKind.Code] = work.Id } };
        rules.Rules.Add(new LinkRule { Name = "Slack", SourceApps = ["Slack.exe"], TargetProfileId = client.Id });
        Assert.Same(client, rules.Decide(LinkKind.Code, "slack.EXE", DateTime.Now, null, lib).Profile);
        Assert.Same(work, rules.Decide(LinkKind.Code, "chrome.exe", DateTime.Now, null, lib).Profile);
        Assert.Equal("Slack", rules.Decide(LinkKind.Code, "slack.exe", DateTime.Now, null, lib).Reason.RuleName);
        Assert.Equal("SLACK", rules.Decide(LinkKind.Code, "slack.exe", DateTime.Now, null, lib, rule => rule.Name.ToUpperInvariant()).Reason.RuleName);
        client.IsArchived = true;
        Assert.Same(work, rules.Decide(LinkKind.Code, "slack.exe", DateTime.Now, null, lib).Profile);
    }

    [Fact]
    public void OldLinksLeaveTheFileWhenItIsRead()
    {
        var file = Path.Combine(Directory.CreateTempSubdirectory().FullName, "link-log.json");
        var now = DateTimeOffset.Now;
        var log = new LinkLog { Entries = { new LinkLogEntry("new", "Code", now.AddDays(-1), ""), new LinkLogEntry("old", "Code", now.AddDays(-31), "") } };
        log.Save(file);
        Assert.Equal("new", Assert.Single(LinkLog.Load(file, now).Entries).Id);
        Assert.DoesNotContain("old", File.ReadAllText(file));
        Assert.False(log.Prune(now.AddDays(-2)));
        Assert.True(log.Prune(now));
    }

    [Fact]
    public void KindOfAnArchivedAccountFollowsTheGeneralRule()
    {
        var lib = Library(out var main, out var work, out var client);
        var rules = new LinkRules { FallbackProfileId = client.Id, ByKind = { [LinkKind.Cowork] = work.Id } };
        work.IsArchived = true;
        var (account, reason) = rules.Decide(LinkKind.Cowork, null, DateTime.Now, main.Id, lib);
        Assert.Same(client, account);
        Assert.Equal(LinkReasonKind.Fallback, reason.Kind);
        client.IsArchived = true;
        Assert.Same(main, rules.Decide(LinkKind.Cowork, null, DateTime.Now, main.Id, lib).Profile);
    }

    [Fact]
    public void FlowGoesToStarterWithinTenMinutes()
    {
        var lib = Library(out var main, out var work, out _);
        var now = new DateTime(2026, 12, 25, 10, 0, 0);
        Assert.Same(work, LinkRules.FlowTarget(work.Id, now.AddMinutes(-9), now, lib).Profile);
        Assert.Same(main, LinkRules.FlowTarget(work.Id, now.AddMinutes(-11), now, lib).Profile);
    }

    [Fact]
    public void TimeWindowCrossesMidnight()
    {
        var w = new LinkTimeWindow { StartMinute = 22 * 60, EndMinute = 6 * 60 };
        Assert.True(w.Contains(new DateTime(2026, 12, 25, 23, 0, 0)));
        Assert.True(w.Contains(new DateTime(2026, 12, 25, 5, 0, 0)));
        Assert.False(w.Contains(new DateTime(2026, 12, 25, 12, 0, 0)));
    }

    [Theory]
    [InlineData("slack.exe", "slack.exe")]
    [InlineData("  Slack , outlook.exe;", "slack.exe|outlook.exe")]
    [InlineData("slack.exe Outlook.EXE", "slack.exe|outlook.exe")]
    [InlineData(@"""C:\Program Files\Mozilla Firefox\firefox.exe""", "firefox.exe")]
    [InlineData("SLACK.EXE, slack", "slack.exe")]
    [InlineData(" , ", "")]
    public void ReadsTypedPrograms(string typed, string expected) => Assert.Equal(expected, string.Join('|', LinkRule.ReadPrograms(typed)));

    [Fact]
    public void TypedNamesCanStandForOtherPrograms() =>
        Assert.Equal(["ms-teams.exe", "slack.exe", "teams.exe"], LinkRule.ReadPrograms("Teams, Slack, teams.exe", name => name == "teams" ? "ms-teams.exe" : null));

    [Fact]
    public void PruneDropsDeletedTargets()
    {
        var rules = new LinkRules { FallbackProfileId = "gone", ByKind = { [LinkKind.Cowork] = "gone" } };
        rules.Rules.Add(new LinkRule { TargetProfileId = "gone" });
        rules.Prune(new HashSet<string> { "main" });
        Assert.Null(rules.FallbackProfileId);
        Assert.Empty(rules.ByKind);
        Assert.Empty(rules.Rules);
    }
}

public class SceneAndLimitTests
{
    [Fact]
    public void ScheduleIsDueOnceWithinTwoHours()
    {
        var s = new SceneSchedule { MinuteOfDay = 9 * 60 };
        var day = new DateTime(2026, 12, 25);
        Assert.False(s.IsDue(day.AddHours(8.9), null));
        Assert.True(s.IsDue(day.AddHours(9.5), null));
        Assert.False(s.IsDue(day.AddHours(9.5), day.AddHours(9.1)));
        Assert.False(s.IsDue(day.AddHours(11.5), null));
    }

    [Fact]
    public void ScheduleHonoursSwiftWeekdays()
    {
        var friday = new DateTime(2026, 12, 25); // Friday = 6 in Swift numbering
        Assert.Equal(6, CoreText.Weekday(friday));
        var s = new SceneSchedule { MinuteOfDay = 60, Weekdays = [2] };
        Assert.Null(s.Occurrence(friday));
    }

    [Fact]
    public void ScheduleKnowsItsNextTime()
    {
        var friday = new DateTime(2026, 12, 25);
        var daily = new SceneSchedule { MinuteOfDay = 9 * 60 };
        Assert.Equal(friday.AddHours(9), daily.Next(friday.AddHours(8)));
        Assert.Equal(friday.AddDays(1).AddHours(9), daily.Next(friday.AddHours(9)));
        var weekdays = new SceneSchedule { MinuteOfDay = 9 * 60, Weekdays = [2, 3, 4, 5, 6] };
        Assert.Equal(friday.AddDays(3).AddHours(9), weekdays.Next(friday.AddHours(10)));
        var fridays = new SceneSchedule { MinuteOfDay = 9 * 60, Weekdays = [6] };
        Assert.Equal(friday.AddDays(7).AddHours(9), fridays.Next(friday.AddHours(10)));
    }

    [Fact]
    public void ScenesMoveWithinTheirList()
    {
        var lib = new ProfileLibrary();
        foreach (var id in new[] { "a", "b", "c" }) lib.AddScene(new ProfileScene { Id = id });
        lib.MoveScene("c", 0);
        Assert.Equal(["c", "a", "b"], lib.Scenes.Select(s => s.Id));
        lib.MoveScene("c", 9);
        Assert.Equal(["a", "b", "c"], lib.Scenes.Select(s => s.Id));
        Assert.Throws<ProfileStoreException>(() => lib.MoveScene("x", 0));
    }

    [Fact]
    public void SceneCopyKeepsUnknownFieldsAndIsIndependent()
    {
        var scene = JsonSerializer.Deserialize<ProfileScene>("""{"id":"s","name":"Sabah","profileIDs":["a"],"later":{"x":1},"schedule":{"minuteOfDay":540,"weekdays":[2]}}""", ProfileJson.Options)!;
        var copy = scene.Clone();
        copy.ProfileIds.Add("b");
        copy.Schedule!.Weekdays.Clear();
        Assert.Equal(["a"], scene.ProfileIds);
        Assert.Equal([2], scene.Schedule!.Weekdays);
        Assert.Contains("\"later\"", JsonSerializer.Serialize(copy, ProfileJson.Options));
    }

    [Fact]
    public void ScenesRoundTripAndArePrunedOnRemove()
    {
        var lib = new ProfileLibrary();
        var a = new Profile { Id = "a", IsDefault = true };
        var b = new Profile { Id = "b" };
        lib.Profiles.AddRange([a, b]);
        lib.AddScene(new ProfileScene { Id = "s", Name = "Sabah", ProfileIds = ["a", "b"] });
        var json = JsonSerializer.Serialize(lib, ProfileJson.Options);
        Assert.Contains("\"scenes\"", json);
        var back = JsonSerializer.Deserialize<ProfileLibrary>(json, ProfileJson.Options)!;
        Assert.Equal(["a", "b"], back.FindScene("s")!.ProfileIds);
        back.Remove("b");
        Assert.Equal(["a"], back.FindScene("s")!.ProfileIds);
    }

    [Fact]
    public void StandInSkipsMainAndRestingAccounts()
    {
        var now = DateTimeOffset.UtcNow;
        var lib = new ProfileLibrary();
        var main = new Profile { Id = "m", IsDefault = true };
        var a = new Profile { Id = "a", LimitedUntil = now.AddHours(1) };
        var b = new Profile { Id = "b", LimitedUntil = now.AddHours(1) };
        var c = new Profile { Id = "c" };
        lib.Profiles.AddRange([main, a, b, c]);
        Assert.Same(c, LimitWatch.StandIn(a, lib, now));
        Assert.Null(LimitWatch.StandIn(c, lib, now));
        Assert.Same(c, LimitWatch.Effective(a, lib, now));
    }

    [Fact]
    public void UntilRoundsUpToMinute()
    {
        var now = new DateTimeOffset(2026, 12, 25, 10, 0, 30, TimeSpan.Zero);
        Assert.Equal(new DateTimeOffset(2026, 12, 25, 11, 1, 0, TimeSpan.Zero), LimitWatch.Until(1, now));
    }

    [Fact]
    public void FolderAndEmailChecks()
    {
        var p = new Profile { AllowedFolders = [@"C:\Work"], ExpectedEmailDomains = ["@acme.com"] };
        Assert.True(p.AllowsFolder(@"C:\work\app"));
        Assert.False(p.AllowsFolder(@"C:\Workshop"));
        Assert.True(p.ExpectsEmail("me@ACME.com"));
        Assert.False(p.ExpectsEmail("me@other.com"));
    }
}

public class TimeAndSearchTests
{
    [Fact]
    public void FrontTimeSplitsAcrossMidnight()
    {
        var log = new FrontTimeLog();
        log.Record("a", new DateTime(2026, 12, 24, 23, 30, 0), new DateTime(2026, 12, 25, 0, 30, 0));
        Assert.Equal(1800, log.Seconds("a", new DateTime(2026, 12, 24)), 0);
        Assert.Equal(1800, log.Seconds("a", new DateTime(2026, 12, 25)), 0);
    }

    [Fact]
    public void TimesheetWeekStartsMondayAndCsvIsSafe()
    {
        Assert.Equal(new DateTime(2026, 12, 21), Timesheet.WeekStartContaining(new DateTime(2026, 12, 25)));
        var front = new FrontTimeLog();
        front.Record("a", new DateTime(2026, 12, 22, 9, 0, 0), new DateTime(2026, 12, 22, 10, 0, 0));
        var sheet = new Timesheet(new DateTime(2026, 12, 21), [("a", "=cmd")], front, new ProjectTimeLog(), f => f, today: new DateTime(2026, 12, 25));
        Assert.Single(sheet.UsedAccounts);
        Assert.DoesNotContain("\n=cmd", sheet.Csv());
        Assert.Contains("'=cmd,,", sheet.Csv());
        // Excel splits by the list separator of the computer's region, which is a semicolon in Turkish.
        Assert.Contains("'=cmd;;", sheet.Csv(';'));
        Assert.DoesNotContain(",", sheet.Csv(';'));
    }

    [Theory]
    [InlineData("İstanbul", "istanbul")]
    [InlineData("IŞIK", "isik")]
    [InlineData("Müşteri", "musteri")]
    public void FoldsTurkish(string input, string expected) => Assert.Equal(expected, SearchText.Fold(input));

    [Fact]
    public void FuzzyPrefersPrefix()
    {
        Assert.Null(FuzzyMatch.Score("xyz", "Müşteri"));
        Assert.True(FuzzyMatch.Score("mus", "Müşteri") > FuzzyMatch.Score("mus", "Ana müşteriler sayfası"));
    }

    [Theory]
    [InlineData("müş", "Müşteri", "0,1,2")]
    [InlineData("mus", "Eski müşteri", "5,6,7")]
    [InlineData("isl", "\U0001F600 \u0130\u015Fler", "3,4,5")]
    [InlineData("os", "odeme-servisi", "0,6")]
    [InlineData("katalog iş", "İş, katalog", "0,1,4,5,6,7,8,9,10")]
    [InlineData("xyz", "Müşteri", "")]
    public void FuzzyFindsTheLetters(string query, string text, string expected) =>
        Assert.Equal(expected, string.Join(',', FuzzyMatch.Positions(query, text)));

    [Fact]
    public void WholePiecesOnlyWhenNotLoose() => Assert.Empty(FuzzyMatch.Positions("os", "odeme-servisi", loose: false));

    [Fact]
    public void ShortcutsNeedModifierExceptFunctionKeys()
    {
        Assert.False(new KeyShortcut(0x41, ShortcutModifiers.Shift, "A").IsAllowed);
        Assert.True(new KeyShortcut(0x41, ShortcutModifiers.Control | ShortcutModifiers.Alt, "A").IsAllowed);
        Assert.True(new KeyShortcut(0x70, 0, "F1").IsAllowed);
    }

    [Fact]
    public void ShortcutConflictsAreRefused()
    {
        var b = ShortcutBindings.Defaults();
        var panel = b.For(ShortcutTarget.Panel)!;
        Assert.Throws<ShortcutConflictException>(() => b.Set(panel, ShortcutTarget.Profile("x")));
    }

    [Fact]
    public void CycleWrapsAround()
    {
        var order = new[] { "a", "b", "c" };
        var open = new HashSet<string> { "a", "c" };
        Assert.Equal("a", AccountCycle.Target("c", open, order, true));
        Assert.Equal("c", AccountCycle.Target("a", open, order, false));
    }

    [Fact]
    public void WorktreeNames()
    {
        Assert.True(WorktreePlan.IsValidBranchName("feature/x"));
        Assert.False(WorktreePlan.IsValidBranchName("bad..name"));
        Assert.StartsWith("lanes/musteri-", WorktreePlan.SuggestedBranch("Müşteri", new DateTime(2026, 12, 25)));
    }
}

public class SessionTests
{
    [Fact]
    public void ProjectPathIsRebuiltFromExistingFolders()
    {
        string[] existing = [@"C:\Users", @"C:\Users\u", @"C:\Users\u\my", @"C:\Users\u\my app", @"C:\Users\u\my app\web.site", @"C:\Users\u\Müşteri işleri", @"C:\Users\u\Müşteri işleri\ödeme"];
        IEnumerable<string> Folders(string path) => existing.Where(f => f.LastIndexOf('\\') is var cut && (cut == 2 ? f[..3] : f[..cut]).Equals(path, StringComparison.OrdinalIgnoreCase)).Select(WindowsPath.FileName);
        Assert.Equal(@"C:\Users\u\my app\web.site", ClaudeCodeSessionList.ProjectPath("C--Users-u-my-app-web-site", Folders));
        Assert.Equal(@"C:\Users\u\my app", ClaudeCodeSessionList.ProjectPath("c--users-u-my-app", Folders));
        Assert.Equal(@"C:\Users\u\Müşteri işleri\ödeme", ClaudeCodeSessionList.ProjectPath(ClaudeCodeSessionList.FolderName(@"C:\Users\u\Müşteri işleri\ödeme"), Folders));
        Assert.Equal(@"C:\", ClaudeCodeSessionList.ProjectPath("C--", Folders));
        Assert.Null(ClaudeCodeSessionList.ProjectPath("C--Nope", Folders));
        Assert.Null(ClaudeCodeSessionList.ProjectPath("C--Users-u-my-app-gone", Folders));
        Assert.Equal("C--Users-u-my-app", ClaudeCodeSessionList.FolderName(@"C:\Users\u\my app"));
    }

    [Fact]
    public void HandoffRefusesPathTricks()
    {
        Assert.Null(SessionHandoff.Create("..", "x", @"C:\a", @"C:\b"));
        Assert.Null(SessionHandoff.Create("id", @"x\..\y", @"C:\a", @"C:\b"));
        Assert.Null(SessionHandoff.Create("id", "x", @"C:\a", @"c:\A"));
        Assert.Equal(["--resume", "s", "--fork-session"], SessionHandoff.ResumeArguments("s"));
    }

    [Fact]
    public void HandoffCopiesAndDetectsEarlierPart()
    {
        var root = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var from = Path.Combine(root, "from", "proj");
            Directory.CreateDirectory(from);
            File.WriteAllText(Path.Combine(from, "s1.jsonl"), "line1\n");
            var h = new SessionHandoff(Path.Combine(from, "s1.jsonl"), Path.Combine(from, "s1"),
                Path.Combine(root, "to", "proj", "s1.jsonl"), Path.Combine(root, "to", "proj", "s1"));
            Assert.True(h.Copy());
            Assert.False(h.Copy());
            File.AppendAllText(h.SourceFile, "line2\n");
            Assert.True(SessionHandoff.IsEarlierPart(h.DestinationFile, h.SourceFile));
            Assert.True(h.Copy(replaceEarlierPart: true));
            Assert.Equal("line1\nline2\n", File.ReadAllText(h.DestinationFile));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void TransplantDropsAccountKeys()
    {
        var record = new JsonObject
        {
            ["sessionId"] = "local_old", ["cliSessionId"] = "abc", ["title"] = "T",
            ["enabledMcpTools"] = new JsonArray("x"), ["remoteMcpServersConfig"] = new JsonArray("y"),
            ["interruptedAwaitingPerson"] = true, ["isStarred"] = true, ["isArchived"] = true,
        };
        var id = Guid.NewGuid();
        var copy = DesktopSessionHandoff.Transplant(record, id, DateTimeOffset.UnixEpoch.AddSeconds(5));
        Assert.False(copy.ContainsKey("enabledMcpTools"));
        Assert.Empty(copy["remoteMcpServersConfig"]!.AsArray());
        Assert.Null(copy["interruptedAwaitingPerson"]);
        Assert.False(copy.ContainsKey("isStarred"));
        Assert.Equal("local_" + id, copy["sessionId"]!.GetValue<string>());
        Assert.Equal(5000, copy["lastActivityAt"]!.GetValue<long>());
        Assert.Equal("local_old", record["sessionId"]!.GetValue<string>());
    }

    [Fact]
    public void MoveUndoOnlyTouchesAllowedRoots()
    {
        var move = new SessionMove("1", DateTimeOffset.Now, "a", "b", "p", null, false,
            [@"C:\Data\B\projects\p\s.jsonl", @"C:\Windows\x", @"C:\Data\B\..\..\Windows\y"]);
        Assert.Equal([@"C:\Data\B\projects\p\s.jsonl"], move.RemovablePaths([@"C:\Data\B"]));
        Assert.Empty(move.RemovableRecords([@"C:\Data\B\claude-code-sessions"]));
    }

    [Fact]
    public void FindsTheRecordOfACopyAfterTheDataMoved()
    {
        var move = new SessionMove("1", DateTimeOffset.Now, "a", "b", "p", null, true,
            [@"C:\U\.claude\projects\p\s.jsonl", @"C:\U\Roaming\Claude\claude-code-sessions\acc\org\local_1.json", @"C:\U\Roaming\Claude\claude-code-sessions\..\x.json"]);
        Assert.Equal([@"C:\U\Local\Claude-Data\f\claude-code-sessions\acc\org\local_1.json", @"C:\U\Roaming\Claude\claude-code-sessions\acc\org\local_1.json"],
            move.RemovableRecords([@"C:\U\Local\Claude-Data\f\claude-code-sessions", @"C:\U\Roaming\Claude\claude-code-sessions"]));
        Assert.Equal([@"C:\U\.claude\projects\p\s.jsonl"], move.RemovablePaths([@"C:\U\.claude\projects"]));
    }

    [Fact]
    public void ReadsAccountIds()
    {
        var cc = ClaudeCodeAccount.Parse("""{"oauthAccount":{"emailAddress":"a@b.co","accountUuid":"6F9619FF-8B86-D011-B42D-00C04FC964FF"}}""");
        Assert.Equal("a@b.co", cc!.Email);
        var desktop = DesktopAccount.ParseAccountUuid("""{"lastKnownAccountUuid":"6f9619ff-8b86-d011-b42d-00c04fc964ff"}""");
        Assert.Equal(AccountMatch.Same, AccountMatcher.Compare(cc.AccountUuid, desktop));
        Assert.Null(ClaudeCodeAccount.Parse("not json"));
    }
}
