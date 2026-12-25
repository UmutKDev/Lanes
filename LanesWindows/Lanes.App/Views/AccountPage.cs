using System.Windows;
using System.Windows.Controls;
using Lanes.App.Platform;
using Lanes.Core;

namespace Lanes.App;

/// <summary>Everything about one account. A change is saved as soon as its field is left; there is no Save button.</summary>
sealed class AccountPage(MainWindow window, string id) : Page(window)
{
    enum Part { General, Folders, Identity, Data }

    Part part;

    public override void ShowPart(string name)
    {
        if (!Enum.TryParse<Part>(name, ignoreCase: true, out var chosen) || chosen == part) return;
        part = chosen;
        StartAtTop();
    }

    void Edit(Action<Profile> change) => Controller.Edit(id, change);

    protected override UIElement Build()
    {
        if (Controller.Library.Find(id) is not { } account) return new Grid();
        var running = Controller.IsRunning(account);
        var title = Ui.Text(account.Name, "Page");
        var facts = new FactsPanel(14,
            account.IsResting(DateTimeOffset.Now) && account.LimitedUntil is { } until
                ? Ui.State(L.S($"Dinleniyor, bitiş {Format.Until(until)}", $"Resting until {Format.Until(until)}"), Tone.Warn, "moon")
                : Ui.Text(running ? L.T("Running") : L.T("NotRunning"), "Body", "T2"),
            string.IsNullOrEmpty(account.Email) ? null : Ui.Text(account.Email, "Body", "T2"),
            Controller.Settings.Shortcuts.For(ShortcutTarget.Profile(id)) is { } shortcut ? Ui.KeyCaps(shortcut.ToString()) : null);
        IEnumerable<UIElement> actions =
        [
            Ui.Button("Claude Code", () => Controller.OpenClaudeCode(account), icon: "terminal"),
            Ui.Button(running ? L.T("BringForward") : L.T("Open"), () => Controller.Open(account), ButtonKind.Primary),
            Ui.MoreButton(() => Shell.AccountMenu(account, fromList: false)),
        ];
        var tabs = Ui.Tabs([(Part.General, L.S("Genel", "General")), (Part.Folders, L.S("Klasörler", "Folders")), (Part.Identity, L.S("Kimlik", "Identity")), (Part.Data, L.S("Veriler", "Data"))],
            part, chosen => { part = chosen; Rebuild(fromTop: true); });
        UIElement content = part switch
        {
            Part.Folders => Folders(account),
            Part.Identity => Identity(account),
            Part.Data => Data(account),
            _ => new SidePanel(General(account), Aside(account), 264),
        };
        return Frame(title, facts.Margin(0, 4), actions, content, tabs, lead: new AccountBadge(account, 52, running, running));
    }

    // MARK: General

