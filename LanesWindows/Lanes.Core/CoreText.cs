using System.Globalization;

namespace Lanes.Core;

/// <summary>The language core strings use. The app sets it once from the user's choice.</summary>
public static class CoreText
{
    public static bool Turkish { get; set; } = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "tr";

    public static string L(string turkish, string english) => Turkish ? turkish : english;

    /// <summary>Swift's weekday numbering, used in the shared files: 1 is Sunday, 7 is Saturday.</summary>
    public static int Weekday(DateTime date) => (int)date.DayOfWeek + 1;
}
