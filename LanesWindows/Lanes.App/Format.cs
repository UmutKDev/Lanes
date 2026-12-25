using System.Globalization;
using Lanes.Core;

namespace Lanes.App;

/// <summary>Dates, times and durations as Lanes writes them: "14.30", "2 sa 08 dk", "3 saat önce", "Hafta içi".</summary>
static class Format
{
    static readonly string[] DaysTr = ["Pazar", "Pazartesi", "Salı", "Çarşamba", "Perşembe", "Cuma", "Cumartesi"];
    static readonly string[] DaysEn = ["Sunday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday"];
    static readonly string[] ShortDaysTr = ["Paz", "Pzt", "Sal", "Çar", "Per", "Cum", "Cmt"];
    static readonly string[] ShortDaysEn = ["Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat"];
    static readonly string[] MonthsTr = ["Ocak", "Şubat", "Mart", "Nisan", "Mayıs", "Haziran", "Temmuz", "Ağustos", "Eylül", "Ekim", "Kasım", "Aralık"];
    static readonly string[] MonthsEn = ["January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December"];

    public static string Day(DateTime d) => (L.Turkish ? DaysTr : DaysEn)[(int)d.DayOfWeek];
    public static string ShortDay(DateTime d) => (L.Turkish ? ShortDaysTr : ShortDaysEn)[(int)d.DayOfWeek];
    public static string Month(DateTime d) => (L.Turkish ? MonthsTr : MonthsEn)[d.Month - 1];

    /// <summary>"25 Aralık", or "25 Aralık 2025" when it is another year. In English "December 25" and "December 25, 2025".</summary>
    public static string Date(DateTime d) => Date(d, $"{d.Day}");

    /// <param name="days">What stands for the day, such as "21–27" for a week.</param>
    public static string Date(DateTime d, string days)
    {
        var otherYear = d.Year != DateTime.Today.Year;
        return L.Turkish ? $"{days} {Month(d)}" + (otherYear ? $" {d.Year}" : "") : $"{Month(d)} {days}" + (otherYear ? $", {d.Year}" : "");
    }

    /// <summary>"14.30" in Turkish, "14:30" in English.</summary>
    public static string Time(DateTime d) => Time(d.Hour * 60 + d.Minute);
    public static string Time(DateTimeOffset d) => Time(d.LocalDateTime);
    public static string Time(int minuteOfDay) => $"{minuteOfDay / 60:00}{(L.Turkish ? '.' : ':')}{minuteOfDay % 60:00}";
    public static string TimeRange(int start, int end) => $"{Time(start)}–{Time(end)}";