    UIElement General(Profile account)
    {
        const double field = 232;
        var name = Ui.Input(account.Name, "", text => { if (text.Trim().Length > 0) Edit(p => p.Rename(text.Trim())); else Refresh(); }, field, L.T("Name"));
        var letter = Ui.Input(account.Monogram, "", text => Edit(p => p.Monogram = text.Trim().Length > 0 ? text.Trim() : Profile.DefaultMonogram(p.Name)), 48, L.T("Letter"));
        letter.MaxLength = 2;
        letter.TextAlignment = TextAlignment.Center;
        var note = Ui.Input(account.Note ?? "", L.S("Örneğin ekip ya da proje", "Such as a team or project"), text => Edit(p => p.Note = NullIfEmpty(text)), field, L.S("Not", "Note"));

        var look = Ui.Rows(
            Ui.Row(L.T("Name"), trailing: name),
            Ui.Row(L.T("Color"), trailing: AccountFields.Colors(account.Color, color => Edit(p => p.Color = color)).Margin(-4, 0, -4, 0)),
            Ui.Row(L.T("Letter"), trailing: letter),
            Ui.Row(L.S("Hesap türü", "Account type"), trailing: AccountFields.Type(account.AccountClass, value => Edit(p => p.AccountClass = value), field)),
            Ui.Row(L.S("Not", "Note"), trailing: note));

        var target = ShortcutTarget.Profile(id);
        var limits = new List<int> { 0, 60, 120, 180, 240, 360, 480, 600 };
        if (account.DailyLimitMinutes is { } own and > 0 && !limits.Contains(own)) { limits.Add(own); limits.Sort(); }
        var use = Ui.Rows(
            Ui.Row(L.S("Kısayol", "Shortcut"), L.S("Hesabı her yerden açar ya da öne getirir.", "Opens the account or brings it forward from anywhere."),
                new ShortcutBox(() => Controller.Settings.Shortcuts.For(target), shortcut => Controller.SetShortcut(target, shortcut), L.S("Kısayol", "Shortcut"))),
            Ui.SwitchRow(L.S("Görev çubuğunda göster", "Show on the taskbar"), L.S("Kapatırsan pencereye yalnız Lanes'ten ulaşırsın.", "When off, you reach the window from Lanes only."),
                !account.HidesFromTaskbar, on => Then(() => Edit(p => p.HidesFromTaskbar = !on))),
            Ui.Row(L.S("Kullanılmayınca kapat", "Quit when unused"), L.S("Claude bir iş yaparken kapanmaz.", "Claude never quits while it is working."),
                Ui.Combo(IdleQuitPolicy.Choices.Select(m => (m, Format.Amount(m))).Prepend((0, L.S("Hiçbir zaman", "Never"))), account.IdleQuitMinutes ?? 0,
                    m => Edit(p => p.IdleQuitMinutes = m > 0 ? m : null), 172, L.S("Kullanılmayınca kapat", "Quit when unused"))),
            Ui.Row(L.S("Günlük süre sınırı", "Daily time limit"), L.S("Süre dolunca Lanes yalnız haber verir.", "Lanes only tells you when time is up."),
                Ui.Combo(limits.Select(m => (m, m == 0 ? L.S("Sınır yok", "No limit") : Format.Amount(m))), account.DailyLimitMinutes ?? 0,
                    m => Edit(p => p.DailyLimitMinutes = m > 0 ? m : null), 172, L.S("Günlük süre sınırı", "Daily time limit"))));
        return Ui.Stack(24, Ui.Group(L.S("Görünüm", "Appearance"), look), Ui.Group(L.S("Kullanım", "Use"), use));
    }

    static string? NullIfEmpty(string text) => text.Trim().Length > 0 ? text.Trim() : null;

    // MARK: The column beside it

    UIElement Aside(Profile account)
    {
        var parts = Ui.Stack(24);
        void Add(FrameworkElement? part) { if (part != null) parts.Children.Add(parts.Children.Count > 0 ? part.Margin(0, 24) : part); }
        if (Controller.Settings.TracksFrontTime) Add(TimeCard(account));

        var rows = Controller.Sessions(3, id);
        if (rows.Count > 0)
            Add(Ui.Group(L.S("Son oturumlar", "Recent sessions"), Ui.Rows(rows.Select(row => Ui.Row(
                Ui.Titles(SessionsPage.TitleOf(row), $"{SessionsPage.ProjectOf(row)}, {Format.Ago(row.Session.ModifiedAt)}", wrap: false),
                SessionsPage.ResumeButton(Controller, row).AtEdge(), minHeight: 52))),
                more: (L.S("Bu hesabın bütün oturumları", "All sessions of this account"), () => Shell.ShowPage("sessions:" + id))));

        var scenes = Controller.Library.Scenes.Where(s => s.ProfileIds.Contains(id)).Select(s => s.Name).ToList();
        var rules = Controller.Settings.LinkRules;
        var links = rules.Rules.Count(r => r.IsEnabled && r.TargetProfileId == id) + rules.ByKind.Count(k => k.Value == id) + (rules.FallbackProfileId == id ? 1 : 0);
        if (scenes.Count > 0 || links > 0)
            Add(Ui.Group(L.S("Bu hesabı kullananlar", "Used by"), Ui.Rows(
                scenes.Count > 0 ? Ui.Row(L.S("Sahneler", "Scenes"), string.Join(", ", scenes), new Glyph("chevR", 12, "T3"), new Glyph("scenes", 16, "T2"), () => Shell.ShowPage("scenes")) : null,
                links > 0 ? Ui.Row(L.S("Bağlantılar", "Links"), Format.Count(links, "kural", "rule", "rules"), new Glyph("chevR", 12, "T3"), new Glyph("link", 16, "T2"), () => Shell.ShowPage("links")) : null)));
        return parts;
    }

