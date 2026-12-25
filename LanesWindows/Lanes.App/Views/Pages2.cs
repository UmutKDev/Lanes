using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Lanes.App.Platform;
using Lanes.Core;

namespace Lanes.App;

sealed partial class MainWindow
{
    // MARK: Integrations

    UIElement IntegrationsPage()
    {
        var s = controller.Settings;
        var body = new StackPanel();
        body.Children.Add(Section(L.S("Chrome ve Edge eklentisi", "Chrome and Edge extension")));
        body.Children.Add(Hint(L.S("Lanes eklentisi claude.ai'de hesaplar arasında geçiş yapar ve oturumları bu bilgisayarda, Windows'un şifrelemesiyle saklar. Lanes, eklentinin konuştuğu küçük yardımcıyı tarayıcılara tanıtır.",
            "The Lanes extension switches between accounts on claude.ai and keeps sessions on this computer, sealed with Windows' encryption. Lanes registers the small helper the extension talks to.")));
        body.Children.Add(Toggle(L.S("Eklenti desteğini aç", "Turn on extension support"), s.BrowserHostEnabled, v => s.BrowserHostEnabled = v));
        if (!BrowserRegistration.HostAvailable)
            body.Children.Add(Hint(L.S("Yardımcı program bu kurulumda yok. Lanes'i kurulum dosyasıyla yeniden kur.", "The helper is missing from this install. Reinstall Lanes with the installer.")));
        foreach (var browser in BrowserHost.Browsers)
        {
            if (!BrowserRegistration.IsInstalled(browser)) continue;
            var state = BrowserRegistration.StateOf(browser, controller.Paths) switch
            {
                BrowserRegistration.State.Current => L.S("hazır", "ready"),
                BrowserRegistration.State.Outdated => L.S("güncellenecek", "will update"),
                BrowserRegistration.State.Foreign => L.S("başka bir program kullanıyor", "used by another program"),
                _ => L.S("kurulu değil", "not set up"),
            };
            var dock = new DockPanel();
            if (browser.Id == "edge")
            {
                var store = Ui.Button(L.S("Eklentiyi Edge'e Ekle", "Get the Edge Add-on"), () => AppController.OpenUrl(BrowserHost.EdgeStoreUrl));
                DockPanel.SetDock(store, Dock.Right);
                dock.Children.Add(store);
            }
            dock.Children.Add(Ui.Text($"{browser.DisplayName}: {state}", 13));
            body.Children.Add(Card(dock));
        }

        body.Children.Add(Section(L.S("Claude Code bildirimleri", "Claude Code notifications")));
        body.Children.Add(Hint(L.S("Lanes'ten açtığın Claude Code oturumları, yanıtı bitince ya da onay beklerken hesabın adıyla bildirim gösterir. Hesabın kendi ayarlarına dokunulmaz.",
            "Claude Code sessions you open from Lanes show a notification in the account's name when they finish or wait for approval. The account's own settings are not touched.")));
        body.Children.Add(Toggle(L.S("Yanıt bitince haber ver", "Tell me when a reply is done"), s.DoneNotifications, v => s.DoneNotifications = v));
        body.Children.Add(Toggle(L.S("Onay beklerken haber ver", "Tell me when it waits for approval"), s.WaitingNotifications, v => s.WaitingNotifications = v));
        body.Children.Add(Toggle(L.S("Terminal öndeyken de haber ver", "Notify even when a terminal is in front"), s.NotifyWhenTerminalInFront, v => s.NotifyWhenTerminalInFront = v));

        body.Children.Add(Section("lanes://"));
        body.Children.Add(Hint(L.S("lanes://open?account=<ad> bir hesabı açar, lanes://show?page=settings bir sayfayı gösterir. Kısayollar ve betikler için.",
            "lanes://open?account=<name> opens an account, lanes://show?page=settings shows a page. For shortcuts and scripts.")));
        return PageFrame(L.S("Entegrasyonlar", "Integrations"), body);
    }

    // MARK: Health

