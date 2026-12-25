using Lanes.Core;

namespace Lanes.App;

sealed partial class AppController
{
    /// <summary>Set by the single window while it holds accounts; their buttons stay off the taskbar.</summary>
    public Func<Profile, bool>? SingleWindowOwns { get; set; }

    /// <summary>Opens a page of the main window, also while Lanes works in a single window.</summary>
    public void OpenPage(string page) => ShowPage?.Invoke(page);

    bool SingleWindowHidden(Profile profile) => Settings.SingleWindow && SingleWindowOwns?.Invoke(profile) == true;
}

sealed partial class AppController
{
    /// <summary>What a shortcut does, in words: "Komut paleti", an account's name, "Sahne: Sabah".</summary>
    public string ShortcutName(string target) => target switch
    {
        ShortcutTarget.Panel => L.S("Lanes'i göster", "Show Lanes"),
        ShortcutTarget.Palette => L.S("Komut paleti", "Command palette"),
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
        HotkeyConflicts = failed;
        if (failed.Count > 0)
            Notify?.Invoke("Lanes", L.S("Bazı kısayolları başka bir program kullanıyor. Ayarlar sayfasından değiştirebilirsin.",
                "Another program uses some of your shortcuts. You can change them in Settings."), null);
    }
}
