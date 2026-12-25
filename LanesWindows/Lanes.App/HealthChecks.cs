using Lanes.App.Platform;
using Lanes.Core;

namespace Lanes.App;

/// <summary>What Lanes needs from this computer to work, and whether it has it.</summary>
static class HealthChecks
{
    /// <param name="Fix">A button that solves the problem, when there is one.</param>
    /// <param name="IsPath">The detail is a path, shown in the fixed-width font.</param>
    public sealed record Check(bool Ok, string Title, string Detail, string Icon, (string Title, Action Run)? Fix = null, bool IsPath = false);

    static (DateTime At, AppController Controller, int Count) last;

    /// <summary>How many checks fail, for the sidebar. Looked up again at most every ten seconds.</summary>
    public static int Problems(AppController controller)
    {
        if (last.Controller != controller || DateTime.Now - last.At > TimeSpan.FromSeconds(10))
            last = (DateTime.Now, controller, Run(controller, _ => { }).Count(c => !c.Ok));
        return last.Count;
    }

    public static void Forget() => last = default;

    /// <param name="showPage">Opens a Lanes page, for fixes that are a setting.</param>
    public static List<Check> Run(AppController controller, Action<string> showPage)
    {
        var checks = new List<Check>();
        var download = (L.T("Download"), (Action)(() => AppController.OpenUrl("https://claude.ai/download")));
        checks.Add(controller.Installation switch
        {
            ClaudeInstallation.Standard s => new(true, L.S("Claude uygulaması", "Claude app"), s.LauncherPath, "desktop", IsPath: true),
            _ => new(false, L.T("ClaudeMissingTitle"), L.T("ClaudeMissingBody"), "desktop", download),
        });

        var routing = controller.Settings.LinkRoutingEnabled;
        var ours = controller.LinksReachLanes;
        var missing = controller.Installation is not ClaudeInstallation.Standard;
        checks.Add(new(!routing || ours || missing, L.S("claude:// bağlantıları", "claude:// links"),
            !routing ? L.S("Yönlendirme kapalı. Bağlantıları Claude'un kendisi açar.", "Routing is off. Claude itself opens the links.")
            : missing ? L.S("Claude kurulunca Lanes yönlendirir.", "Lanes routes them once Claude is installed.")
            : ours ? L.S("Lanes yönlendiriyor.", "Lanes routes them.")
            : controller.LinksNeedChoice ? AppController.HowToChooseLanes
            : L.S("Claude bağlantıları geri aldı. Lanes birkaç saniye içinde yeniden alır.", "Claude took the links back. Lanes takes them again in a few seconds."), "link",
            controller.LinksNeedChoice ? (L.T("ChooseLanes"), controller.ChooseLanesForLinks) : null));

        var helper = controller.HasBrowserHelper;
        var support = controller.Settings.BrowserHostEnabled;
        var strangers = support && helper ? controller.Browsers().Where(b => b.State != BrowserRegistration.State.Current).Select(b => b.Browser.DisplayName).ToList() : [];
        checks.Add(new(!support || helper && strangers.Count == 0, L.S("Tarayıcı yardımcısı", "Browser helper"),
            !support ? L.S("Eklenti desteği kapalı.", "Extension support is off.")
            : !helper ? L.S("Yardımcı program bu kurulumda yok. Lanes'i kurulum dosyasıyla yeniden kur.", "The helper is missing from this install. Install Lanes again with its installer.")
            : controller.Browsers().Count == 0 ? L.S("Kurulu. Bu bilgisayarda Chrome, Edge, Brave ya da Chromium bulunamadı.", "Installed. Chrome, Edge, Brave or Chromium wasn't found on this computer.")
            : strangers.Count == 0 ? L.S("Kurulu ve tarayıcılara tanıtılmış.", "Installed and known to your browsers.")
            : L.S($"Şu tarayıcılar yardımcıyı tanımıyor: {string.Join(", ", strangers)}.", $"These browsers don't know the helper: {string.Join(", ", strangers)}."), "globe",
            strangers.Count == 0 ? null : (L.S("Entegrasyonları aç", "Open Integrations"), () => showPage("integrations"))));

        var conflicts = controller.HotkeyConflicts.Select(controller.ShortcutName).ToList();
        checks.Add(new(conflicts.Count == 0, L.S("Kısayollar", "Shortcuts"),
            conflicts.Count == 0 ? L.S("Hepsi çalışıyor.", "All of them work.")
            : L.S("Başka bir program şu kısayolları kullanıyor: ", "Another program uses these shortcuts: ") + string.Join(", ", conflicts) + ".", "keyboard",
            conflicts.Count == 0 ? null : (L.S("Değiştir", "Change"), () => showPage("settings:shortcuts"))));

        checks.Add(controller.LoadError == null
            ? new(true, L.S("Hesap listesi", "Account list"), controller.Paths.ProfilesFile, "list", IsPath: true)
            : new(false, L.S("Hesap listesi okunamadı", "The account list couldn't be read"),
                controller.LoadError, "list",
                (L.S("Klasörü aç", "Open the folder"), () => controller.ShowFolder(controller.Paths.Root, ours: true))));

        if (controller.Settings.SetAside != null)
            checks.Add(new(false, L.S("Ayarlar okunamadı", "The settings couldn't be read"), controller.Settings.FromBackup
                ? L.S("Lanes eski dosyayı kendi klasöründe sakladı ve son yedeği kullandı.", "Lanes kept the old file in its folder and used its last backup.")
                : L.S("Lanes eski dosyayı kendi klasöründe sakladı ve varsayılan ayarlarla başladı.", "Lanes kept the old file in its folder and started with the default settings."), "settings",
                (L.S("Klasörü aç", "Open the folder"), () => controller.ShowFolder(controller.Paths.Root, ours: true))));

        foreach (var account in controller.Library.ActiveProfiles.Where(p => p.ExpectedEmailDomains.Count > 0))
        {
            if (ClaudeCodeAccount.Read(controller.Paths.ClaudeCodeAccountFile(account)) is not { } signedIn) continue;
            var expected = account.ExpectsEmail(signedIn.Email);
            checks.Add(new(expected, L.S($"{account.Name}: Claude Code girişi", $"{account.Name}: Claude Code sign-in"),
                expected ? signedIn.Email : L.S($"{signedIn.Email} ile giriş yapılmış. Beklenen: {string.Join(", ", account.ExpectedEmailDomains)}.",
                    $"Signed in as {signedIn.Email}. Expected: {string.Join(", ", account.ExpectedEmailDomains)}."), "person",
                expected ? null : (L.S("Hesabı aç", "Open the account"), () => showPage("account:" + account.Id))));
        }
        return checks;
    }
}