    UIElement HealthPage()
    {
        var body = new StackPanel();
        void Line(bool ok, string title, string detail)
        {
            var dock = new DockPanel();
            var mark = Ui.Text(ok ? "✓" : "!", 16, FontWeights.Bold, ok ? Ui.Brush(ProfileColor.Green) : Ui.Brush(ProfileColor.Orange));
            mark.Width = 24;
            DockPanel.SetDock(mark, Dock.Left);
            dock.Children.Add(mark);
            var texts = new StackPanel();
            texts.Children.Add(Ui.Text(title, 13, FontWeights.SemiBold));
            texts.Children.Add(Ui.Text(detail, 12, brush: Subtle));
            dock.Children.Add(texts);
            body.Children.Add(Card(dock));
        }
        var install = controller.Installation;
        Line(install is ClaudeInstallation.Standard, L.S("Claude masaüstü uygulaması", "Claude desktop app"), install switch
        {
            ClaudeInstallation.Standard st => st.LauncherPath,
            ClaudeInstallation.StorePackage => L.T("StoreBody"),
            _ => L.T("ClaudeMissingBody"),
        });
        var claudeCommand = ProtocolRegistry.Command("claude");
        var routing = controller.Settings.LinkRoutingEnabled;
        Line(!routing || ProtocolRegistry.IsOurs(claudeCommand), L.S("claude:// bağlantıları", "claude:// links"),
            routing ? (ProtocolRegistry.IsOurs(claudeCommand) ? L.S("Lanes yönlendiriyor.", "Lanes routes them.") : L.S("Claude geri aldı; Lanes birkaç saniye içinde yeniden alır.", "Claude took them back; Lanes takes them again in a few seconds."))
                    : L.S("Yönlendirme kapalı; bağlantıları ana hesap açar.", "Routing is off; the main account opens links."));
        Line(BrowserRegistration.HostAvailable, L.S("Tarayıcı yardımcısı", "Browser helper"), BrowserRegistration.HostExecutable);
        Line(controller.HotkeyConflicts.Count == 0, L.S("Kısayollar", "Shortcuts"),
            controller.HotkeyConflicts.Count == 0 ? L.S("Hepsi çalışıyor.", "All of them work.") : L.S("Başka bir programın tuttuğu kısayollar: ", "Held by another program: ") + string.Join(", ", controller.HotkeyConflicts));
        Line(controller.LoadError == null, "profiles.json", controller.LoadError ?? controller.Paths.ProfilesFile);
        foreach (var p in controller.Library.ActiveProfiles)
        {
            var cc = ClaudeCodeAccount.Read(controller.Paths.ClaudeCodeAccountFile(p));
            if (cc == null || p.ExpectedEmailDomains.Count == 0) continue;
            Line(p.ExpectsEmail(cc.Email), $"{p.Name}: Claude Code", cc.Email);
        }
        body.Children.Add(Ui.Button(L.S("Lanes klasörünü aç", "Open the Lanes folder"), () => AppController.OpenInExplorer(controller.Paths.Root)));
        return PageFrame(L.S("Sistem Durumu", "Health"), body);
    }

    // MARK: Settings