    /// <summary>Reads "9", "9.30", "09:30" or "0930". Null when it is not a time of day.</summary>
    public static int? ParseTime(string text)
    {
        var t = text.Trim().Replace(':', '.').Replace(',', '.');
        if (t.Length is 3 or 4 && t.All(char.IsAsciiDigit)) t = t[..^2] + "." + t[^2..];
        var parts = t.Split('.');
        if (parts.Length is 0 or > 2 || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var h)) return null;
        var m = 0;
        if (parts.Length == 2 && !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out m)) return null;
        return h is >= 0 and <= 23 && m is >= 0 and <= 59 ? h * 60 + m : null;
    }

    /// <summary>"şimdi", "6 dk önce", "3 saat önce", "dün 17.42", "Salı 09.15", "12 Aralık".</summary>
    public static string Ago(DateTime at)
    {
        var now = DateTime.Now;
        var gap = now - at;
        if (gap < TimeSpan.FromMinutes(1)) return L.S("şimdi", "just now");
        if (gap < TimeSpan.FromHours(1)) return L.S($"{(int)gap.TotalMinutes} dk önce", $"{(int)gap.TotalMinutes} min ago");
        if (at.Date == now.Date) return L.S($"{(int)gap.TotalHours} saat önce", $"{(int)gap.TotalHours} h ago");
        if (at.Date == now.Date.AddDays(-1)) return L.S($"dün {Time(at)}", $"yesterday {Time(at)}");
        return now.Date - at.Date < TimeSpan.FromDays(7) ? $"{Day(at)} {Time(at)}" : Date(at);
    }

    /// <summary>"Bugün", "Dün", "Salı", "12 Aralık": the title of a day in a list.</summary>
    public static string DayTitle(DateTime at)
    {
        var back = (DateTime.Today - at.Date).Days;
        return back switch
        {
            0 => L.S("Bugün", "Today"),
            1 => L.S("Dün", "Yesterday"),
            < 7 => $"{Day(at)}, {Date(at)}",
            _ => Date(at),
        };
    }

    /// <summary>When a rest ends: "14.30", "yarın 09.00".</summary>
    public static string Until(DateTimeOffset end)
    {
        var local = end.LocalDateTime;
        if (local.Date == DateTime.Today) return Time(local);
        return local.Date == DateTime.Today.AddDays(1) ? L.S($"yarın {Time(local)}", $"tomorrow {Time(local)}") : $"{ShortDay(local)} {Time(local)}";
    }

    static int Minutes(double seconds) => (int)Math.Round(seconds / 60);

    /// <summary>"2 sa 08 dk", "41 dk", "0 dk".</summary>
    public static string Duration(double seconds) => string.Concat(DurationParts(seconds).Select(p => p.Text));

    /// <summary>A duration in pieces, so that the numbers can be heavier than their units.</summary>
    public static List<(string Text, bool IsNumber)> DurationParts(double seconds)
    {
        var minutes = Math.Max(0, Minutes(seconds));
        var (h, m) = (minutes / 60, minutes % 60);
        var hour = L.S(" sa", " h");
        var minute = L.S(" dk", " min");
        if (h == 0) return [(m.ToString(CultureInfo.InvariantCulture), true), (minute, false)];
        if (m == 0) return [(h.ToString(CultureInfo.InvariantCulture), true), (hour, false)];
        return [(h.ToString(CultureInfo.InvariantCulture), true), (hour + " ", false), (m.ToString("00", CultureInfo.InvariantCulture), true), (minute, false)];
    }

    /// <summary>"2:08" for table cells, "–" for nothing.</summary>
    public static string Clock(double seconds)
    {
        var minutes = Minutes(seconds);
        return minutes <= 0 ? "–" : $"{minutes / 60}:{minutes % 60:00}";
    }

    /// <summary>"6 saat", "1 saat 30 dakika": a set amount in words.</summary>
    public static string Amount(int minutes)
    {
        var (h, m) = (minutes / 60, minutes % 60);
        var hours = L.S($"{h} saat", h == 1 ? "1 hour" : $"{h} hours");
        var rest = L.S($"{m} dakika", m == 1 ? "1 minute" : $"{m} minutes");
        return h == 0 ? rest : m == 0 ? hours : $"{hours} {rest}";
    }

    /// <summary>"Her gün", "Hafta içi", "Hafta sonu" or "Pzt ve Çar". Days are numbered as in the files: 1 is Sunday.</summary>
    /// <param name="inside">The words stand inside a sentence, so they don't start with a capital.</param>
    public static string Weekdays(IReadOnlyCollection<int> days, bool inside = false)
    {
        var set = days.Where(d => d is >= 1 and <= 7).ToHashSet();
        if (set.Count is 0 or 7) return inside ? L.S("her gün", "every day") : L.S("Her gün", "Every day");
        if (set.SetEquals([2, 3, 4, 5, 6])) return inside ? L.S("hafta içi", "weekdays") : L.S("Hafta içi", "Weekdays");
        if (set.SetEquals([1, 7])) return inside ? L.S("hafta sonu", "weekends") : L.S("Hafta sonu", "Weekends");
        return And(WeekOrder.Where(set.Contains).Select(ShortWeekday));
    }

    /// <summary>"Ana hesap, İş ve Müşteri": things in a row, as one says them.</summary>
    public static string And(IEnumerable<string> items)
    {
        var all = items.ToList();
        return all.Count < 2 ? string.Concat(all) : string.Join(", ", all[..^1]) + L.S(" ve ", " and ") + all[^1];
    }

    /// <summary>The week as the user reads it, Monday first, in the files' numbers.</summary>
    public static readonly int[] WeekOrder = [2, 3, 4, 5, 6, 7, 1];
    public static string ShortWeekday(int day) => (L.Turkish ? ShortDaysTr : ShortDaysEn)[day - 1];
    public static string Weekday(int day) => (L.Turkish ? DaysTr : DaysEn)[day - 1];

    /// <summary>An account inside a Turkish sentence: "İş" with "ından" is "İş hesabından", and "Ana hesap" is "Ana hesabından".</summary>
    public static string Account(string name, string ending) =>
        (name.EndsWith("hesap", StringComparison.OrdinalIgnoreCase) ? name[..^1] + "b" : name.EndsWith("hesabı", StringComparison.OrdinalIgnoreCase) ? name[..^1] : name + " hesab") + ending;

    /// <summary>"4 hesap", "1 account", "3 accounts".</summary>
    public static string Count(int n, string tr, string one, string many) => L.S($"{n} {tr}", $"{n} {(n == 1 ? one : many)}");
}
