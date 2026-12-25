using System.Globalization;

namespace Lanes.App;

/// <summary>Lanes speaks Turkish when Windows does, English otherwise. Same wording as the Mac app.</summary>
static class L
{
    public static bool Turkish { get; set; } = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "tr";

    static readonly Dictionary<string, (string Tr, string En)> Table = new()
    {
        ["MainAccount"] = ("Ana hesap", "Main account"),
        ["Accounts"] = ("Hesaplar", "Accounts"),
        ["AddAccount"] = ("Hesap ekle", "Add account"),
        ["Open"] = ("Aç", "Open"),
        ["BringForward"] = ("Öne getir", "Bring forward"),
        ["Edit"] = ("Düzenle…", "Edit…"),
        ["Delete"] = ("Sil…", "Delete…"),
        ["MoveUp"] = ("Yukarı taşı", "Move up"),
        ["MoveDown"] = ("Aşağı taşı", "Move down"),
        ["OpenFolder"] = ("Claude klasörünü göster", "Show the Claude folder"),
        ["Running"] = ("Açık", "Open"),
        ["NotRunning"] = ("Kapalı", "Closed"),
        ["ShowLanes"] = ("Lanes'i göster", "Show Lanes"),
        ["Quit"] = ("Lanes'ten çık", "Quit Lanes"),
        ["StartWithWindows"] = ("Windows açılınca başlat", "Start with Windows"),
        ["Name"] = ("Ad", "Name"),
        ["Email"] = ("E-posta (isteğe bağlı)", "Email (optional)"),
        ["Color"] = ("Renk", "Color"),
        ["Letter"] = ("Harf", "Letter"),
        ["Clear"] = ("Temizle", "Clear"),
        ["Save"] = ("Kaydet", "Save"),
        ["Cancel"] = ("Vazgeç", "Cancel"),
        ["DeleteTitle"] = ("“{0}” silinsin mi?", "Delete “{0}”?"),
        ["DeleteBody"] = ("Hesabın Claude ve Claude Code klasörleri Geri Dönüşüm Kutusu'na taşınır. Claude hesabının kendisi silinmez.",
                          "The account's Claude and Claude Code folders go to the Recycle Bin. The Claude account itself is not deleted."),
        ["ClaudeMissingTitle"] = ("Claude bulunamadı", "Claude not found"),
        ["ClaudeMissingBody"] = ("Lanes, Claude masaüstü uygulamasıyla çalışır. claude.ai/download adresinden Windows sürümünü kur.",
                                 "Lanes works with the Claude desktop app. Install the Windows version from claude.ai/download."),
        ["ChooseLanesTitle"] = ("Bağlantılar henüz Lanes'e gelmiyor", "Links don't reach Lanes yet"),
        ["ChooseLanesBody"] = ("Bağlantıları hangi programın açacağını Windows'ta sen seçiyorsun. Windows ayarlarını aç, CLAUDE satırındaki düğmeye bas ve Lanes'i seç.",
                               "In Windows, you choose the app that opens the links. Open the Windows settings, press the button in the CLAUDE row and choose Lanes."),
        ["ChooseLanesBody10"] = ("Bağlantıları hangi programın açacağını Windows'ta sen seçiyorsun. Windows ayarlarını aç, sayfanın altından protokole göre seçime geç ve CLAUDE satırında Lanes'i seç.",
                                 "In Windows, you choose the app that opens the links. Open the Windows settings, choose default apps by protocol at the bottom of the page and pick Lanes in the CLAUDE row."),
        ["ChooseLanes"] = ("Windows ayarlarını aç", "Open Windows settings"),
        ["Download"] = ("İndir", "Download"),
        ["Recheck"] = ("Yeniden denetle", "Check again"),
        ["MainAccountHint"] = ("Claude'un kendi klasörünü kullanır", "Uses Claude's own folder"),
        ["TrayTip"] = ("Lanes, {0} hesap açık", "Lanes, {0} open"),
    };

    public static string T(string key) => Table.TryGetValue(key, out var v) ? (Turkish ? v.Tr : v.En) : key;
    public static string S(string tr, string en) => Turkish ? tr : en;
    public static string F(string key, params object[] args) => string.Format(T(key), args);
}
