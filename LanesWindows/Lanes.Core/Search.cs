using System.Globalization;
using System.Text;

namespace Lanes.Core;

public static class SearchText
{
    /// <summary>Lower case without accents, with every Turkish i the same letter, so "isler" finds "İşler".</summary>
    public static string Fold(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            sb.Append(c is 'İ' or 'I' or 'ı' ? 'i' : c);
        }
        var decomposed = sb.ToString().Normalize(NormalizationForm.FormD);
        var plain = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) plain.Append(char.ToLowerInvariant(c));
        }
        return plain.ToString().Normalize(NormalizationForm.FormC);
    }

    public static bool Matches(string query, IEnumerable<string?> fields)
    {
        var needle = Fold(query.Trim());
        return needle.Length == 0 || fields.Any(f => f != null && Fold(f).Contains(needle, StringComparison.Ordinal));
    }
}

/// <summary>Scores how well a typed query fits a name, for the Command Palette. Same scoring as the Mac app.</summary>
public static class FuzzyMatch
{
    static readonly HashSet<char> Separators = [' ', '-', '_', '/', '.', '·', ':', '\\'];

    public static int? Score(string query, string text)
    {
        var needle = SearchText.Fold(query.Trim()).ToCharArray();
        if (needle.Length == 0) return 0;
        var haystack = SearchText.Fold(text).ToCharArray();
        if (haystack.Length == 0 || needle.Length > haystack.Length) return null;
        if (BestPlacement(needle, haystack) is not { } placement) return null;
        return (Tier(needle, haystack) + Math.Min(placement, 999)) * 100 - Math.Min(haystack.Length, 99);
    }

    /// <summary>
    /// Which letters of <paramref name="text"/> a search found, so that they can stand out. With
    /// <paramref name="loose"/> letters that are not beside each other count too, as in <see cref="Score"/>.
    /// </summary>
    public static SortedSet<int> Positions(string query, string text, bool loose = true)
    {
        // Folding can change the length, so every folded letter remembers where it came from.
        var letters = new List<char>();
        var from = new List<int>();
        var at = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            var folded = SearchText.Fold(rune.ToString());
            for (var i = 0; i < folded.Length; i++)
            {
                letters.Add(folded[i]);
                from.Add(at + Math.Min(i, rune.Utf16SequenceLength - 1));
            }
            at += rune.Utf16SequenceLength;
        }
        var haystack = letters.ToArray();
        IEnumerable<int> Whole(string piece)
        {
            var starts = Enumerable.Range(0, Math.Max(0, haystack.Length - piece.Length + 1)).Where(i => haystack.AsSpan(i, piece.Length).SequenceEqual(piece)).ToList();
            return starts.Count == 0 ? [] : Enumerable.Range(starts.FindIndex(i => IsWordStart(i, haystack)) is >= 0 and var word ? starts[word] : starts[0], piece.Length);
        }
        var needle = SearchText.Fold(query.Trim());
        if (needle.Length == 0) return [];
        var found = Whole(needle).ToList();
        if (found.Count == 0) found = needle.Split(' ', StringSplitOptions.RemoveEmptyEntries).SelectMany(Whole).ToList();
        if (found.Count == 0 && loose && Score(query, text) != null)
        {
            // The first letters of the words when they are enough, otherwise the letters as they come.
            var starts = Enumerable.Range(0, haystack.Length).Where(i => IsWordStart(i, haystack)).ToList();
            found = Follow(needle, haystack, starts) ?? Follow(needle, haystack, Enumerable.Range(0, haystack.Length)) ?? [];
        }
        return [.. found.Select(i => from[i])];
    }

    static List<int>? Follow(string needle, char[] haystack, IEnumerable<int> places)
    {
        var found = new List<int>();
        foreach (var place in places)
            if (found.Count < needle.Length && haystack[place] == needle[found.Count]) found.Add(place);
        return found.Count == needle.Length ? found : null;
    }

    static bool IsWordStart(int index, char[] haystack) => index == 0 || Separators.Contains(haystack[index - 1]);

    static int Tier(char[] needle, char[] haystack)
    {
        bool startsWord = false, contains = false;
        for (var start = 0; start <= haystack.Length - needle.Length; start++)
        {
            if (haystack[start] != needle[0] || !haystack.AsSpan(start, needle.Length).SequenceEqual(needle)) continue;
            if (start == 0) return 4000;
            contains = true;
            if (IsWordStart(start, haystack)) startsWord = true;
        }
        if (startsWord) return 3000;
        var initials = Enumerable.Range(0, haystack.Length).Where(i => IsWordStart(i, haystack)).Select(i => haystack[i]).ToList();
        var next = 0;
        var isInitials = true;
        foreach (var c in needle)
        {
            var found = initials.IndexOf(c, next);
            if (found < 0) { isInitials = false; break; }
            next = found + 1;
        }
        if (isInitials) return 2000;
        return contains ? 1000 : 0;
    }

    static int? BestPlacement(char[] needle, char[] haystack)
    {
        const int none = int.MinValue / 2;
        int LetterScore(int i) => IsWordStart(i, haystack) ? 16 : 1;
        var previous = Enumerable.Range(0, haystack.Length).Select(i => haystack[i] == needle[0] ? LetterScore(i) : none).ToArray();
        foreach (var c in needle.Skip(1))
        {
            var current = Enumerable.Repeat(none, haystack.Length).ToArray();
            var farBest = none;
            for (var i = 0; i < haystack.Length; i++)
            {
                if (i >= 4) farBest = Math.Max(farBest, previous[i - 4]);
                if (haystack[i] != c) continue;
                var best = none;
                if (i >= 1 && previous[i - 1] > none) best = Math.Max(best, previous[i - 1] + 5);
                if (i >= 2 && previous[i - 2] > none) best = Math.Max(best, previous[i - 2] - 1);
                if (i >= 3 && previous[i - 3] > none) best = Math.Max(best, previous[i - 3] - 2);
                if (farBest > none) best = Math.Max(best, farBest - 3);
                if (best > none) current[i] = best + LetterScore(i);
            }
            previous = current;
        }
        var max = previous.Length == 0 ? none : previous.Max();
        return max > none ? max : null;
    }
}

