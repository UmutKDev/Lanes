using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Lanes.Core;

namespace Lanes.App;

/// <summary>What the user can set for the whole app. Every change is saved and applied at once.</summary>
sealed class SettingsPage(MainWindow window) : Page(window)
{
    enum Part { General, Shortcuts, Updates }

    Part part;

    LanesSettings Settings => Controller.Settings;

    public override void ShowPart(string name)
    {
        if (!Enum.TryParse<Part>(name, ignoreCase: true, out var chosen) || chosen == part) return;
        part = chosen;
        StartAtTop();
    }

    void Save(Action<LanesSettings> change)
    {
        change(Settings);
        Controller.SaveSettings();
    }

    protected override UIElement Build()
    {
        var tabs = Ui.Tabs([(Part.General, L.S("Genel", "General")), (Part.Shortcuts, L.S("Kısayollar", "Shortcuts")), (Part.Updates, L.S("Güncellemeler", "Updates"))],
            part, chosen => { part = chosen; Rebuild(fromTop: true); },
            Updater.Available == null ? null : (Part.Updates, L.S("yeni sürüm hazır", "a new version is ready")));
        var content = part switch { Part.Shortcuts => Shortcuts(), Part.Updates => Updates(), _ => General() };
        return Frame(L.S("Ayarlar", "Settings"), L.S("Değişiklikler hemen uygulanır.", "Changes apply at once."), null, content, tabs);
    }

    static Glyph Icon(string name) => new(name, 20, "T2");

    // MARK: General

    UIElement General()
    {
        var language = Ui.Combo([(AppLanguage.System, L.S("Windows'a göre", "Follow Windows")), (AppLanguage.Turkish, "Türkçe"), (AppLanguage.English, "English")],
            Settings.Language, SetLanguage, 172, L.S("Dil", "Language"));
        var theme = Ui.Segments([(AppTheme.System, L.S("Windows'a göre", "Follow Windows")), (AppTheme.Light, L.S("Açık", "Light")), (AppTheme.Dark, L.S("Koyu", "Dark"))],
            Settings.Theme, SetTheme).Named(L.S("Tema", "Theme"));
        var look = Ui.Rows(
            Ui.Row(L.S("Dil", "Language"), trailing: language, leading: Icon("lang")),
            Ui.Row(L.S("Tema", "Theme"), SystemParameters.HighContrast ? L.S("Windows'un karşıtlık teması açıkken onun renkleri kullanılır.", "While a Windows contrast theme is on, its colors are used.") : null,
                theme, Icon("color")));

        var work = Ui.Rows(
            Ui.SwitchRow(L.T("StartWithWindows"), L.S("Lanes bildirim alanında hazır bekler.", "Lanes waits in the notification area."),
                Settings.StartsWithWindows, on => Then(() => Save(s => s.StartsWithWindows = on)), Icon("power")),
            Ui.SwitchRow(L.S("Tek pencere", "Single window"), L.S("Bütün hesaplar tek bir Lanes penceresinde toplanır, soldan geçiş yaparsın.", "Every account opens in one Lanes window, and you switch at its left."),
                Settings.SingleWindow, SetSingleWindow, Icon("panel")));

        var time = Ui.Rows(
            Ui.SwitchRow(L.S("Önde geçen süre", "Time in front"), L.S("Zaman Çizelgesi ve günlük süre sınırı bu kaydı kullanır. 30 gün saklanır.", "The Timesheet and the daily time limit use it. Kept for 30 days."),
                Settings.TracksFrontTime, on => Then(() => Save(s => s.TracksFrontTime = on)), Icon("clock")),
            Ui.SwitchRow(L.S("Claude Code proje süresi", "Claude Code project time"), L.S("Zaman Çizelgesi'nde hangi projede ne kadar çalıştığını gösterir. 62 gün saklanır.", "Shows in the Timesheet how long you worked on each project. Kept for 62 days."),
                Settings.TracksProjectTime, on => Then(() => Save(s => s.TracksProjectTime = on)), Icon("terminal")));

        var help = Ui.Rows(Ui.Row(L.S("Başlangıç turu", "Getting started tour"), trailing: Ui.Button(L.S("Turu aç", "Open the tour"), () => ((App)Application.Current).ShowTour(Shell), small: true), leading: Icon("tour")));

        return Ui.Stack(24,
            Ui.Group(L.S("Görünüm", "Appearance"), look),
            Ui.Group(L.S("Çalışma", "Behavior"), work),
            Ui.Group(L.S("Süre kaydı", "Time records"), time, L.S("Kayıtlar yalnız bu bilgisayarda durur. Kapatırsan önceki kayıtlar silinmez.", "Records stay on this computer. Earlier ones are kept when you turn this off.")),
            Ui.Group(L.S("Yardım", "Help"), help));
    }