    FrameworkElement TimeCard(Profile account)
    {
        var today = Controller.FrontToday(account);
        var parts = new StackPanel();
        parts.Children.Add(Ui.Split(Ui.Text(L.S("Bugün", "Today"), "Row"), account.DailyLimitMinutes is { } m and > 0 ? Ui.Text(L.S($"sınır {Format.Amount(m)}", $"limit {Format.Amount(m)}"), "Caption") : null));
        parts.Children.Add(Ui.Duration(today, "Number").Margin(0, 4));
        if (account.DailyLimitMinutes is { } limit and > 0)
        {
            var left = limit * 60 - today;
            parts.Children.Add(Charts.Limit(account.Color, today / (limit * 60)).Margin(0, 8));
            parts.Children.Add(Ui.Text(left > 0 ? L.S($"{Format.Duration(left)} kaldı", $"{Format.Duration(left)} left") : L.S("Bugünün süresi doldu", "Today's time is up"), "Caption", left > 0 ? "T2" : "Bad").Margin(0, 8));
        }
        var monday = Timesheet.WeekStartContaining(DateTime.Today);
        var week = Controller.FrontWeek(account, monday);
        var most = Math.Max(week.Max(), 3600);
        var bars = new Grid { Height = 92 };
        for (var d = 0; d < 7; d++)
        {
            bars.ColumnDefinitions.Add(new ColumnDefinition());
            var day = monday.AddDays(d);
            var isToday = day == DateTime.Today;
            var used = week[d] >= 60;
            var bar = new Border { Width = 18, Height = used ? Math.Max(3, Math.Round(64 * week[d] / most)) : 2, CornerRadius = used ? new CornerRadius(3, 3, 0, 0) : new CornerRadius(1), VerticalAlignment = VerticalAlignment.Bottom };
            if (used) bar.Background = isToday ? AccountColors.Chart(account.Color) : AccountColors.Muted(account.Color);
            else bar.SetResourceReference(Border.BackgroundProperty, "Stub");
            var label = Ui.Text(Format.ShortDay(day), "Key", isToday ? "T1" : "T3").Margin(0, 8);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            if (isToday) label.FontWeight = FontWeights.SemiBold;
            var column = new DockPanel { Background = System.Windows.Media.Brushes.Transparent, Children = { label.Docked(Dock.Bottom), bar } };
            if (day <= DateTime.Today) column.Tip($"{Format.Day(day)} {Format.Duration(week[d])}");
            bars.Children.Add(column.At(d));
        }
        var hair = Ui.Hairline().Margin(-16, 14, -16, 14);
        parts.Children.Add(hair);
        parts.Children.Add(Ui.Split(Ui.Text(L.S("Bu hafta", "This week"), "Row"), Ui.Text(Format.Duration(week.Sum()), "Caption").Digits()));
        parts.Children.Add(bars.Margin(-4, 6, -4, 0));
        return Ui.Card(parts, new Thickness(16, 14, 16, 12));
    }

    // MARK: Folders

    UIElement Folders(Profile account)
    {
        var start = account.DefaultProjectFolder;
        var code = Ui.Rows(
            Ui.Row(PathTitles(L.S("Başlangıç klasörü", "Start folder"), start ?? L.S("Kullanıcı klasörün", "Your home folder"), start != null),
                Ui.Line(8, Ui.Button(L.S("Değiştir…", "Change…"), () => { if (PickFolder(start) is { } path) Edit(p => p.DefaultProjectFolder = path); }, small: true),
                    start != null ? Ui.Button(L.T("Clear"), () => Edit(p => p.DefaultProjectFolder = null), small: true) : null),
                new Glyph("folder", 20, "T2")),
            account.IsDefault ? null : Ui.SwitchRow(L.S("Ana hesabın Claude Code klasörünü paylaş", "Share the main account's Claude Code folder"),
                L.S("Oturumlar ve ayarlar iki hesapta ortak olur. Claude Code girişi de ortaktır.", "Both accounts have the same sessions and settings, and the same Claude Code sign-in."),
                account.UsesSharedClaudeCode, on => Then(() => Edit(p => p.UsesSharedClaudeCode = on)), new Glyph("link", 20, "T2")));

        var add = Ui.Button(L.S("Klasör ekle", "Add folder"), () => { if (PickFolder(start) is { } path) Edit(p => { if (!p.AllowedFolders.Contains(path)) p.AllowedFolders.Add(path); }); }, icon: "add", small: true);
        UIElement allowed = account.AllowedFolders.Count == 0
            ? Ui.Card(Ui.Text(L.S("Liste boş, bu yüzden Claude Code her klasörde açılabilir.", "The list is empty, so Claude Code may open in any folder."), "Body", "T2", wrap: true))
            : Ui.Rows(account.AllowedFolders.Select(path => Ui.Row(PathTitles(WindowsPath.FileName(path), path, true),
                Ui.Line(2, Ui.IconButton("folderOpen", L.S("Klasörü göster", "Show the folder"), () => Controller.ShowFolder(path)).Named(L.S($"{WindowsPath.FileName(path)}, klasörü göster", $"{WindowsPath.FileName(path)}, show the folder")),
                    Ui.IconButton("dismiss", L.S("Listeden çıkar", "Remove from the list"), () => Edit(p => p.AllowedFolders.Remove(path))).Named(L.S($"{WindowsPath.FileName(path)}, listeden çıkar", $"{WindowsPath.FileName(path)}, remove from the list"))).AtEdge(),
                new Glyph("folder", 20, "T2"))));
        return Ui.Stack(24, Ui.Group("Claude Code", code),
            Ui.Group(L.S("İzinli klasörler", "Allowed folders"), allowed, L.S("Claude Code bu hesapla yalnız bu klasörlerde ve alt klasörlerinde açılır.", "With this account Claude Code opens only in these folders and the folders inside them."), add));
    }

