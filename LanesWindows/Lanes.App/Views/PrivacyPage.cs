using System.Windows;
using Lanes.Core;

namespace Lanes.App;

/// <summary>
/// What Lanes reads, keeps and sends. Every sentence here is a promise: when
/// the code that reads or keeps something changes, this page changes too.
/// </summary>
sealed class PrivacyPage(MainWindow window) : Page(window)
{
    protected override UIElement Build()
    {
        var settings = Controller.Settings;
        var promise = Ui.Card(Ui.Row(Ui.Stack(2, Ui.Text(L.S("Verilerin bu bilgisayarda kalır", "Your data stays on this computer"), "Subtitle"),
            Ui.Text(L.S("Lanes sohbetlerini, projelerindeki dosyaları ve parolalarını okumaz.", "Lanes doesn't read your chats, the files in your projects or your passwords."), "Body", "T2", wrap: true)),
            leading: new Glyph("shield", 20, "Ok"), minHeight: 72), 0);

        var reads = Ui.Rows(
            Fact("person", L.S("Hangi hesapla girildiği", "Who is signed in"), L.S("Claude Code'un `.claude.json` dosyasından e-posta ve hesap numarası, Claude'un `config.json` dosyasından hesap numarası.",
                "The email and account number in Claude Code's `.claude.json`, and the account number in Claude's `config.json`.")),
            Fact("history", L.S("Oturum listesi", "Session list"), L.S("`.jsonl` dosyalarının yalnız adı ve zamanı, Code sekmesinin yalnız başlıkları. Taşıdığın oturumların dosyaları kopyalanır.",
                "Only the names and times of `.jsonl` files, and only the titles in the Code tab. The files of sessions you move are copied.")),
            Fact("window", L.S("Açık pencereler", "Open windows"), L.S("Hangi Claude pencerelerinin açık olduğu ve hangi programın önde durduğu. Pencerelerin içindekilere bakmaz.",
                "Which Claude windows are open and which program is in front. It never looks at what a window shows.")));

        var keeps = Ui.Rows(
            Fact("list", L.S("Hesaplar ve ayarlar", "Accounts and settings"), L.S("Hesaplarının adı ve e-postası, kuralların, son açtığın klasörler ve taşıdığın oturumların listesi.", "The names and emails of your accounts, your rules, the folders you opened last and the sessions you moved.")),
            Fact("clock", L.S("Süre kayıtları", "Time records"), L.S($"Önde geçen süre {FrontTimeLog.KeptDays} gün, proje süresi {ProjectTimeLog.KeptDays} gün sonra silinir.", $"Time in front is deleted after {FrontTimeLog.KeptDays} days, project time after {ProjectTimeLog.KeptDays} days."),
                Ui.Button(L.S("Ayarlar", "Settings"), () => Shell.ShowPage("settings:general"), small: true)),
            Fact("link", L.S("Bağlantı günlüğü", "Link log"), L.S($"Son {LinkLog.Retention.Days} günde gelen bağlantıların türü, kaynağı ve hesabı. Adreslerin kendisi kaydedilmez.", $"The kind, source and account of the links of the last {LinkLog.Retention.Days} days. The addresses themselves aren't kept."),
                Ui.Button(L.S("Günlüğü aç", "Open the log"), () => Shell.ShowPage("links:log"), small: true)),
            Fact("lock", L.S("Tarayıcı oturumları", "Browser sessions"), L.S("Eklentinin sakladığı claude.ai oturumları Windows'un kullanıcıya özel şifrelemesiyle (DPAPI) korunur.", "The claude.ai sessions the extension saves are sealed with Windows' per-user encryption (DPAPI).")));

        var network = Ui.Rows(Fact("globe", "GitHub", L.S("Yeni sürüm var mı diye `api.github.com` adresine bakar, hesaplarınla ilgili bir şey göndermez. Kapatırsan yalnız sen isteyince bağlanır.",
            "Looks at `api.github.com` for a new version and sends nothing about your accounts. When off, it connects only when you ask."),
            Ui.Switch(settings.ChecksForUpdates, on => Then(() => { settings.ChecksForUpdates = on; Controller.SaveSettings(); }), L.S("Yeni sürümü kendiliğinden ara", "Look for new versions automatically"))));

        return Frame(L.S("Gizlilik", "Privacy"), L.S("Lanes'in okuduğu, sakladığı ve bağlandığı her şey burada yazar.", "Everything Lanes reads, keeps and connects to."), null, Ui.Stack(24,
            promise,
            Ui.Group(L.S("Okudukları", "What it reads"), reads),
            Ui.Group(L.S("Sakladıkları", "What it keeps"), keeps, action: Ui.Link(L.S("Lanes klasörünü aç", "Open the Lanes folder"), () => AppController.OpenInExplorer(Controller.Paths.Root))),
            Ui.Group(L.S("Bağlandığı tek yer", "The only place it connects to"), network)));
    }

    static FrameworkElement Fact(string icon, string title, string text, UIElement? trailing = null)
        => Ui.Row(Ui.Stack(0, Ui.Text(title, "Row"), Ui.Marked(text)), trailing, new Glyph(icon, 20, "T2"));
}
