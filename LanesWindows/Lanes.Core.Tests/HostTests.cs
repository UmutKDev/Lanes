using System.Text;
using System.Text.Json.Nodes;
using Lanes.Core;

public class HookTests
{
    [Fact]
    public void SettingsUseForwardSlashesAndBothHooks()
    {
        var json = JsonNode.Parse(ClaudeCodeHooks.Settings(@"C:\Users\u\Lanes\Lanes.exe", "abc-1", new HashSet<ClaudeCodeHooks.Kind> { ClaudeCodeHooks.Kind.Done, ClaudeCodeHooks.Kind.Waiting }))!;
        Assert.Equal("\"C:/Users/u/Lanes/Lanes.exe\" --hook abc-1 done", json["hooks"]!["Stop"]![0]!["hooks"]![0]!["command"]!.GetValue<string>());
        Assert.Equal("permission_prompt", json["hooks"]!["Notification"]![0]!["matcher"]!.GetValue<string>());
    }

    [Fact]
    public void EventsRoundTripAndBadFieldsAreDropped()
    {
        var e = new ClaudeCodeHooks.Event("abc-1", ClaudeCodeHooks.Kind.Waiting, Guid.Empty.ToString(), "vscode", @"C:\proj");
        Assert.Equal(e, ClaudeCodeHooks.Event.Parse(e.Contents()));
        var bad = ClaudeCodeHooks.Event.Parse("lanes-event 1\nabc\ndone\nnot-a-guid\nbad prog!\nrelative\\path\n")!;
        Assert.Null(bad.TerminalSession);
        Assert.Null(bad.TerminalProgram);
        Assert.Null(bad.ProjectPath);
        Assert.Null(ClaudeCodeHooks.Event.Parse("lanes-event 1\n../x\ndone\n\n\n\n"));
    }

    [Fact]
    public void WritesAndTakesEvents()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            Assert.True(ClaudeCodeHooks.WriteEvent(dir, new("a", ClaudeCodeHooks.Kind.Done), DateTimeOffset.UnixEpoch, 1));
            Assert.True(ClaudeCodeHooks.WriteEvent(dir, new("b", ClaudeCodeHooks.Kind.Waiting), DateTimeOffset.UnixEpoch.AddSeconds(1), 2));
            var events = ClaudeCodeHooks.TakeEvents(dir);
            Assert.Equal(["a", "b"], events.Select(x => x.ProfileId));
            Assert.Empty(Directory.GetFiles(dir));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void ParsesHookArguments()
    {
        Assert.Equal(("x1", ClaudeCodeHooks.Kind.Done), ClaudeCodeHooks.ParseHookArguments(["--hook", "x1", "done"]));
        Assert.Null(ClaudeCodeHooks.ParseHookArguments(["--hook", "x1", "rm"]));
    }
}

public class BrowserHostTests
{
    sealed class MemoryVault : BrowserHost.IVault
    {
        public readonly Dictionary<string, string> Items = new();
        public string? Read(string a) => Items.GetValueOrDefault(a);
        public void Write(string a, string v) => Items[a] = v;
        public void Delete(string a) => Items.Remove(a);
    }

    static JsonObject Send(JsonObject message, MemoryVault vault, List<string>? opened = null) =>
        BrowserHost.Handle(message, BrowserHost.DevelopmentExtensionId, vault, () => new JsonObject { ["accounts"] = new JsonArray() }, u => { opened?.Add(u); return true; }, "1.0");

    [Fact]
    public void FramesRoundTrip()
    {
        var stream = new MemoryStream(BrowserHost.Frame("{\"type\":\"hello\"}"));
        Assert.Equal("{\"type\":\"hello\"}", BrowserHost.ReadMessage(stream));
        Assert.Null(BrowserHost.ReadMessage(stream));
        var huge = new MemoryStream([0xFF, 0xFF, 0xFF, 0x7F]);
        Assert.Throws<InvalidDataException>(() => BrowserHost.ReadMessage(huge));
    }

    [Fact]
    public void VaultMessagesAreScopedToTheExtension()
    {
        var vault = new MemoryVault();
        Assert.True(Send(new() { ["type"] = "vaultSet", ["key"] = "session.a1", ["value"] = "v" }, vault)["ok"]!.GetValue<bool>());
        Assert.Equal("v", vault.Items[BrowserHost.DevelopmentExtensionId + "/session.a1"]);
        Assert.Equal("v", Send(new() { ["type"] = "vaultGet", ["key"] = "session.a1" }, vault)["value"]!.GetValue<string>());
        Assert.False(Send(new() { ["type"] = "vaultGet", ["key"] = "../x" }, vault)["ok"]!.GetValue<bool>());
        Send(new() { ["type"] = "vaultDelete", ["key"] = "session.a1" }, vault);
        Assert.Empty(vault.Items);
        Assert.False(Send(new() { ["type"] = "vaultSet", ["key"] = "session.a", ["value"] = new string('x', 600_000) }, vault)["ok"]!.GetValue<bool>());
    }

