using Lanes.Core;

namespace Lanes.App;

sealed partial class AppController
{
    /// <summary>Set by the single window while it holds accounts; their buttons stay off the taskbar.</summary>
    public Func<Profile, bool>? SingleWindowOwns { get; set; }

    bool SingleWindowHidden(Profile profile) => Settings.SingleWindow && SingleWindowOwns?.Invoke(profile) == true;
}

sealed partial class AppController
{
    public void SetHotkeyConflicts(List<string> failed)
    {
        HotkeyConflicts = failed;
        if (failed.Count > 0)
            Notify?.Invoke("Lanes", L.S("Bazı kısayolları başka bir program kullanıyor. Ayarlar'dan değiştirebilirsin.",
                "Another program uses some of your shortcuts. You can change them in Settings."), null);
    }
}
