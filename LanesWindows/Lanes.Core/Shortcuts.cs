using System.Text.Json.Serialization;

namespace Lanes.Core;

[Flags]
public enum ShortcutModifiers
{
    None = 0,
    Alt = 1,
    Control = 2,
    Shift = 4,
    Windows = 8,
}

/// <summary>A key with modifiers, as Windows' RegisterHotKey wants it.</summary>
public sealed record KeyShortcut(
    [property: JsonPropertyName("virtualKey")] int VirtualKey,
    [property: JsonPropertyName("modifiers")] ShortcutModifiers Modifiers,
    [property: JsonPropertyName("key")] string Key)
{
    /// <summary>F1 to F24 work alone; any other key needs Ctrl, Alt or Win, so typing never triggers one.</summary>
    public bool IsAllowed => VirtualKey is >= 0x70 and <= 0x87 || (Modifiers & (ShortcutModifiers.Control | ShortcutModifiers.Alt | ShortcutModifiers.Windows)) != 0;

    public override string ToString()
    {
        var parts = new List<string>();
        if (Modifiers.HasFlag(ShortcutModifiers.Control)) parts.Add("Ctrl");
        if (Modifiers.HasFlag(ShortcutModifiers.Alt)) parts.Add("Alt");
        if (Modifiers.HasFlag(ShortcutModifiers.Shift)) parts.Add("Shift");
        if (Modifiers.HasFlag(ShortcutModifiers.Windows)) parts.Add("Win");
        parts.Add(Key == "Space" ? CoreText.L("Boşluk", "Space") : Key);
        return string.Join('+', parts);
    }

    public bool SameKeys(KeyShortcut other) => VirtualKey == other.VirtualKey && Modifiers == other.Modifiers;
}

/// <summary>What a shortcut does: <c>panel</c>, <c>palette</c>, <c>nextAccount</c>, <c>previousAccount</c>, <c>profile:&lt;id&gt;</c> or <c>scene:&lt;id&gt;</c>.</summary>
public static class ShortcutTarget
{
    public const string Panel = "panel";
    public const string Palette = "palette";
    public const string NextAccount = "nextAccount";
    public const string PreviousAccount = "previousAccount";
    public static string Profile(string id) => "profile:" + id;
    public static string Scene(string id) => "scene:" + id;
}

public sealed class ShortcutConflictException(string other) : Exception(other)
{
    public string OtherTarget { get; } = other;
}

public sealed class ShortcutBindings
{
    [JsonPropertyName("byTarget")] public Dictionary<string, KeyShortcut> ByTarget { get; set; } = new();

    public KeyShortcut? For(string target) => ByTarget.GetValueOrDefault(target);

    public string? Conflict(KeyShortcut shortcut, string except) =>
        ByTarget.FirstOrDefault(kv => kv.Key != except && kv.Value.SameKeys(shortcut)).Key;

    public void Set(KeyShortcut? shortcut, string target)
    {
        if (shortcut == null) { ByTarget.Remove(target); return; }
        if (!shortcut.IsAllowed) throw new ArgumentException("Shortcut needs Ctrl, Alt or Win");
        if (Conflict(shortcut, target) is { } other) throw new ShortcutConflictException(other);
        ByTarget[target] = shortcut;
    }

    /// <summary>
    /// The default set: Ctrl+Alt+L opens the panel, Ctrl+Alt+K the palette, which is Ctrl+K inside
    /// Lanes. Ctrl+Alt+Space is taken: Claude itself opens its quick entry with it.
    /// </summary>
    public static ShortcutBindings Defaults() => new()
    {
        ByTarget =
        {
            [ShortcutTarget.Panel] = new KeyShortcut(0x4C, ShortcutModifiers.Control | ShortcutModifiers.Alt, "L"),
            [ShortcutTarget.Palette] = new KeyShortcut(0x4B, ShortcutModifiers.Control | ShortcutModifiers.Alt, "K"),
        },
    };

    public bool Prune(ISet<string> profiles, ISet<string> scenes)
    {
        var before = ByTarget.Count;
        foreach (var key in ByTarget.Keys.ToList())
        {
            var keep = key switch
            {
                ShortcutTarget.Panel or ShortcutTarget.Palette or ShortcutTarget.NextAccount or ShortcutTarget.PreviousAccount => true,
                _ when key.StartsWith("profile:", StringComparison.Ordinal) => profiles.Contains(key[8..]),
                _ when key.StartsWith("scene:", StringComparison.Ordinal) => scenes.Contains(key[6..]),
                _ => false,
            };
            if (!keep) ByTarget.Remove(key);
        }
        return ByTarget.Count != before;
    }
}

public static class AccountCycle
{
    /// <summary>The next (or previous) running account after <paramref name="current"/>, in the user's order.</summary>
    public static string? Target(string? current, ISet<string> open, IReadOnlyList<string> order, bool forward)
    {
        var cycle = order.Where(open.Contains).ToList();
        if (cycle.Count == 0) return null;
        var index = current == null ? -1 : cycle.IndexOf(current);
        if (index < 0) return forward ? cycle[0] : cycle[^1];
        return cycle[(index + (forward ? 1 : cycle.Count - 1)) % cycle.Count];
    }
}