    [Fact]
    public void HelloAndOpen()
    {
        var opened = new List<string>();
        var hello = Send(new() { ["type"] = "hello" }, new MemoryVault());
        Assert.True(hello["keychain"]!.GetValue<bool>());
        Send(new() { ["type"] = "openLanes", ["account"] = "İş" }, new MemoryVault(), opened);
        Assert.Equal("lanes://open?account=%C4%B0%C5%9F", opened.Single());
        Assert.Equal(new LanesUrl("open", "İş", null), LanesUrl.Parse(opened.Single()));
        Assert.Equal(new LanesUrl("show", null, "integrations"), LanesUrl.Parse(BrowserHost.LanesUrl(null)));
    }

    [Fact]
    public void ExtensionIdsAndManifest()
    {
        Assert.Equal(BrowserHost.DevelopmentExtensionId, BrowserHost.ExtensionId("chrome-extension://gfddmgggahfmohadmaohjddpkhfnfaeg/"));
        Assert.Null(BrowserHost.ExtensionId("chrome-extension://zzzz/"));
        var manifest = JsonNode.Parse(BrowserHost.Manifest(@"C:\L\lanes-browser-host.exe"))!;
        Assert.Equal(@"C:\L\lanes-browser-host.exe", manifest["path"]!.GetValue<string>());
        Assert.Equal(2, manifest["allowed_origins"]!.AsArray().Count);
    }

    [Fact]
    public void FileVaultSealsValues()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var vault = new BrowserHost.FileVault(dir, b => b.Reverse().ToArray(), b => b.Reverse().ToArray());
            vault.Write("ext/session.a", "secret");
            Assert.DoesNotContain("secret", Encoding.UTF8.GetString(File.ReadAllBytes(Directory.GetFiles(dir).Single())));
            Assert.Equal("secret", vault.Read("ext/session.a"));
            vault.Delete("ext/session.a");
            Assert.Null(vault.Read("ext/session.a"));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void SettingsRoundTrip()
    {
        var s = new LanesSettings { Language = AppLanguage.English, LinkRules = { ByKind = { [LinkKind.Code] = "x" } } };
        var json = System.Text.Json.JsonSerializer.Serialize(s, Json.Options);
        var back = System.Text.Json.JsonSerializer.Deserialize<LanesSettings>(json, Json.Options)!;
        Assert.Equal(AppLanguage.English, back.Language);
        Assert.Equal("x", back.LinkRules.ByKind[LinkKind.Code]);
        Assert.NotNull(back.Shortcuts.For(ShortcutTarget.Panel));
    }

    [Fact]
    public void BrokenSettingsAreKeptAndTheBackupIsUsed()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var paths = new ProfilePaths(dir, dir, dir);
            Assert.False(LanesSettings.Load(paths).FromBackup);
            new LanesSettings { Language = AppLanguage.English }.Save(paths);
            File.WriteAllText(LanesSettings.FileFor(paths), "{ \"language\": ");
            var back = LanesSettings.Load(paths);
            Assert.Equal(AppLanguage.English, back.Language);
            Assert.True(back.FromBackup);
            Assert.Equal("{ \"language\": ", File.ReadAllText(back.SetAside!));

            // Saved once, everything is as before.
            back.Save(paths);
            back = LanesSettings.Load(paths);
            Assert.Equal(AppLanguage.English, back.Language);
            Assert.False(back.FromBackup);
            Assert.Null(back.SetAside);

            // With both files broken Lanes starts with new settings and says so.
            foreach (var file in new[] { LanesSettings.FileFor(paths), LanesSettings.BackupFor(paths) }) File.WriteAllText(file, "x");
            back = LanesSettings.Load(paths);
            Assert.False(back.FromBackup);
            Assert.NotNull(back.SetAside);
        }
        finally
        {
            Directory.Delete(dir, true);
            // Off Windows a backslash is part of a file's name, so the files are beside the folder.
            foreach (var file in Directory.GetFiles(Path.GetDirectoryName(dir)!, Path.GetFileName(dir) + "*")) File.Delete(file);
        }
    }
}

public class ArgumentTests
{
    [Fact]
    public void LinkMessagesRoundTrip()
    {
        var a = LanesArguments.Parse(["--link", "claude://new?q=a\tb"]) with { Source = "chrome.exe" };
        var back = LanesArguments.FromMessage(a.ToMessage());
        Assert.Equal("claude://new?q=a b", back.Link);
        Assert.Equal("chrome.exe", back.Source);
        Assert.Equal("lanes://show", LanesArguments.FromMessage(LanesArguments.Parse(["--lanes-url", "lanes://show"]).ToMessage()).LanesAddress);
        Assert.Equal("x", LanesArguments.FromMessage("open x").OpenProfileId);
    }
}
