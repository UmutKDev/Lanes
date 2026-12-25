using System.Diagnostics;
using Lanes.App.Platform;
using Lanes.Core;

namespace Lanes.App;

sealed partial class AppController
{
    string? lastFrontId;
    DateTime lastFrontAt = DateTime.MinValue;
    readonly Dictionary<string, DateTime> lastUsedAt = new();
    string? frontNow;
    DateTime frontSince = DateTime.Now;

    public string? FrontProfileId => frontNow;

    /// <summary>Called when the foreground window changes.</summary>
    public void ForegroundChanged(IntPtr hwnd)
    {
        var profile = hwnd == IntPtr.Zero ? null : ProfileOfProcess(Native.ProcessOf(hwnd));
        SwitchFront(profile?.Id);
    }

    void SwitchFront(string? id)
    {
        var now = DateTime.Now;
        if (id == frontNow) return;
        if (frontNow != null && Settings.TracksFrontTime) FrontTime.Record(frontNow, frontSince, now);
        frontNow = id;
        frontSince = now;
        if (id != null) NoteFront(Library.Find(id));
    }

    void NoteFront(Profile? profile)
    {
        if (profile == null) return;
        lastFrontId = profile.Id;
        lastFrontAt = DateTime.Now;
        lastUsedAt[profile.Id] = lastFrontAt;
    }

    /// <summary>Seconds in front today that are not in the log yet.</summary>
    public Dictionary<string, double> UnsavedFrontToday() =>
        frontNow == null ? new() : new() { [frontNow] = (DateTime.Now - frontSince).TotalSeconds };

    /// <summary>
    /// The account "the account in front" means for a link: the Lanes account
    /// last in front, else the one used most recently, else a running one.
    /// The main account only when no other was ever used.
    /// </summary>
    string? LinkFrontAccountId()
    {
        bool IsLanes(string id) => Library.Find(id) is { IsDefault: false, IsArchived: false };
        if (lastFrontId != null && IsLanes(lastFrontId)) return lastFrontId;
        if (lastUsedAt.Where(kv => IsLanes(kv.Key)).OrderByDescending(kv => kv.Value).Select(kv => kv.Key).FirstOrDefault() is { } recent) return recent;
        if (Running.Select(r => r.ProfileId).FirstOrDefault(IsLanes) is { } running) return running;
        return lastFrontId;
    }

    /// <summary>Claude makes itself the claude:// handler every time it starts; take it back while routing is on.</summary>
    void KeepClaudeLinks()
    {
        if (!Settings.LinkRoutingEnabled || !sideEffects) return;
        try
        {
            if (ProtocolRegistry.TakeClaudeLinks(LanesExecutable) is { } claudeCommand)
            {
                Settings.ClaudeLinkCommand = claudeCommand;
                Settings.Save(Paths);
            }
        }
        catch (Exception e) { Trace.WriteLine("claude:// registration: " + e.Message); }
    }

    /// <summary>A claude:// link Windows handed to Lanes: pick the account and pass it on.</summary>
    public void ReceiveLink(string url, string? source)
    {
        var link = ClaudeLink.Parse(url);
        var now = DateTime.Now;
        Profile? target;
        LinkReason reason;
        if (link == null)
        {
            LogLink(null, null, L.S("Tanınmayan adres, iletilmedi.", "Not a Claude address; not passed on."), source);
            return;
        }
        if (link.FinishesAFlow)
        {
            // A sign-in or connector return goes to the account that started it.
            (target, reason) = LinkRules.FlowTarget(lastFrontId, lastFrontAt, now, Library);
            if (target != null && !target.IsDefault && !IsRunning(target)) (target, reason) = (Library.DefaultProfile, new LinkReason(LinkReasonKind.DefaultAccount));
        }
        else if (link.Kind is { } kind)
        {
            (target, reason) = Settings.LinkRules.Decide(kind, source, now, LinkFrontAccountId(), Library);
        }
        else
        {
            target = LinkFrontAccountId() is { } id ? Library.Find(id) : Library.DefaultProfile;
            reason = new LinkReason(LinkReasonKind.Frontmost);
        }
        target ??= Library.DefaultProfile;
        if (target == null) return;
        if (!link.FinishesAFlow && LimitWatch.StandIn(target, Library, DateTimeOffset.Now) is { } standIn) target = standIn;
        if (Installation is not ClaudeInstallation.Standard)
        {
            Notify?.Invoke("Lanes", L.T("ClaudeMissingBody"), null);
            LogLink(link, null, L.S("Claude bulunamadı, iletilmedi.", "Claude not found; not passed on."), source);
            return;
        }
        Open(target, url);
        LogLink(link, target, reason.Describe(), source);
    }

    void LogLink(ClaudeLink? link, Profile? target, string outcome, string? source)
    {
        LinkLog.Add(new LinkLogEntry(Guid.NewGuid().ToString(), LinkLog.KindName(link), DateTimeOffset.Now,
            target != null ? L.S($"{target.Name} hesabına iletildi.", $"Passed to {target.Name}.") : outcome, target?.Id, target != null ? outcome : null, source), DateTimeOffset.Now);
        try { LinkLog.Save(DataFile("link-log.json")); } catch (IOException) { }
        Changed?.Invoke();
    }

    public void SetLinkRouting(bool on)
    {
        Settings.LinkRoutingEnabled = on;
        SaveSettings();
    }
}
