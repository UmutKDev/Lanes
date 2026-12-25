using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;

namespace Lanes.Core;

/// <summary>Seconds each account's Claude was in front, per day, for the last 30 days.</summary>
public sealed class FrontTimeLog
{
    public const int KeptDays = 30;

    [JsonPropertyName("days")] public Dictionary<string, Dictionary<string, double>> Days { get; set; } = new();

    public static string DayKey(DateTime date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public void Record(string id, DateTime start, DateTime end)
    {
        var cursor = start;
        while (cursor < end)
        {
            var stop = cursor.Date.AddDays(1) < end ? cursor.Date.AddDays(1) : end;
            var day = Days.TryGetValue(DayKey(cursor), out var d) ? d : Days[DayKey(cursor)] = new();
            day[id] = day.GetValueOrDefault(id) + (stop - cursor).TotalSeconds;
            cursor = stop;
        }
    }

    public double Seconds(string id, DateTime on) => Days.TryGetValue(DayKey(on), out var d) ? d.GetValueOrDefault(id) : 0;

    public double Seconds(string id, int days, DateTime now) =>
        Enumerable.Range(0, Math.Max(days, 0)).Sum(offset => Seconds(id, now.Date.AddDays(-offset)));

    public void Prune(DateTime now, ISet<string> keeping)
    {
        var kept = Enumerable.Range(0, KeptDays).Select(o => DayKey(now.Date.AddDays(-o))).ToHashSet();
        Days = Days.Where(kv => kept.Contains(kv.Key))
            .ToDictionary(kv => kv.Key, kv => kv.Value.Where(a => keeping.Contains(a.Key)).ToDictionary(a => a.Key, a => a.Value));
    }

    public static string Describe(double seconds)
    {
        var minutes = (int)(seconds / 60);
        if (minutes < 1) return seconds > 0 ? CoreText.L("1 dk'dan az", "Less than 1 min") : CoreText.L("0 dk", "0 min");
        var hours = minutes / 60;
        return hours > 0 ? CoreText.L($"{hours} sa {minutes % 60} dk", $"{hours} h {minutes % 60} min") : CoreText.L($"{minutes} dk", $"{minutes} min");
    }
}

/// <summary>Seconds of Claude Code work per account, project folder and day, for 62 days.</summary>
public sealed class ProjectTimeLog
{
    public const int KeptDays = 62;
    public static readonly TimeSpan JoinGap = TimeSpan.FromMinutes(5);

    [JsonPropertyName("days")] public Dictionary<string, Dictionary<string, Dictionary<string, double>>> Days { get; set; } = new();

    /// <summary>Two writes to the same session folder at most five minutes apart count as work in between.</summary>
    public bool RecordWrite(string id, string folderName, DateTime at, (DateTime At, string FolderName)? previous)
    {
        if (previous is not { } p || p.FolderName != folderName) return false;
        var gap = at - p.At;
        if (gap <= TimeSpan.Zero || gap > JoinGap) return false;
        var cursor = p.At;
        while (cursor < at)
        {
            var stop = cursor.Date.AddDays(1) < at ? cursor.Date.AddDays(1) : at;
            var key = FrontTimeLog.DayKey(cursor);
            var day = Days.TryGetValue(key, out var d) ? d : Days[key] = new();
            var account = day.TryGetValue(id, out var a) ? a : day[id] = new();
            account[folderName] = account.GetValueOrDefault(folderName) + (stop - cursor).TotalSeconds;
            cursor = stop;
        }
        return true;
    }

    public Dictionary<string, double> Projects(string id, DateTime day) =>
        Days.TryGetValue(FrontTimeLog.DayKey(day), out var d) && d.TryGetValue(id, out var a) ? a : new();

    public void Prune(DateTime now, ISet<string> keeping)
    {
        var kept = Enumerable.Range(0, KeptDays).Select(o => FrontTimeLog.DayKey(now.Date.AddDays(-o))).ToHashSet();
        Days = Days.Where(kv => kept.Contains(kv.Key))
            .ToDictionary(kv => kv.Key, kv => kv.Value.Where(a => keeping.Contains(a.Key)).ToDictionary(a => a.Key, a => a.Value));
    }
}

/// <summary>A week of front time and Claude Code time per account and project.</summary>
public sealed class Timesheet
{
    public sealed record Project(string FolderName, string Name, double[] Seconds)
    {
        public double Total => Seconds.Sum();
    }

    public sealed record Account(string Id, string Name, double[] Front, List<Project> Projects)
    {
        public double FrontTotal => Front.Sum();
        public double[] Code => Enumerable.Range(0, 7).Select(d => Projects.Sum(p => p.Seconds[d])).ToArray();
        public double CodeTotal => Projects.Sum(p => p.Total);
        public bool IsEmpty => FrontTotal < 60 && CodeTotal < 60;
    }

