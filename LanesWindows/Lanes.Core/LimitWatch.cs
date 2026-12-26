namespace Lanes.Core;

/// <summary>
/// Accounts the user marks as limited rest until a time they choose, and Lanes reminds them.
/// Lanes never moves links or sessions to another account because one reached its limit:
/// Anthropic's terms forbid getting around usage limits.
/// </summary>
public static class LimitWatch
{
    public static readonly int[] PresetHours = [1, 3, 5, 24];

    /// <summary>The end of a rest, rounded up to the minute.</summary>
    public static DateTimeOffset Until(int hours, DateTimeOffset now)
    {
        var end = now.AddHours(hours);
        var ticks = TimeSpan.TicksPerMinute;
        return new DateTimeOffset((end.UtcTicks + ticks - 1) / ticks * ticks, TimeSpan.Zero);
    }
}

/// <summary>When an unused account's Claude may be quit to free memory.</summary>
public static class IdleQuitPolicy
{
    public static readonly int[] Choices = [30, 60, 120, 240];
    public const double BusyCpuPercent = 3;

    public static string Describe(int minutes) => minutes % 60 == 0
        ? CoreText.L($"{minutes / 60} saat", $"{minutes / 60} h")
        : CoreText.L($"{minutes} dakika", $"{minutes} min");

    public static bool ShouldQuit(int? idleMinutes, DateTimeOffset lastActive, DateTimeOffset now, bool isFrontmost, double? cpuPercent)
    {
        if (idleMinutes is not > 0 || isFrontmost) return false;
        if (cpuPercent is not { } cpu || cpu >= BusyCpuPercent) return false;
        return now - lastActive >= TimeSpan.FromMinutes(idleMinutes.Value);
    }
}

/// <summary>Groups processes under the Claude main processes they descend from.</summary>
public static class ProcessTree
{
    public static Dictionary<int, HashSet<int>> Groups(IEnumerable<int> roots, IReadOnlyDictionary<int, int> parents)
    {
        var rootSet = roots.ToHashSet();
        var result = rootSet.ToDictionary(r => r, r => new HashSet<int> { r });
        foreach (var pid in parents.Keys.Where(p => !rootSet.Contains(p)))
        {
            var current = pid;
            var seen = new HashSet<int>();
            while (parents.TryGetValue(current, out var parent) && parent > 4 && seen.Add(parent))
            {
                if (rootSet.Contains(parent)) { result[parent].Add(pid); break; }
                current = parent;
            }
        }
        return result;
    }
}
