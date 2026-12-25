using Lanes.Core;

namespace Lanes.App;

sealed partial class AppController
{
    /// <summary>Set by the single window while it holds accounts; their buttons stay off the taskbar.</summary>
    public Func<Profile, bool>? SingleWindowOwns { get; set; }

    /// <summary>Opens a page of the main window, also while Lanes works in a single window.</summary>
    public void OpenPage(string page) => ShowPage?.Invoke(page);

    /// <summary>The keys that open the search: the ones that work in every program, or else Lanes' own.</summary>
    public string PaletteKeys => Settings.Shortcuts.For(ShortcutTarget.Palette)?.ToString() ?? "Ctrl+K";

    bool SingleWindowHidden(Profile profile) => Settings.SingleWindow && SingleWindowOwns?.Invoke(profile) == true;
}

sealed partial class AppController
{
    /// <summary>What a shortcut does, in words: "Ara ya da aç", an account's name, "Sahne: Sabah".</summary>
    public string ShortcutName(string target) => target switch
    {
        ShortcutTarget.Panel => L.S("Lanes'i göster", "Show Lanes"),
        ShortcutTarget.Palette => L.S("Ara ya da aç", "Search or open"),
        ShortcutTarget.NextAccount => L.S("Sonraki açık hesap", "Next open account"),
        ShortcutTarget.PreviousAccount => L.S("Önceki açık hesap", "Previous open account"),
        _ when target.StartsWith("profile:", StringComparison.Ordinal) => Library.Find(target[8..])?.Name ?? L.S("Silinmiş hesap", "Deleted account"),
        _ when target.StartsWith("scene:", StringComparison.Ordinal) => L.S("Sahne: ", "Scene: ") + (Library.FindScene(target[6..])?.Name ?? L.S("silinmiş", "deleted")),
        _ => target,
    };

    /// <summary>Saves a shortcut (null removes it). Returns why it couldn't, or null.</summary>
    public string? SetShortcut(string target, KeyShortcut? shortcut)
    {
        try { Settings.Shortcuts.Set(shortcut, target); }
        catch (ShortcutConflictException e) { return L.S($"Kullanımda: {ShortcutName(e.OtherTarget)}", $"In use: {ShortcutName(e.OtherTarget)}"); }
        SaveSettings();
        return null;
    }

    public void SetHotkeyConflicts(List<string> failed)
    {
        // Said once, not each time the same keys are tried again.
        var fresh = failed.Except(HotkeyConflicts).Any();
        HotkeyConflicts = failed;
        if (fresh)
            Notify?.Invoke(L.S("Bazı kısayollar çalışmıyor", "Some shortcuts don't work"), L.S("Onları başka bir program kullanıyor. Ayarlar sayfasından değiştirebilirsin.",
                "Another program uses them. You can change them in Settings."), () => ShowPage?.Invoke("settings:shortcuts"));
    }
}
