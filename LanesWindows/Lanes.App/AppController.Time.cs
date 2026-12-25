using System.Diagnostics;
using Lanes.App.Platform;
using Lanes.Core;

namespace Lanes.App;

sealed partial class AppController
{
    readonly Dictionary<string, DateTime> dailyLimitWarned = new();
    readonly Dictionary<int, (TimeSpan Cpu, DateTime At)> cpuSamples = new();
    readonly Dictionary<string, DateTime> projectFileTimes = new();
    (DateTime At, string FolderName)? lastProjectWrite;
    DateTime lastTimeSave = DateTime.Now;
    DateTime lastProjectScan = DateTime.MinValue;

    void SaveTimeLogs(bool force = false)
    {
        if (!force && DateTime.Now - lastTimeSave < TimeSpan.FromMinutes(1)) return;
        lastTimeSave = DateTime.Now;
        if (frontNow != null && Settings.TracksFrontTime)
        {
            FrontTime.Record(frontNow, frontSince, lastTimeSave);
            frontSince = lastTimeSave;
        }
        var keep = Library.Profiles.Select(p => p.Id).ToHashSet();
        FrontTime.Prune(DateTime.Now, keep);
        ProjectTime.Prune(DateTime.Now, keep);
        try
        {
            Json.WriteAtomic(DataFile("front-time.json"), FrontTime);
            Json.WriteAtomic(DataFile("project-time.json"), ProjectTime);
        }
        catch (IOException e) { Trace.WriteLine(e.Message); }
    }

    public void Shutdown()
    {
        timer.Stop();
        SaveTimeLogs(force: true);
    }

    /// <summary>Daily limits and idle quit.</summary>
    void WatchLimits()
    {
        SaveTimeLogs();
        var now = DateTime.Now;
        foreach (var profile in Library.ActiveProfiles)
        {
            if (profile.DailyLimitMinutes is { } limit and > 0)
            {
                var seconds = FrontTime.Seconds(profile.Id, now) + UnsavedFrontToday().GetValueOrDefault(profile.Id);
                if (seconds >= limit * 60 && dailyLimitWarned.GetValueOrDefault(profile.Id).Date != now.Date)
                {
                    dailyLimitWarned[profile.Id] = now;
                    Notify?.Invoke(profile.Name, L.S($"Bugün {FrontTimeLog.Describe(seconds)} kullandın; günlük sınırın {limit} dakika.",
                        $"You used it for {FrontTimeLog.Describe(seconds)} today; your daily limit is {limit} minutes."), null);
                }
            }
            if (profile.IdleQuitMinutes is { } idle && idle > 0 && IsRunning(profile))
            {
                var lastActive = lastUsedAt.TryGetValue(profile.Id, out var at) ? at : frontSince;
                var cpu = CpuPercent(profile);
                if (IdleQuitPolicy.ShouldQuit(idle, lastActive, now, frontNow == profile.Id, cpu))
                {
                    Quit(profile);
                    Notify?.Invoke(profile.Name, L.S($"{IdleQuitPolicy.Describe(idle)} kullanılmadığı için kapatıldı.",
                        $"Quit after {IdleQuitPolicy.Describe(idle)} unused."), null);
                }
            }
        }
    }

    double? CpuPercent(Profile profile)
    {
        double total = 0;
        foreach (var instance in Running.Where(r => r.ProfileId == profile.Id))
        {
            try
            {
                using var p = Process.GetProcessById(instance.Pid);
                var cpu = p.TotalProcessorTime;
                var now = DateTime.Now;
                if (cpuSamples.TryGetValue(instance.Pid, out var previous) && now > previous.At)
                    total += (cpu - previous.Cpu).TotalSeconds / (now - previous.At).TotalSeconds / Environment.ProcessorCount * 100;
                else { cpuSamples[instance.Pid] = (cpu, now); return null; }
                cpuSamples[instance.Pid] = (cpu, now);
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return null; }
        }
        return total;
    }

    /// <summary>Claude Code writes each session's transcript as it works; a write counts as time on that project.</summary>
    void RecordProjectTime()
    {
        if (!Settings.TracksProjectTime || DateTime.Now - lastProjectScan < TimeSpan.FromSeconds(30)) return;
        lastProjectScan = DateTime.Now;
        foreach (var profile in Library.ActiveProfiles)
        {
            var projects = Paths.ProjectsDirectory(profile);
            if (!Directory.Exists(projects)) continue;
            foreach (var session in ClaudeCodeSessionList.Read(projects).Sessions.Where(s => DateTime.Now - s.ModifiedAt < TimeSpan.FromMinutes(2)))
            {
                var key = profile.Id + "/" + session.Id;
                if (projectFileTimes.TryGetValue(key, out var seen) && seen >= session.ModifiedAt) continue;
                projectFileTimes[key] = session.ModifiedAt;
                ProjectTime.RecordWrite(profile.Id, session.ProjectFolderName, session.ModifiedAt, lastProjectWrite);
                lastProjectWrite = (session.ModifiedAt, session.ProjectFolderName);
            }
        }
    }

    /// <summary>The account hit its Claude limit: it rests for a while and its links go to a stand-in.</summary>
    public void Rest(Profile profile, int? hours)
    {
        Edit(profile.Id, p => p.LimitedUntil = hours is { } h ? LimitWatch.Until(h, DateTimeOffset.Now) : null);
    }

    /// <summary>Seconds the account's Claude was in front today, up to now.</summary>
    public double FrontToday(Profile profile) =>
        FrontTime.Seconds(profile.Id, DateTime.Now) + UnsavedFrontToday().GetValueOrDefault(profile.Id);

    /// <summary>The same for each day of the week that starts on <paramref name="monday"/>.</summary>
    public double[] FrontWeek(Profile profile, DateTime monday) =>
        Enumerable.Range(0, 7).Select(i => monday.AddDays(i)).Select(day => day == DateTime.Today ? FrontToday(profile) : FrontTime.Seconds(profile.Id, day)).ToArray();

    // MARK: Scenes

    public void OpenScene(ProfileScene scene)
    {
        foreach (var profile in scene.Profiles(Library).Where(p => !p.IsArchived)) Open(profile);
        Settings.SceneLastOpened[scene.Id] = DateTime.Now;
        Settings.Save(Paths);
    }

    bool startupScenesOpened;

    void OpenDueScenes()
    {
        if (!startupScenesOpened)
        {
            startupScenesOpened = true;
            foreach (var scene in Library.Scenes.Where(s => s.OpensWhenLanesStarts)) OpenScene(scene);
        }
        foreach (var scene in Library.Scenes)
        {
            if (scene.Schedule is { } schedule && schedule.IsDue(DateTime.Now, Settings.SceneLastOpened.TryGetValue(scene.Id, out var last) ? last : null))
            {
                OpenScene(scene);
                Notify?.Invoke("Lanes", L.S($"\"{scene.Name}\" sahnesi zamanı geldiği için açıldı.", $"Opened the \"{scene.Name}\" scene on schedule."), null);
            }
        }
    }
}