    static StackPanel PathTitles(string title, string path, bool isPath) => Ui.Stack(1, Ui.Text(title, "Row"), Ui.Text(path, isPath ? "Mono" : "Caption").Tip(path));

    string? PickFolder(string? from)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { InitialDirectory = from ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) };
        return dialog.ShowDialog(Shell) == true ? dialog.FolderName : null;
    }

    // MARK: Identity

    UIElement Identity(Profile account)
    {
        const double field = 280;
        var email = Ui.Input(account.Email ?? "", L.S("ad@ornek.com", "name@example.com"), text => Edit(p => p.Email = NullIfEmpty(text)), field, L.S("E-posta", "Email"));
        var domains = Ui.Input(string.Join(", ", account.ExpectedEmailDomains), L.S("sirket.com", "company.com"),
            text => Edit(p => p.ExpectedEmailDomains = text.Split(',', ';', ' ').Select(d => d.Trim()).Where(d => d.Length > 0).Distinct().ToList()), field, L.S("Beklenen alan adı", "Expected domain"));
        var yours = Ui.Rows(
            Ui.Row(L.S("E-posta", "Email"), L.S("Hesapları ayırt etmen için. Lanes bu adrese bir şey göndermez.", "To tell accounts apart. Lanes sends nothing to it."), email),
            Ui.Row(L.S("Beklenen alan adı", "Expected domain"), L.S("Claude Code'a başka bir adresle giriş yapılmışsa Lanes uyarır.", "Lanes warns you when Claude Code is signed in with another address."), domains));

        var code = ClaudeCodeAccount.Read(Controller.Paths.ClaudeCodeAccountFile(account));
        var desktop = DesktopAccount.ReadAccountUuid(Controller.Paths.DesktopConfigFile(account)) != null;
        var expected = code == null || account.ExpectsEmail(code.Email);
        var signedIn = Ui.Rows(
            Ui.Row(L.S("Claude uygulaması", "Claude app"), desktop ? L.S("Bu hesabın penceresinde giriş yapılmış.", "This account's window is signed in.") : L.S("Henüz giriş yapılmamış ya da Claude hiç açılmamış.", "Not signed in yet, or Claude was never opened."),
                desktop ? Ui.State(L.S("Giriş var", "Signed in"), Tone.Ok) : Ui.Text(L.S("Giriş yok", "Not signed in"), "Caption"), new Glyph("desktop", 20, "T2")),
            Ui.Row("Claude Code", code?.Email ?? L.S("Henüz giriş yapılmamış. Claude Code'u açtığında giriş yapmanı ister.", "Not signed in yet. Claude Code asks when you open it."),
                code == null ? Ui.Text(L.S("Giriş yok", "Not signed in"), "Caption")
                : expected ? Ui.State(L.S("Giriş var", "Signed in"), Tone.Ok) : Ui.State(L.S("Beklenen adres değil", "Not the expected address"), Tone.Warn), new Glyph("terminal", 20, "T2")));
        return Ui.Stack(24,
            expected ? null : Ui.InfoBar(Tone.Warn, L.S("Claude Code'a başka bir hesapla giriş yapılmış", "Claude Code is signed in with another account"),
                L.S("Doğru hesaba geçmek için Claude Code'da /login yaz.", "To switch to the right one, type /login in Claude Code."), Ui.Button(L.S("Claude Code'u aç", "Open Claude Code"), () => Controller.OpenClaudeCode(account), small: true)),
            Ui.Group(L.S("Hesabın", "Your account"), yours),
            Ui.Group(L.S("Giriş durumu", "Sign-in"), signedIn));
    }

    // MARK: Data

    UIElement Data(Profile account)
    {
        var paths = Controller.Paths;
        UIElement FolderRow(string title, string path, string icon) => Ui.Row(PathTitles(title, path, true),
            Ui.Button(L.S("Klasörü göster", "Show the folder"), () => Controller.ShowFolder(path, ours: true), small: true).Named(L.S($"{title}, klasörü göster", $"{title}, show the folder")), new Glyph(icon, 20, "T2"));
        var folders = Ui.Rows(
            FolderRow(L.S("Claude uygulaması", "Claude app"), paths.EffectiveDesktopDataDirectory(account), "desktop"),
            FolderRow("Claude Code", paths.EffectiveClaudeCodeConfigDirectory(account), "terminal"));
        UIElement remove = account.IsDefault
            ? Ui.Card(Ui.Text(L.S("Ana hesap Claude'un kendi klasörünü kullanır. Bu yüzden arşivlenemez ve silinemez.", "The main account uses Claude's own folder, so it can't be archived or deleted."), "Body", "T2", wrap: true))
            : Ui.Rows(
                Ui.Row(L.S("Arşivle", "Archive"), L.S("Hesap listeden kalkar, klasörleri ve girişi durur. İstediğin zaman geri alırsın.", "The account leaves the list and keeps its folders and sign-in. Bring it back whenever you like."),
                    Ui.Button(L.S("Arşivle", "Archive"), () => Controller.SetArchived(account, true), small: true), new Glyph("archive", 20, "T2")),
                Ui.Row(L.S("Sil", "Delete"), L.S("Klasörleri Geri Dönüşüm Kutusu'na taşınır. Claude hesabının kendisi silinmez.", "Its folders go to the Recycle Bin. The Claude account itself is not deleted."),
                    Ui.Button(L.S("Hesabı sil…", "Delete account…"), () => Shell.DeleteAccount(account), ButtonKind.Danger, small: true), new Glyph("trash", 20, "T2")));
        return Ui.Stack(24,
            Ui.Group(L.S("Klasörler", "Folders"), folders, L.S("Bu hesabın girişi, sohbet önbelleği ve ayarları bu klasörlerde durur.", "This account's sign-in, chat cache and settings live in these folders.")),
            Ui.Group(L.S("Hesabı kaldır", "Remove the account"), remove));
    }
}