    public DateTime WeekStart { get; }
    public DateTime[] DaysOfWeek { get; }
    public List<Account> Accounts { get; }

    /// <summary>Monday of the week that holds <paramref name="date"/>.</summary>
    public static DateTime WeekStartContaining(DateTime date)
    {
        var back = ((int)date.DayOfWeek + 6) % 7;
        return date.Date.AddDays(-back);
    }

    public Timesheet(DateTime weekStart, IEnumerable<(string Id, string Name)> accounts, FrontTimeLog front, ProjectTimeLog projects,
        Func<string, string> projectName, IReadOnlyDictionary<string, double>? extraFrontToday = null, DateTime? today = null)
    {
        WeekStart = weekStart.Date;
        DaysOfWeek = Enumerable.Range(0, 7).Select(i => WeekStart.AddDays(i)).ToArray();
        var todayKey = FrontTimeLog.DayKey(today ?? DateTime.Now);
        Accounts = accounts.Select(a =>
        {
            var frontSeconds = DaysOfWeek.Select(d => front.Seconds(a.Id, d)
                + (FrontTimeLog.DayKey(d) == todayKey ? extraFrontToday?.GetValueOrDefault(a.Id) ?? 0 : 0)).ToArray();
            var byFolder = new Dictionary<string, double[]>();
            for (var i = 0; i < 7; i++)
            {
                foreach (var (folder, seconds) in projects.Projects(a.Id, DaysOfWeek[i]))
                {
                    if (!byFolder.TryGetValue(folder, out var row)) byFolder[folder] = row = new double[7];
                    row[i] += seconds;
                }
            }
            var rows = byFolder.Select(kv => new Project(kv.Key, projectName(kv.Key), kv.Value))
                .OrderByDescending(p => p.Total).ThenBy(p => p.Name, StringComparer.CurrentCulture).ToList();
            return new Account(a.Id, a.Name, frontSeconds, rows);
        }).ToList();
    }

    public IEnumerable<Account> UsedAccounts => Accounts.Where(a => !a.IsEmpty);

    public static string Duration(double seconds)
    {
        var minutes = (int)Math.Round(seconds / 60);
        if (minutes <= 0) return "—";
        var hours = minutes / 60;
        var rest = minutes % 60;
        if (hours == 0) return CoreText.L($"{rest} dk", $"{rest} min");
        if (rest == 0) return CoreText.L($"{hours} sa", $"{hours} h");
        return CoreText.L($"{hours} sa {rest:00} dk", $"{hours} h {rest:00} min");
    }

    /// <summary>A CSV for spreadsheets. Cells that start with a formula sign get a quote, so a project name can't run as a formula.</summary>
    public string Csv()
    {
        static string Field(string text)
        {
            if (text.Length > 0 && "=+-@".Contains(text[0])) text = "'" + text;
            return text.IndexOfAny([',', '"', '\n']) >= 0 ? "\"" + text.Replace("\"", "\"\"") + "\"" : text;
        }
        static string Row(IEnumerable<string> cells, double[] seconds)
        {
            var days = seconds.Select(s => (int)Math.Round(s / 60)).ToList();
            return string.Join(',', cells.Concat(days.Select(d => d.ToString(CultureInfo.InvariantCulture))).Append(days.Sum().ToString(CultureInfo.InvariantCulture)));
        }
        var sb = new StringBuilder();
        sb.Append(string.Join(',', new[] { CoreText.L("Hesap", "Account"), CoreText.L("Proje", "Project"), CoreText.L("Tür", "Kind") }
            .Concat(DaysOfWeek.Select(FrontTimeLog.DayKey)).Append(CoreText.L("Toplam (dk)", "Total (min)")))).Append('\n');
        foreach (var a in UsedAccounts)
        {
            sb.Append(Row([Field(a.Name), "", CoreText.L("Claude önde", "Claude in front")], a.Front)).Append('\n');
            foreach (var p in a.Projects.Where(p => p.Total >= 60)) sb.Append(Row([Field(a.Name), Field(p.Name), "Claude Code"], p.Seconds)).Append('\n');
        }
        return sb.ToString();
    }

    public string? Summary
    {
        get
        {
            var used = UsedAccounts.OrderByDescending(a => a.FrontTotal + a.CodeTotal).ToList();
            if (used.Count == 0) return null;
            return string.Join(" · ", used.Select(a => $"{a.Name}: {Duration(a.FrontTotal)}" + (a.CodeTotal >= 60 ? $", Claude Code {Duration(a.CodeTotal)}" : "")));
        }
    }
}