    // Both wait until the control is done, because everything on screen is made again.
    void SetLanguage(AppLanguage language)
    {
        Quietly(() => Save(s => s.Language = language));
        Dispatcher.BeginInvoke(DispatcherPriority.Background, Theme.LanguageChanged);
    }

    void SetTheme(AppTheme theme)
    {
        Quietly(() => Save(s => s.Theme = theme));
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () => Theme.Apply(theme));
    }

    void SetSingleWindow(bool on)
    {
        Then(() => Save(s => s.SingleWindow = on));
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            if (on) ((App)Application.Current).ShowSingleWindow();
            else foreach (var open in Application.Current.Windows.OfType<SingleWindow>().ToList()) open.Close();
        });
    }

    // MARK: Shortcuts

    UIElement Shortcuts()
    {
        var accounts = Controller.Library.ActiveProfiles.ToList();
        var scenes = Controller.Library.Scenes;
        var global = Ui.Stack(24,
            Ui.Group("Lanes", Ui.Rows(
                ShortcutRow(ShortcutTarget.Panel, Icon("window")),
                ShortcutRow(ShortcutTarget.Palette, Icon("search")),
                ShortcutRow(ShortcutTarget.NextAccount, Icon("arrowR")),
                ShortcutRow(ShortcutTarget.PreviousAccount, Icon("arrowL")))),
            Ui.Group(L.T("Accounts"), Ui.Rows(accounts.Select(p => ShortcutRow(ShortcutTarget.Profile(p.Id), new AccountBadge(p, 20))))));

        var inside = new (string Title, string Keys)[]
        {
            (L.S("Ara ya da aç", "Search or open"), "Ctrl+K"),
            (L.S("Sayfada ara", "Search the page"), "Ctrl+F"),
            (L.S("Hesap ekle", "Add account"), "Ctrl+N"),
            (L.S("Hesap sayfası", "Account page"), "Ctrl+1…9"),
            (L.S("Ayarlar", "Settings"), L.S("Ctrl+Virgül", "Ctrl+Comma")),
            (L.S("Önceki sayfa", "Previous page"), L.S("Alt+Sol", "Alt+Left")),
            (L.S("Yenile", "Refresh"), "F5"),
        };
        var other = Ui.Stack(24,
            scenes.Count == 0 ? null : Ui.Group(L.S("Sahneler", "Scenes"), Ui.Rows(scenes.Select(s => ShortcutRow(ShortcutTarget.Scene(s.Id), Icon("scenes"), s.Name)))),
            Ui.Group(L.S("Lanes'in içinde", "Inside Lanes"), Ui.Rows(inside.Select(k => Ui.Row(Ui.Text(k.Title), Ui.KeyCaps(k.Keys), minHeight: 36)))));

        return Ui.Stack(20,
            Ui.Hint(L.S("Bu kısayollar her programda çalışır. Değiştirmek için kutuya tıkla ve yeni tuşlara bas, kaldırmak için Delete'e bas.",
                "These work in every program. To change one, click its box and press the new keys. To remove it, press Delete.")),
            new TilePanel(340, 24) { Children = { global, other } });
    }

    FrameworkElement ShortcutRow(string target, FrameworkElement icon, string? title = null)
    {
        title ??= Controller.ShortcutName(target);
        var taken = Settings.Shortcuts.For(target) != null && Controller.HotkeyConflicts.Contains(target);
        var box = new ShortcutBox(() => Settings.Shortcuts.For(target), shortcut =>
        {
            var problem = Controller.SetShortcut(target, shortcut);
            // The box keeps the focus, which holds back the usual refresh, but only now Windows told whether the keys are free.
            if (problem == null) Dispatcher.BeginInvoke(DispatcherPriority.Background, () => Rebuild());
            return problem;
        }, title);
        if (!taken) return Ui.Row(Ui.Text(title, "Row"), box, icon);
        // The reason takes the whole width under the title and the box, so it stays on one line.
        icon.Margin = new Thickness(0, 0, 14, 0);
        var line = new DockPanel { Children = { icon.Docked(Dock.Left), Ui.Split(Ui.Text(title, "Row"), box) } };
        var reason = Ui.Text(L.S("Bu tuşları başka bir program kullanıyor.", "Another program uses these keys."), "Caption", "Warn", wrap: true);
        return Ui.Row(Ui.Stack(4, line, reason.Margin(34, 0, 0)));
    }

    // MARK: Updates

    UIElement Updates() => Ui.Stack(24,
        Ui.Group(L.S("Sürüm", "Version"), VersionCard()),
        Ui.Group(L.S("Otomatik denetim", "Automatic checks"), Ui.Rows(
            Ui.SwitchRow(L.S("Yeni sürümü kendiliğinden ara", "Look for new versions automatically"),
                L.S("Açılışta ve günde bir kez GitHub'a bakar. Yeni sürüm çıkınca haber verir, sen istemeden kurmaz.", "Looks on GitHub at start and once a day. Tells you about a new version, and never installs it unasked."),
                Settings.ChecksForUpdates, on => Then(() => Save(s => s.ChecksForUpdates = on)), Icon("sync")))));

    UIElement VersionCard()
    {
        var current = $"Lanes {Updater.Current.ToString(3)}";
        var release = Updater.Available;
        var next = release == null ? current : $"Lanes {release.Version.ToString(3)}";
        var last = Settings.LastUpdateCheck is { } at ? L.S($"Son denetim: {Format.Ago(at)}", $"Last checked: {Format.Ago(at)}") : L.S("Henüz denetlenmedi", "Not checked yet");

        Button Check(string title) => Ui.Button(title, () => _ = Updater.Check(Controller));
        Button Install(string title) => Ui.Button(title, () => _ = Updater.Install(Application.Current.Shutdown), ButtonKind.Primary);
        Button? Notes(string title) => release == null ? null : Ui.Button(title, () => AppController.OpenUrl(release.PageUrl), ButtonKind.Quiet, "openExternal");

        switch (Updater.State.Phase)
        {
            case Updater.Phase.Checking:
                var waiting = Check(L.S("Şimdi denetle", "Check now"));
                waiting.IsEnabled = false;
                return Version(current, Ui.Text(L.S("Yeni sürüm aranıyor", "Looking for a new version"), "Caption"), Ui.Progress(null, L.S("Yeni sürüm aranıyor", "Looking for a new version")), waiting);

            case Updater.Phase.UpToDate:
                return Version(current, Ui.Line(12, Ui.State(L.S("Lanes güncel", "Lanes is up to date"), Tone.Ok), Ui.Text(last, "Caption")), null, Check(L.S("Şimdi denetle", "Check now")));

            case Updater.Phase.Ready:
                return Version(L.S($"{next} hazır", $"{next} is ready"),
                    Ui.Hint(L.S($"Sende {Updater.Current.ToString(3)} var. Güncellerken Lanes kapanıp yeniden açılır, açık Claude pencerelerin kapanmaz.",
                        $"You have {Updater.Current.ToString(3)}. Lanes closes and opens again for the update. Your open Claude windows stay.")),
                    null, Notes(L.S("Yenilikler", "What's new")), Install(L.S("Güncelle ve yeniden başlat", "Update and restart")));

            case Updater.Phase.Downloading:
                return Version(L.S($"{next} indiriliyor", $"Downloading {next}"), DownloadProgress(out var bar), bar, Ui.Button(L.T("Cancel"), Updater.CancelDownload));

            case Updater.Phase.Starting:
                var starting = L.S("Kurulum başlıyor. Lanes birazdan yeniden açılacak.", "The installer is starting. Lanes will be back in a moment.");
                return Version(next, Ui.Text(starting, "Caption", wrap: true), Ui.Progress(null, starting));

            case Updater.Phase.CheckFailed:
                return Version(current, Failure(L.S("Yeni sürüm aranamadı", "Couldn't look for a new version")), null, Check(L.S("Yeniden dene", "Try again")));

            case Updater.Phase.InstallFailed:
                return Version(L.S($"{next} yüklenemedi", $"{next} wasn't installed"), Failure(L.S($"{current} çalışmaya devam ediyor", $"{current} keeps working")), null,
                    Notes(L.S("İndirme sayfası", "Download page")), Install(L.S("Yeniden dene", "Try again")));

            default:
                return Version(current, Ui.Text(last, "Caption"), null, Check(L.S("Şimdi denetle", "Check now")));
        }
    }

    /// <summary>The logo, a version and where its update stands, with what can be done now at the right.</summary>
    static Border Version(string title, UIElement state, ProgressBar? progress, params UIElement?[] actions)
    {
        var texts = Ui.Stack(4, Ui.Text(title, "Subtitle"), state);
        texts.VerticalAlignment = VerticalAlignment.Center;
        var about = new DockPanel { Children = { new LanesLogo(40).Margin(0, 0, 16).Docked(Dock.Left), texts } };
        var card = new Grid { Children = { new BesidePanel(about, Ui.Line(8, actions), room: 240) } };
        if (progress != null)
        {
            // In the card's padding, so that the card keeps its height while the bar comes and goes.
            progress.VerticalAlignment = VerticalAlignment.Bottom;
            card.Children.Add(progress.Margin(0, 0, 0, -10));
        }
        return Ui.Card(card);
    }

    /// <summary>The percentage and the bar. They follow the download by themselves, without the page being built again.</summary>
    static TextBlock DownloadProgress(out ProgressBar bar)
    {
        var text = Ui.Text("", "Caption").Digits();
        var progress = bar = Ui.Progress(0, L.S("İndirme", "Download"));
        void Show()
        {
            text.Text = Updater.Percent is { } p ? L.S($"%{p}", $"{p}%") : L.S("İndiriliyor", "Downloading");
            progress.IsIndeterminate = Updater.Percent == null;
            progress.Value = (Updater.Percent ?? 0) / 100.0;
        }
        bar.Loaded += (_, _) => { Updater.Progressed -= Show; Updater.Progressed += Show; Show(); };
        bar.Unloaded += (_, _) => Updater.Progressed -= Show;
        Show();
        return text;
    }

    static StackPanel Failure(string outcome)
    {
        var installing = Updater.State.Phase == Updater.Phase.InstallFailed;
        var reason = Updater.State.Problem switch
        {
            Updater.Problem.Busy => L.S("GitHub bu ağdan gelen istekleri bir süre için sınırladı. Bir saat sonra yeniden dene.", "GitHub limits requests from this network for a while. Try again in an hour."),
            Updater.Problem.BadAnswer => L.S("GitHub beklenmedik bir yanıt verdi. Biraz sonra yeniden dene.", "GitHub gave an unexpected answer. Try again a little later."),
            Updater.Problem.Disk => L.S("Kurulum dosyası kaydedilemedi. Diskte boş yer olduğundan emin ol.", "The installer couldn't be saved. Make sure there is free space on the disk."),
            Updater.Problem.Unfinished => L.S("Kurulum tamamlanamadı. Yeniden dene ya da indirme sayfasından kur.", "The installer didn't finish. Try again, or install it from the download page."),
            Updater.Problem.Installer => L.S("Kurulum başlatılamadı. Bir güvenlik programı engellemiş olabilir.", "The installer couldn't start. A security program may have stopped it."),
            _ when installing => L.S("İndirme tamamlanamadı. İnternet bağlantını denetle.", "The download didn't finish. Check your internet connection."),
            _ => L.S("GitHub'a ulaşılamadı. İnternet bağlantını denetle.", "GitHub couldn't be reached. Check your internet connection."),
        };
        return Ui.Stack(2, Ui.State(outcome, installing ? Tone.Info : Tone.Warn), Ui.Hint(reason));
    }
}
