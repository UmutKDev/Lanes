using System.Windows;
using System.Windows.Controls;
using Lanes.App.Platform;
using Lanes.Core;

namespace Lanes.App;

/// <summary>What Lanes does together with browsers, Claude Code and scripts.</summary>
sealed class IntegrationsPage(MainWindow window) : Page(window)
{
    LanesSettings Settings => Controller.Settings;

    static Glyph Icon(string name) => new(name, 20, "T2");

    void Save(Action change) => Then(() => { change(); Controller.SaveSettings(); });

    protected override UIElement Build() => Frame(L.S("Entegrasyonlar", "Integrations"), L.S("Lanes'i tarayıcına, Claude Code'a ve betiklerine bağla.", "Connect Lanes to your browser, Claude Code and your scripts."), null, Ui.Stack(24,
        Settings.BrowserHostEnabled && !Controller.HasBrowserHelper ? Ui.InfoBar(Tone.Warn, L.S("Tarayıcı yardımcısı bu kurulumda yok", "This install has no browser helper"),
            L.S("Eklentinin çalışması için Lanes'i kurulum dosyasıyla yeniden kur.", "Install Lanes again with its installer to make the extension work.")) : null,
        Ui.Group(L.S("Tarayıcı eklentisi", "Browser extension"), BrowserRows()),
        Ui.Group(L.S("Claude Code bildirimleri", "Claude Code notifications"), Notifications(), L.S("Lanes'ten açtığın Claude Code oturumlarında çalışır. Hesabın kendi ayarları değişmez.", "For Claude Code sessions you open from Lanes. The account's own settings don't change.")),
        Ui.Group(L.S("lanes:// adresleri", "lanes:// addresses"), Addresses(), L.S("Kısayollarda ve betiklerde kullanabilirsin.", "For shortcuts and scripts."))));

    // MARK: Browsers

    UIElement BrowserRows()
    {
        var browsers = Controller.Browsers();
        var support = Ui.SwitchRow(L.S("Eklenti desteği", "Extension support"),
            L.S("Eklenti claude.ai'de hesap değiştirir. Oturumlar bu bilgisayarda şifreli durur.", "The extension switches accounts on claude.ai. Sessions stay on this computer, encrypted."),
            Settings.BrowserHostEnabled, on => Save(() => Settings.BrowserHostEnabled = on), Icon("globe"));
        UIElement none = Ui.Row(Ui.Text(L.S("Bu bilgisayarda Chrome, Edge, Brave ya da Chromium bulunamadı.", "Chrome, Edge, Brave or Chromium wasn't found on this computer."), "Body", "T2", wrap: true), leading: Icon("info"));
        return Ui.Rows([support, .. browsers.Count == 0 ? [none] : browsers.Select(b => BrowserRow(b.Browser, b.State))]);
    }

    UIElement BrowserRow(BrowserHost.Browser browser, BrowserRegistration.State state)
    {
        var on = Settings.BrowserHostEnabled;
        UIElement status = state switch
        {
            BrowserRegistration.State.Foreign => Ui.State(L.S("Başka bir program kullanıyor", "Used by another program"), Tone.Warn),
            _ when !on => Ui.Text(L.S("Kapalı", "Off"), "Caption", "T3"),
            BrowserRegistration.State.Current => Ui.State(L.S("Hazır", "Ready"), Tone.Ok),
            BrowserRegistration.State.Outdated => Ui.Text(L.S("Lanes yeniden açılınca güncellenir", "Updates when Lanes starts again"), "Caption"),
            _ => Ui.Text(L.S("Hazır değil", "Not ready"), "Caption"),
        };
        var store = browser.Id == "edge" && on ? Ui.Button(L.S("Edge'e ekle", "Add to Edge"), () => AppController.OpenUrl(BrowserHost.EdgeStoreUrl), small: true) : null;
        return Ui.Row(browser.DisplayName, trailing: Ui.Line(16, status, store), leading: Icon("window"));
    }

    // MARK: Claude Code

    UIElement Notifications() => Ui.Rows(
        Ui.SwitchRow(L.S("Yanıt bitince haber ver", "Tell me when a reply is done"), null, Settings.DoneNotifications, on => Save(() => Settings.DoneNotifications = on), Icon("checkCircle")),
        Ui.SwitchRow(L.S("Onay beklerken haber ver", "Tell me when it waits for approval"), null, Settings.WaitingNotifications, on => Save(() => Settings.WaitingNotifications = on), Icon("hourglass")),
        Ui.SwitchRow(L.S("Terminal öndeyken de haber ver", "Tell me even when a terminal is in front"), L.S("Kapalıysa terminal ya da VS Code öndeyken bildirim gelmez.", "When off, nothing is shown while a terminal or VS Code is in front."),
            Settings.NotifyWhenTerminalInFront, on => Save(() => Settings.NotifyWhenTerminalInFront = on), Icon("terminal"), enabled: Settings.DoneNotifications || Settings.WaitingNotifications));

    // MARK: Addresses

    UIElement Addresses()
    {
        var account = Controller.Library.ActiveProfiles.FirstOrDefault(p => !p.IsDefault) ?? Controller.Library.ActiveProfiles.First();
        return Ui.Rows(
            Address($"lanes://open?account={InAddress(account.Name)}", L.S("Hesabı açar", "Opens the account")),
            Address("lanes://show?page=timesheet", L.S("Sayfayı gösterir", "Shows the page")));
    }

    static UIElement Address(string address, string what) => Ui.Row(Ui.Text(address, "Mono", "T1").Tip(address), Ui.Line(12, Ui.Text(what, "Caption"), Ui.CopyButton(address).AtEdge()));

    /// <summary>A name as part of an address: letters stay readable, what an address can't hold is escaped.</summary>
    static string InAddress(string name) => string.Concat(name.EnumerateRunes().Select(r => System.Text.Rune.IsLetterOrDigit(r) ? r.ToString() : Uri.EscapeDataString(r.ToString())));
}
