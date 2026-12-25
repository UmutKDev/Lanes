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
        if (locked) return;
        var profile = hwnd == IntPtr.Zero ? null : ProfileOfProcess(Native.ProcessOf(hwnd));
        SwitchFront(profile?.Id);
    }

    void SwitchFront(string? id)
    {
        NoticeGap();
        var now = DateTime.Now;
        if (id == frontNow) return;
        if (frontNow != null && Settings.TracksFrontTime) FrontTime.Record(frontNow, frontSince, now);
        // It was in use until now, not only when it came to the front.
        if (frontNow != null) NoteFront(Library.Find(frontNow));
        frontNow = id;
        frontSince = now;
        if (id != null) NoteFront(Library.Find(id));
    }

    DateTime lastLook = DateTime.Now;

    /// <summary>
    /// Lanes looks every two seconds. After a longer gap the computer was asleep or its clock was
    /// set, and that time belongs to no account.
    /// </summary>
    void NoticeGap()
    {
        var now = DateTime.Now;
        if (now < lastLook || now - lastLook > TimeSpan.FromMinutes(1))
        {
            if (frontNow != null && Settings.TracksFrontTime) FrontTime.Record(frontNow, frontSince, lastLook);
            frontSince = now;
            // The minute between two saves must not wait until the clock reaches its old time again.
            if (now < lastLook) { lastTimeSave = now; lastProjectScan = DateTime.MinValue; }
        }
        lastLook = now;
    }

    bool locked;

    /// <summary>While the screen is locked no account is in front. Afterwards the window that is there counts again.</summary>
    public void ScreenLocked(bool on)
    {
        locked = on;
        if (on) SwitchFront(null); else ForegroundChanged(Native.GetForegroundWindow());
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
        frontNow == null || !Settings.TracksFrontTime ? new() : new() { [frontNow] = (DateTime.Now - frontSince).TotalSeconds };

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

    bool linksReachLanes;

    /// <summary>
    /// Routing is on, but Windows gives the links to Claude until the user chooses Lanes in the
    /// Windows settings. Only a Claude that is a Windows package needs that.
    /// </summary>
    public bool LinksNeedChoice => Demo?.LinksNeedChoice ?? (Settings.LinkRoutingEnabled && Paths.ClaudePackageFamily != null && !linksReachLanes);

    /// <summary>Whether a claude:// link opens Lanes now.</summary>
    public bool LinksReachLanes => Demo != null ? !Demo.LinksNeedChoice : linksReachLanes;

    void LookWhereLinksGo()
    {
        if (Demo != null || Installation is not ClaudeInstallation.Standard) return;
        var before = linksReachLanes;
        try { linksReachLanes = Paths.ClaudePackageFamily != null ? ProtocolRegistry.IsChosenForClaudeLinks() : ProtocolRegistry.IsOurs(ProtocolRegistry.Command("claude")); }
        catch (Exception e) { Trace.WriteLine("claude:// owner: " + e.Message); }
        if (linksReachLanes == before) return;
        HealthChecks.Forget();
        Changed?.Invoke();
    }

    public void ChooseLanesForLinks() => OpenUrl(ProtocolRegistry.ChoicePage);

    /// <summary>What to do on the page <see cref="ChooseLanesForLinks"/> opens. Windows 10 shows its general page of default apps there.</summary>
    public static string HowToChooseLanes => L.T(Environment.OSVersion.Version.Build >= 22000 ? "ChooseLanesBody" : "ChooseLanesBody10");

    void ReturnClaudeLinks() => ProtocolRegistry.ReturnClaudeLinks(Paths.ClaudePackageFamily != null ? null : Settings.ClaudeLinkCommand,
        Paths.ClaudePackageFamily != null ? null : (Installation as ClaudeInstallation.Standard)?.LauncherPath);

    /// <summary>Claude makes itself the claude:// handler every time it starts; take it back while routing is on.</summary>
    void KeepClaudeLinks()
    {
        if (sideEffects && Settings.LinkRoutingEnabled) TakeClaudeLinks();
        LookWhereLinksGo();
    }

    void TakeClaudeLinks()
    {
        // The package can be gone for a moment while it is updated.
        if (Installation is not ClaudeInstallation.Standard claude) return;
        try
        {
            if (claude.PackageFamily != null)
            {
                ReturnClaudeLinks();
                ProtocolRegistry.OfferForClaudeLinks(LanesExecutable);
                return;
            }
            if (!ProtocolRegistry.IsChosenForClaudeLinks()) ProtocolRegistry.WithdrawOffer();
            if (ProtocolRegistry.TakeClaudeLinks(LanesExecutable) is { } claudeCommand)
            {
                Settings.ClaudeLinkCommand = claudeCommand;
                StoreSettings();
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
            LogLink(null, null, L.S("Adres tanınmadı.", "The address isn't known."), source);
            return;
        }
        if (link.FinishesAFlow)
        {
            // A sign-in or connector return goes to the account that started it.
            (target, reason) = LinkRules.FlowTarget(lastFrontId, lastFrontId == frontNow ? now : lastFrontAt, now, Library);
            if (target != null && !target.IsDefault && !IsRunning(target)) (target, reason) = (Library.DefaultProfile, new LinkReason(LinkReasonKind.DefaultAccount));
        }
        else if (link.Kind is { } kind)
        {
            (target, reason) = Settings.LinkRules.Decide(kind, source, now, LinkFrontAccountId(), Library, LinkWords.Title);
        }
        else
        {
            (target, reason) = Settings.LinkRules.General(LinkFrontAccountId(), Library);
        }
        target ??= Library.DefaultProfile;
        if (target == null) return;
        var why = reason.Describe();
        if (!link.FinishesAFlow && LimitWatch.StandIn(target, Library, DateTimeOffset.Now) is { } standIn)
        {
            why += L.S($". {target.Name} dinleniyor.", $". {target.Name} is resting.");
            target = standIn;
        }
        if (!HasClaude(L.S("Bağlantı açılamadı.", "The link wasn't opened.")))
        {
            LogLink(link, null, L.S("Claude bulunamadı.", "Claude wasn't found."), source);
            return;
        }
        if (Open(target, url)) LogLink(link, target, why, source);
        else LogLink(link, null, L.S("Claude başlatılamadı.", "Claude couldn't be started."), source);
    }

    void LogLink(ClaudeLink? link, Profile? target, string outcome, string? source)
    {
        LinkLog.Add(new LinkLogEntry(Guid.NewGuid().ToString(), LinkLog.KindName(link), DateTimeOffset.Now,
            target != null ? L.S($"{target.Name} hesabına iletildi.", $"Passed to {target.Name}.") : outcome, target?.Id, target != null ? outcome : null, source), DateTimeOffset.Now);
        try { LinkLog.Save(DataFile("link-log.json")); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trace.WriteLine("Link log: " + e.Message); }
        Changed?.Invoke();
    }

    public void SetLinkRouting(bool on)
    {
        Settings.LinkRoutingEnabled = on;
        HealthChecks.Forget();
        SaveSettings();
    }
}