/// <summary>Fields that both the account page and the "add account" dialog have.</summary>
static class AccountFields
{
    public static StackPanel Colors(ProfileColor selected, Action<ProfileColor> changed)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal };
        var group = Guid.NewGuid().ToString();
        foreach (var color in Enum.GetValues<ProfileColor>())
        {
            var swatch = new RadioButton { GroupName = group, IsChecked = color == selected, Background = AccountColors.Chart(color), Margin = new Thickness(line.Children.Count > 0 ? 1 : 0, 0, 0, 0) };
            swatch.SetResourceReference(FrameworkElement.StyleProperty, "Swatch");
            swatch.Tip(AccountColors.Name(color)).Named(AccountColors.Name(color));
            swatch.Checked += (_, _) => changed(color);
            line.Children.Add(swatch);
        }
        return line;
    }

    /// <summary>Whose account it is. When an account rests, Lanes picks a stand-in of the same type.</summary>
    public static ComboBox Type(string selected, Action<string> changed, double width)
    {
        var types = new List<(string, string)> { ("personal", L.S("Kişisel", "Personal")), ("employer", L.S("İşveren", "Employer")), ("client", L.S("Müşteri", "Client")) };
        if (types.All(t => t.Item1 != selected)) types.Add((selected, selected));
        return Ui.Combo(types, selected, changed, width, L.S("Hesap türü", "Account type"));
    }
}

/// <summary>Asks for the few things a new account needs, and says how to sign in to it.</summary>
sealed class AddAccountDialog : Dialog
{
    public Profile Result { get; }
    public bool OpensAfter { get; private set; } = true;