    UIElement SettingsPage()
    {
        var s = controller.Settings;
        var body = new StackPanel();
        body.Children.Add(Section(L.S("Genel", "General")));
        var language = new ComboBox { Width = 200, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 2, 0, 8) };
        foreach (var (value, label) in new[] { (AppLanguage.System, L.S("Windows'a göre", "Follow Windows")), (AppLanguage.Turkish, "Türkçe"), (AppLanguage.English, "English") })
            language.Items.Add(new ComboBoxItem { Content = label, Tag = value });
        language.SelectedItem = language.Items.OfType<ComboBoxItem>().First(i => (AppLanguage)i.Tag == s.Language);
        language.SelectionChanged += (_, _) => { s.Language = (AppLanguage)((ComboBoxItem)language.SelectedItem).Tag; controller.SaveSettings(); RebuildSidebar(); };
        body.Children.Add(Ui.Text(L.S("Dil", "Language"), 12, FontWeights.SemiBold));
        body.Children.Add(language);
        var theme = new ComboBox { Width = 200, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 2, 0, 8) };
        foreach (var (value, label) in new[] { (AppTheme.System, L.S("Windows'a göre", "Follow Windows")), (AppTheme.Light, L.S("Açık", "Light")), (AppTheme.Dark, L.S("Koyu", "Dark")) })
            theme.Items.Add(new ComboBoxItem { Content = label, Tag = value });
        theme.SelectedItem = theme.Items.OfType<ComboBoxItem>().First(i => (AppTheme)i.Tag == s.Theme);
        theme.SelectionChanged += (_, _) =>
        {
            s.Theme = (AppTheme)((ComboBoxItem)theme.SelectedItem).Tag;
            controller.SaveSettings();
            Dispatcher.BeginInvoke(() => Theme.Apply(s.Theme));
        };
        body.Children.Add(Ui.Text(L.S("Görünüm", "Appearance"), 12, FontWeights.SemiBold));
        body.Children.Add(theme);
        body.Children.Add(Toggle(L.T("StartWithWindows"), s.StartsWithWindows, v => s.StartsWithWindows = v));
        body.Children.Add(Toggle(L.S("Tek pencere: bütün hesaplar bir Lanes penceresinde", "Single window: every account in one Lanes window"), s.SingleWindow, v =>
        {
            s.SingleWindow = v;
            if (v) Dispatcher.BeginInvoke(() => ((App)Application.Current).ShowSingleWindow());
        }));
        body.Children.Add(Toggle(L.S("Ön planda geçen süreyi kaydet", "Record time in front"), s.TracksFrontTime, v => s.TracksFrontTime = v));
        body.Children.Add(Toggle(L.S("Claude Code proje süresini kaydet", "Record Claude Code project time"), s.TracksProjectTime, v => s.TracksProjectTime = v));

        body.Children.Add(Section(L.S("Kısayollar", "Shortcuts")));
        body.Children.Add(Hint(L.S("Bir kutuya tıklayıp yeni tuşlara bas. Ctrl, Alt ya da Win gerekir; F1–F24 tek başına olur. Silmek için Delete'e bas.",
            "Click a box and press the new keys. Ctrl, Alt or Win is needed; F1–F24 work alone. Press Delete to clear.")));
        var targets = new List<(string Target, string Label)>
        {
            (ShortcutTarget.Panel, L.S("Lanes'i göster", "Show Lanes")),
            (ShortcutTarget.Palette, L.S("Komut paleti", "Command palette")),
            (ShortcutTarget.NextAccount, L.S("Sonraki açık hesap", "Next open account")),
            (ShortcutTarget.PreviousAccount, L.S("Önceki açık hesap", "Previous open account")),
        };
        targets.AddRange(controller.Library.ActiveProfiles.Select(p => (ShortcutTarget.Profile(p.Id), p.Name)));
        targets.AddRange(controller.Library.Scenes.Select(sc => (ShortcutTarget.Scene(sc.Id), L.S("Sahne: ", "Scene: ") + sc.Name)));
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) });
        for (var i = 0; i < targets.Count; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var (target, label) = targets[i];
            var t = Ui.Text(label, 13);
            t.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetRow(t, i);
            grid.Children.Add(t);
            var box = ShortcutBox(target);
            Grid.SetRow(box, i);
            Grid.SetColumn(box, 1);
            grid.Children.Add(box);
        }
        body.Children.Add(grid);

        body.Children.Add(Section(L.S("Güncellemeler", "Updates")));
        body.Children.Add(Toggle(L.S("Güncellemeleri kendiliğinden denetle", "Check for updates automatically"), s.ChecksForUpdates, v => s.ChecksForUpdates = v));
        var updateRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-6, 4, 0, 0) };
        var status = Ui.Text(L.S($"Sürüm {Updater.Current.ToString(3)}", $"Version {Updater.Current.ToString(3)}"), 13);
        status.VerticalAlignment = VerticalAlignment.Center;
        status.Margin = new Thickness(6, 0, 10, 0);
        updateRow.Children.Add(status);
        if (Updater.Available is { } release)
            updateRow.Children.Add(Ui.Button(L.S($"{release.Version.ToString(3)} sürümüne güncelle", $"Update to {release.Version.ToString(3)}"),
                () => _ = Updater.Install(release, () => Application.Current.Shutdown()), primary: true));
        else
            updateRow.Children.Add(Ui.Button(L.S("Şimdi Denetle", "Check Now"), async () =>
            {
                try { status.Text = await Updater.Check() is { } r ? L.S($"{r.Version.ToString(3)} hazır", $"{r.Version.ToString(3)} is available") : L.S("Lanes güncel.", "Lanes is up to date."); Rebuild(); }
                catch (Exception e) { status.Text = e.Message; }
            }));
        body.Children.Add(updateRow);

        body.Children.Add(Section(L.S("Tanıtım", "Tour")));
        body.Children.Add(Ui.Button(L.S("Başlangıç turunu yeniden göster", "Show the getting started tour again"), () => new TourWindow(controller) { Owner = this }.Show()));
        return PageFrame(L.S("Ayarlar", "Settings"), body);
    }

    void RebuildSidebar() => BuildSidebarItems();

    TextBox ShortcutBox(string target)
    {
        var bindings = controller.Settings.Shortcuts;
        var box = new TextBox { IsReadOnly = true, Padding = new Thickness(4), Margin = new Thickness(0, 3, 0, 3), Text = bindings.For(target)?.ToString() ?? "" };
        box.PreviewKeyDown += (_, e) =>
        {
            e.Handled = true;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return;
            if (key is Key.Delete or Key.Back) { bindings.Set(null, target); controller.SaveSettings(); box.Text = ""; return; }
            var mods = ShortcutModifiers.None;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) mods |= ShortcutModifiers.Control;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) mods |= ShortcutModifiers.Alt;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) mods |= ShortcutModifiers.Shift;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Windows)) mods |= ShortcutModifiers.Windows;
            var shortcut = new KeyShortcut(KeyInterop.VirtualKeyFromKey(key), mods, key.ToString());
            if (!shortcut.IsAllowed) return;
            try { bindings.Set(shortcut, target); controller.SaveSettings(); box.Text = shortcut.ToString(); }
            catch (ShortcutConflictException) { box.Text = L.S("Başka bir işte kullanılıyor", "Already used"); }
        };
        return box;
    }

    // MARK: Privacy

    UIElement PrivacyPage()
    {
        var body = new StackPanel();
        foreach (var (tr, en) in new[]
        {
            ("Lanes hiçbir veriyi bir sunucuya göndermez. Tek ağ isteği, güncellemeleri denetlemek için GitHub'a yapılır ve kapatılabilir.",
             "Lanes sends no data to any server. Its only network request checks GitHub for updates, and you can turn it off."),
            ("Claude'un sohbetlerini, dosyalarını ya da parolalarını okumaz. Hesapları ayırt etmek için yalnız Claude Code'un .claude.json dosyasındaki e-postayı ve Claude'un config.json dosyasındaki hesap numarasını okur.",
             "It doesn't read Claude's chats, files or passwords. To tell accounts apart it reads only the email in Claude Code's .claude.json and the account number in Claude's config.json."),
            ("Oturum listesi için Claude Code'un oturum dosyalarının adlarını ve zamanlarını, Code sekmesi kayıtlarından yalnız başlıkları okur.",
             "For the session list it reads the names and times of Claude Code's session files, and only the titles from Code tab records."),
            ("Tarayıcı eklentisinin sakladığı oturumlar bu bilgisayarda kalır ve Windows'un kullanıcıya özel şifrelemesiyle (DPAPI) korunur.",
             "Sessions the browser extension keeps stay on this computer, sealed with Windows' per-user encryption (DPAPI)."),
            ("Süre kayıtları yalnız bu bilgisayarda, Lanes klasöründe durur; 30 ve 62 günden eski kayıtlar silinir.",
             "Time records stay on this computer in the Lanes folder; records older than 30 and 62 days are deleted."),
        })
            body.Children.Add(Card(Ui.Text(L.S(tr, en), 13)));
        return PageFrame(L.S("Gizlilik", "Privacy"), body);
    }
}