/// <summary>The last five folders Claude Code was started in.</summary>
public sealed class RecentFolders
{
    public const int Limit = 5;
    public List<string> Paths { get; set; } = new();

    public void Use(string path)
    {
        var normalized = path.Trim().TrimEnd('\\', '/');
        if (normalized.Length == 0) return;
        Paths.RemoveAll(p => WindowsPath.Same(p, normalized));
        Paths.Insert(0, normalized);
        if (Paths.Count > Limit) Paths.RemoveRange(Limit, Paths.Count - Limit);
    }

    public void Forget(string path) => Paths.RemoveAll(p => WindowsPath.Same(p, path));
}

public static class WorktreePlan
{
    public static bool IsValidBranchName(string name)
    {
        if (name.Length is 0 or > 100 || name.StartsWith('-') || name.StartsWith('/') || name.EndsWith('/') || name.StartsWith('.')
            || name.EndsWith('.') || name.EndsWith(".lock", StringComparison.Ordinal) || name.Contains("..") || name.Contains("//")
            || name.Contains("@{") || name is "@" or "HEAD") return false;
        if (!name.All(c => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '-' or '_' or '.' or '/')) return false;
        return !name.Split('/').Any(p => p.StartsWith('.') || p.EndsWith(".lock", StringComparison.Ordinal));
    }

    public static string FolderName(string branch) => branch.Replace('/', '-');

    /// <summary>Worktrees go next to the repository, in <c>&lt;repo&gt;.worktrees\&lt;branch&gt;</c>.</summary>
    public static string Folder(string repository, string branch)
    {
        var repo = repository.TrimEnd('\\', '/');
        var parent = repo[..Math.Max(repo.LastIndexOfAny(['\\', '/']), 0)];
        var name = WindowsPath.FileName(repo);
        return WindowsPath.Join(parent, name + ".worktrees", FolderName(branch));
    }

    public static string SuggestedBranch(string accountName, DateTime date)
    {
        var ascii = SearchText.Fold(accountName);
        var slug = new StringBuilder();
        foreach (var c in ascii)
        {
            var ok = c is >= 'a' and <= 'z' or >= '0' and <= '9';
            if (ok) slug.Append(c);
            else if (slug.Length > 0 && slug[^1] != '-') slug.Append('-');
        }
        var trimmed = slug.ToString().TrimEnd('-');
        if (trimmed.Length == 0) trimmed = CoreText.L("is", "work");
        if (trimmed.Length > 20) trimmed = trimmed[..20];
        return $"lanes/{trimmed}-{date.ToString("MMdd-HHmm", CultureInfo.InvariantCulture)}";
    }
}