    public AddAccountDialog(AppController controller) : base(L.S("Hesap ekle", "Add account"), 520)
    {
        Result = Profile.Create("", ProfileColors.NextFree(controller.Library.Profiles.Select(p => p.Color)));
        Result.Monogram = "?";
        var preview = new Border { Width = 72, Height = 72, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Top };
        preview.SetResourceReference(Border.BackgroundProperty, "Sub");
        preview.SetResourceReference(Border.BorderBrushProperty, "CardLine");
        void Draw() => preview.Child = new AccountBadge(Result, 48) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        Draw();

        var add = Ui.Button(L.S("Hesap ekle", "Add account"), () => DialogResult = true, ButtonKind.Primary);
        add.IsEnabled = false;
        var name = Ui.Input("", L.S("Örneğin İş", "Such as Work"), name: L.T("Name"));
        name.TextChanged += (_, _) =>
        {
            Result.Name = name.Text.Trim();
            Result.Monogram = Result.Name.Length > 0 ? Profile.DefaultMonogram(Result.Name) : "?";
            add.IsEnabled = Result.Name.Length > 0;
            Draw();
        };
        var fields = Ui.Stack(16, Ui.Labelled(L.T("Name"), name), Ui.Labelled(L.T("Color"), AccountFields.Colors(Result.Color, color => { Result.Color = color; Draw(); }).Margin(-3)));
        var top = new DockPanel { Children = { preview.Margin(0, 0, 20).Docked(Dock.Left), fields } };

        var email = Ui.Input("", L.S("Hesapları ayırt etmen için", "To tell accounts apart"), name: L.T("Email"));
        email.TextChanged += (_, _) => Result.Email = email.Text.Trim().Length > 0 ? email.Text.Trim() : null;
        var type = AccountFields.Type(Result.AccountClass, value => Result.AccountClass = value, double.NaN);
        type.HorizontalAlignment = HorizontalAlignment.Stretch;
        var second = new Grid { ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition { Width = new GridLength(16) }, new ColumnDefinition { Width = new GridLength(150) } } };
        second.Children.Add(Ui.Labelled(L.T("Email"), email));
        second.Children.Add(Ui.Labelled(L.S("Hesap türü", "Account type"), type).At(2));

        var steps = Ui.Stack(6, Ui.Text(L.S("Yeni pencerede nasıl giriş yaparsın?", "Signing in to the new window"), "Row"));
        var number = 0;
        foreach (var step in new[]
        {
            L.S("Google yerine e-posta adresinle devam et.", "Continue with your email address, not with Google."),
            L.S("Gelen e-postadaki bağlantıya tıklama. Bağlantı ana hesapta açılır.", "Don't click the link in the email. It opens in the main account."),
            L.S("E-postadaki kodu yeni pencereye yaz.", "Type the code from the email into the new window."),
        })
        {
            var n = Ui.Text((++number).ToString(), "Row").Digits();
            n.Width = 20;
            steps.Children.Add(new DockPanel { Margin = new Thickness(0, number == 1 ? 8 : 5, 0, 0), Children = { n.Docked(Dock.Left), Ui.Text(step, "Body", "T2", wrap: true) } });
        }
        var help = new Border { Child = steps, Padding = new Thickness(16, 12, 16, 14), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1) };
        help.SetResourceReference(Border.BackgroundProperty, "Sub");
        help.SetResourceReference(Border.BorderBrushProperty, "CardLine");

        Body.Children.Add(Ui.Stack(18, top, second, help).Margin(0, 6));
        Buttons(add, Ui.Button(L.T("Cancel"), Close), Ui.Check(L.S("Ekledikten sonra Claude'u aç", "Open Claude after adding"), true, on => OpensAfter = on));
        Loaded += (_, _) => name.Focus();
    }

}

/// <summary>Accounts the user put away. They keep their folders and sign-in.</summary>
sealed class ArchivePage(MainWindow window) : Page(window)
{
    protected override UIElement Build()
    {
        var rows = Controller.Library.ArchivedProfiles.Select(account => Ui.Row(
            Ui.Titles(account.Name, account.Email ?? account.Note),
            Ui.Line(8, Ui.Button(L.S("Geri al", "Bring back"), () => Controller.SetArchived(account, false), small: true).Named(L.S($"{account.Name}, geri al", $"{account.Name}, bring back")),
                Ui.IconButton("trash", L.S($"{Format.Account(account.Name, "ını")} sil", $"Delete {account.Name}"), () => Shell.DeleteAccount(account))).AtEdge(),
            new AccountBadge(account, 32), minHeight: 56));
        return Frame(L.S("Arşiv", "Archive"), L.S("Klasörleri ve girişleri durur, istediğin zaman geri alırsın.", "They keep their folders and sign-in. Bring one back at any time."), null, Ui.Rows(rows));
    }
}
