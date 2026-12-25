using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Lanes.App.Platform;
using Lanes.Core;

namespace Lanes.App;

sealed partial class MainWindow
{
    Brush Subtle => (Brush)FindResource("Subtle");

    Border Card(UIElement child) => new()
    {
        Child = child,
        Padding = new Thickness(14, 12, 14, 12),
        Margin = new Thickness(0, 0, 0, 10),
        CornerRadius = new CornerRadius(10),
        Background = (Brush)FindResource("CardBackground"),
        BorderBrush = (Brush)FindResource("CardBorder"),
        BorderThickness = new Thickness(1),
    };

    TextBlock Section(string title)
    {
        var t = Ui.Text(title, 15, FontWeights.SemiBold);
        t.Margin = new Thickness(0, 14, 0, 6);
        return t;
    }

    TextBlock Hint(string text)
    {
        var t = Ui.Text(text, 12, brush: Subtle);
        t.Margin = new Thickness(0, 0, 0, 8);
        return t;
    }

    CheckBox Toggle(string title, bool value, Action<bool> set)
    {
        var box = new CheckBox { Content = title, IsChecked = value, Margin = new Thickness(0, 4, 0, 4) };
        box.Click += (_, _) => { set(box.IsChecked == true); controller.SaveSettings(); };
        return box;
    }

    ComboBox AccountPicker(string? selected, bool withFront, Action<string?> changed)
    {
        var combo = new ComboBox { MinWidth = 180 };
        if (withFront) combo.Items.Add(new ComboBoxItem { Content = L.S("Öndeki hesap", "The account in front"), Tag = null });
        foreach (var p in controller.Library.ActiveProfiles) combo.Items.Add(new ComboBoxItem { Content = p.Name, Tag = p.Id });
        combo.SelectedItem = combo.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string?)i.Tag == selected) ?? combo.Items[0];
        combo.SelectionChanged += (_, _) => changed((combo.SelectedItem as ComboBoxItem)?.Tag as string);
        return combo;
    }

    // MARK: Sessions

    UIElement SessionsPage()
    {
        var body = new StackPanel();
        body.Children.Add(Hint(L.S("Claude Code oturumların, en yenisi üstte. Bir oturumu sürdürebilir ya da limiti dolan hesaptan başka bir hesaba taşıyabilirsin. Taşımak bir kopya yapar; kaynak hesapta da kalır.",
            "Your Claude Code sessions, newest first. Resume one, or move it to another account when one runs out of its limit. Moving makes a copy; the source keeps it.")));
        var rows = controller.Sessions(150);
        if (rows.Count == 0) body.Children.Add(Ui.Text(L.S("Henüz Claude Code oturumu yok.", "No Claude Code sessions yet."), 13, brush: Subtle));
        foreach (var row in rows)
        {
            var dock = new DockPanel();
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            buttons.Children.Add(Ui.Button(L.S("Sürdür", "Resume"), () => controller.ResumeSession(row)));
            var move = Ui.Button(L.S("Taşı…", "Move…"), () => { });
            move.Click += (_, _) => MoveMenu(row, move);
            buttons.Children.Add(move);
            DockPanel.SetDock(buttons, Dock.Right);
            dock.Children.Add(buttons);
            var badge = Ui.Badge(row.Profile, 28);
            badge.Margin = new Thickness(0, 0, 12, 0);
            DockPanel.SetDock(badge, Dock.Left);
            dock.Children.Add(badge);
            var texts = new StackPanel();
            texts.Children.Add(Ui.Text(row.Title ?? (row.ProjectPath != null ? WindowsPath.FileName(row.ProjectPath) : row.Session.ProjectFolderName), 13, FontWeights.SemiBold));
            texts.Children.Add(Ui.Text($"{row.Profile.Name} · {row.ProjectPath ?? row.Session.ProjectFolderName} · {row.Session.ModifiedAt:g}", 11, brush: Subtle));
            dock.Children.Add(texts);
            body.Children.Add(Card(dock));
        }
        if (controller.Moves.Moves.Count > 0)
        {
            body.Children.Add(Section(L.S("Son taşımalar", "Recent moves")));
            foreach (var m in controller.Moves.Moves)
            {
                var from = controller.Library.Find(m.SourceId)?.Name ?? "?";
                var to = controller.Library.Find(m.TargetId)?.Name ?? "?";
                var dock = new DockPanel();
                var undo = Ui.Button(L.S("Geri Al", "Undo"), () => controller.UndoMove(m));
                DockPanel.SetDock(undo, Dock.Right);
                dock.Children.Add(undo);
                dock.Children.Add(Ui.Text($"{m.Title ?? m.Project} · {from} → {to} · {m.Date.LocalDateTime:g}", 12));
                body.Children.Add(Card(dock));
            }
        }
        return PageFrame(L.S("Oturumlar", "Sessions"), body);
    }

    void MoveMenu(AppController.SessionRow row, Button anchor)
    {
        var menu = new ContextMenu { PlacementTarget = anchor };
        foreach (var target in controller.Library.ActiveProfiles.Where(p => p.Id != row.Profile.Id))
        {
            var item = new MenuItem { Header = target.Name };
            var code = new MenuItem { Header = L.S("Code sekmesine ekle", "Add to the Code tab") };
            code.Click += (_, _) => ReportMove(controller.MoveSession(row, target, continueInTerminal: false));
            var terminal = new MenuItem { Header = L.S("Terminalde sürdür", "Continue in a terminal") };
            terminal.Click += (_, _) => ReportMove(controller.MoveSession(row, target, continueInTerminal: true));
            item.Items.Add(code);
            item.Items.Add(terminal);
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    void ReportMove(string? error)
    {
        if (error != null) MessageBox.Show(this, error, "Lanes", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    // MARK: Links

    UIElement LinksPage()
    {
        var s = controller.Settings;
        var body = new StackPanel();
        body.Children.Add(Hint(L.S("Lanes, claude:// bağlantılarını (tarayıcıdan, Slack'ten, e-postadan) senin seçtiğin hesaba gönderir. Giriş ve bağlayıcı dönüşleri her zaman akışı başlatan hesaba gider.",
            "Lanes sends claude:// links (from your browser, Slack, email) to the account you choose. Sign-in and connector returns always go to the account that started them.")));
        body.Children.Add(Toggle(L.S("Bağlantıları Lanes yönlendirsin", "Let Lanes route links"), s.LinkRoutingEnabled, v => s.LinkRoutingEnabled = v));
        body.Children.Add(Section(L.S("Bağlantı türüne göre", "By kind of link")));
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var kinds = new (LinkKind? Kind, string Tr, string En)[]
        {
            (null, "Diğer her şey", "Everything else"), (LinkKind.NewChat, "Yeni sohbet", "New chat"), (LinkKind.Code, "Claude Code", "Claude Code"),
            (LinkKind.Resume, "Sohbeti sürdür", "Resume a chat"), (LinkKind.Cowork, "Cowork", "Cowork"), (LinkKind.Settings, "Ayarlar", "Settings"),
        };
        for (var i = 0; i < kinds.Length; i++)
        {
            var (kind, tr, en) = kinds[i];
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var label = Ui.Text(L.S(tr, en), 13);
            label.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetRow(label, i);
            grid.Children.Add(label);
            var selected = kind is { } k ? s.LinkRules.ByKind.GetValueOrDefault(k) : s.LinkRules.FallbackProfileId;
            var picker = AccountPicker(selected, true, id =>
            {
                if (kind is { } k2) { if (id == null) s.LinkRules.ByKind.Remove(k2); else s.LinkRules.ByKind[k2] = id; }
                else s.LinkRules.FallbackProfileId = id;
                controller.SaveSettings();
            });
            picker.Margin = new Thickness(0, 3, 0, 3);
            Grid.SetRow(picker, i);
            Grid.SetColumn(picker, 1);
            grid.Children.Add(picker);
        }
        body.Children.Add(grid);

        body.Children.Add(Section(L.S("Kurallar", "Rules")));
        body.Children.Add(Hint(L.S("Bir kural, bağlantıyı açan programa ve saate göre hesabı seçer. Kurallar türe göre seçimden önce gelir.",
            "A rule picks the account by the program that opened the link and the time. Rules come before the choice by kind.")));
        foreach (var rule in s.LinkRules.Rules.ToList())
        {
            var dock = new DockPanel();
            var remove = Ui.Button(L.S("Sil", "Delete"), () => { s.LinkRules.Rules.Remove(rule); controller.SaveSettings(); });
            DockPanel.SetDock(remove, Dock.Right);
            dock.Children.Add(remove);
            var target = rule.TargetProfileId is { } id ? controller.Library.Find(id)?.Name ?? "?" : L.S("öndeki hesap", "the account in front");
            var apps = rule.SourceApps.Count > 0 ? string.Join(", ", rule.SourceApps) : L.S("her program", "any program");
            var window = rule.Window is { } w ? $" · {w.StartMinute / 60:00}:{w.StartMinute % 60:00}–{w.EndMinute / 60:00}:{w.EndMinute % 60:00}" : "";
            dock.Children.Add(Ui.Text($"{rule.Name}: {apps}{window} → {target}", 13));
            body.Children.Add(Card(dock));
        }
        var add = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
        var app = new TextBox { Width = 160, Padding = new Thickness(4), ToolTip = L.S("Program adı, örnek: slack.exe", "Program name, for example slack.exe") };
        var from = new TextBox { Width = 60, Padding = new Thickness(4), Text = "", ToolTip = "09:00" };
        var to = new TextBox { Width = 60, Padding = new Thickness(4), Text = "", ToolTip = "18:00" };
        string? ruleTarget = controller.Library.DefaultProfile?.Id;
        var picker2 = AccountPicker(ruleTarget, true, id => ruleTarget = id);
        add.Children.Add(app);
        add.Children.Add(new TextBlock { Text = "  ", VerticalAlignment = VerticalAlignment.Center });
        add.Children.Add(from);
        add.Children.Add(new TextBlock { Text = " – ", VerticalAlignment = VerticalAlignment.Center });
        add.Children.Add(to);
        add.Children.Add(new TextBlock { Text = "  →  ", VerticalAlignment = VerticalAlignment.Center });
        add.Children.Add(picker2);
        add.Children.Add(Ui.Button(L.S("Kural Ekle", "Add Rule"), () =>
        {
            static int? Minute(string t) => TimeSpan.TryParse(t.Trim(), out var ts) && ts.TotalMinutes is >= 0 and < 1440 ? (int)ts.TotalMinutes : null;
            var rule = new LinkRule { Name = app.Text.Trim().Length > 0 ? app.Text.Trim() : L.S("Saat kuralı", "Time rule"), TargetProfileId = ruleTarget };
            if (app.Text.Trim().Length > 0) rule.SourceApps.Add(app.Text.Trim());
            if (Minute(from.Text) is { } a && Minute(to.Text) is { } b) rule.Window = new LinkTimeWindow { StartMinute = a, EndMinute = b };
            if (rule.SourceApps.Count == 0 && rule.Window == null) return;
            s.LinkRules.Rules.Add(rule);
            controller.SaveSettings();
        }));
        body.Children.Add(add);

        body.Children.Add(Section(L.S("Son bağlantılar", "Recent links")));
        if (controller.LinkLog.Entries.Count == 0) body.Children.Add(Hint(L.S("Henüz bağlantı gelmedi.", "No links yet.")));
        foreach (var e in controller.LinkLog.Entries.Take(30))
            body.Children.Add(Ui.Text($"{e.ReceivedAt.LocalDateTime:g} · {e.Kind} · {e.Outcome}{(e.Reason != null ? " (" + e.Reason + ")" : "")}{(e.Source != null ? " · " + e.Source : "")}", 12));
        return PageFrame(L.S("Bağlantılar", "Links"), body);
    }

    // MARK: Scenes

    UIElement ScenesPage()
    {
        var body = new StackPanel();
        body.Children.Add(Hint(L.S("Sahne, birlikte açtığın hesaplardır. Tek tıkla, Lanes açılınca ya da belirli bir saatte açılabilir.",
            "A scene is a set of accounts you open together: in one click, when Lanes starts, or at a set time.")));
        foreach (var scene in controller.Library.Scenes.ToList())
        {
            var dock = new DockPanel();
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            buttons.Children.Add(Ui.Button(L.T("Open"), () => controller.OpenScene(scene), primary: true));
            buttons.Children.Add(Ui.Button(L.S("Sil", "Delete"), () => { controller.Library.RemoveScene(scene.Id); controller.Save(); }));
            DockPanel.SetDock(buttons, Dock.Right);
            dock.Children.Add(buttons);
            var texts = new StackPanel();
            texts.Children.Add(Ui.Text(scene.Name, 14, FontWeights.SemiBold));
            var names = string.Join(", ", scene.Profiles(controller.Library).Select(p => p.Name));
            var when = scene.Schedule is { } sc ? L.S($" · her gün {sc.MinuteOfDay / 60:00}:{sc.MinuteOfDay % 60:00}", $" · daily at {sc.MinuteOfDay / 60:00}:{sc.MinuteOfDay % 60:00}") : "";
            var start = scene.OpensWhenLanesStarts ? L.S(" · Lanes açılınca", " · when Lanes starts") : "";
            texts.Children.Add(Ui.Text(names + when + start, 12, brush: Subtle));
            dock.Children.Add(texts);
            body.Children.Add(Card(dock));
        }
        body.Children.Add(Section(L.S("Yeni sahne", "New scene")));
        var name = new TextBox { Padding = new Thickness(4), Width = 240, HorizontalAlignment = HorizontalAlignment.Left };
        body.Children.Add(name);
        var checks = new WrapPanel { Margin = new Thickness(0, 6, 0, 6) };
        foreach (var p in controller.Library.ActiveProfiles) checks.Children.Add(new CheckBox { Content = p.Name, Tag = p.Id, Margin = new Thickness(0, 0, 14, 4) });
        body.Children.Add(checks);
        var atStart = new CheckBox { Content = L.S("Lanes açılınca aç", "Open when Lanes starts") };
        body.Children.Add(atStart);
        var timeRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 6) };
        var time = new TextBox { Width = 60, Padding = new Thickness(4) };
        timeRow.Children.Add(Ui.Text(L.S("Her gün şu saatte aç (isteğe bağlı): ", "Open daily at (optional): "), 13));
        timeRow.Children.Add(time);
        body.Children.Add(timeRow);
        body.Children.Add(Ui.Button(L.S("Sahne Ekle", "Add Scene"), () =>
        {
            var ids = checks.Children.OfType<CheckBox>().Where(c => c.IsChecked == true).Select(c => (string)c.Tag).ToList();
            if (name.Text.Trim().Length == 0 || ids.Count == 0) return;
            var scene = new ProfileScene { Name = name.Text.Trim(), ProfileIds = ids, OpensWhenLanesStarts = atStart.IsChecked == true };
            if (TimeSpan.TryParse(time.Text.Trim(), out var ts) && ts.TotalMinutes is >= 0 and < 1440) scene.Schedule = new SceneSchedule { MinuteOfDay = (int)ts.TotalMinutes };
            controller.Library.AddScene(scene);
            controller.Save();
        }, primary: true));
        return PageFrame(L.S("Sahneler", "Scenes"), body);
    }

    // MARK: Timesheet

    DateTime timesheetWeek = Timesheet.WeekStartContaining(DateTime.Today);

    UIElement TimesheetPage()
    {
        var sheet = new Timesheet(timesheetWeek, controller.Library.Profiles.Select(p => (p.Id, p.Name)), controller.FrontTime, controller.ProjectTime,
            folder => ClaudeCodeSessionList.ProjectPath(folder, Directory.Exists) is { } path ? WindowsPath.FileName(path) : folder,
            controller.UnsavedFrontToday());
        var body = new StackPanel();
        var nav = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-6, 0, 0, 10) };
        nav.Children.Add(Ui.Button("‹", () => { timesheetWeek = timesheetWeek.AddDays(-7); Rebuild(); }));
        nav.Children.Add(Ui.Button(L.S("Bu hafta", "This week"), () => { timesheetWeek = Timesheet.WeekStartContaining(DateTime.Today); Rebuild(); }));
        nav.Children.Add(Ui.Button("›", () => { timesheetWeek = timesheetWeek.AddDays(7); Rebuild(); }));
        nav.Children.Add(Ui.Button(L.S("CSV olarak kaydet…", "Save as CSV…"), () =>
        {
            var dialog = new Microsoft.Win32.SaveFileDialog { FileName = $"Lanes-{timesheetWeek:yyyy-MM-dd}.csv", Filter = "CSV|*.csv" };
            if (dialog.ShowDialog(this) == true) File.WriteAllText(dialog.FileName, sheet.Csv(), new System.Text.UTF8Encoding(true));
        }));
        body.Children.Add(nav);
        body.Children.Add(Hint(L.S("Ön planda geçen süre, hesabın Claude penceresinin önde olduğu süredir. Claude Code süresi, oturum dosyalarına yazılan anlardan hesaplanır.",
            "Front time is how long the account's Claude window was in front. Claude Code time comes from when session files were written.")));
        if (sheet.Summary is { } summary) body.Children.Add(Ui.Text(summary, 13, FontWeights.SemiBold));
        var grid = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (var i = 0; i < 8; i++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(62) });
        var row = 0;
        void Cell(string text, int col, bool bold = false, Brush? brush = null)
        {
            var t = Ui.Text(text, 12, bold ? FontWeights.SemiBold : FontWeights.Normal, brush);
            t.Margin = new Thickness(0, 3, 6, 3);
            if (col > 0) t.TextAlignment = TextAlignment.Right;
            Grid.SetRow(t, row);
            Grid.SetColumn(t, col);
            grid.Children.Add(t);
        }
        grid.RowDefinitions.Add(new RowDefinition());
        for (var d = 0; d < 7; d++) Cell(sheet.DaysOfWeek[d].ToString("ddd d"), d + 1, true, Subtle);
        Cell(L.S("Toplam", "Total"), 8, true, Subtle);
        foreach (var account in sheet.UsedAccounts)
        {
            row++; grid.RowDefinitions.Add(new RowDefinition());
            Cell(account.Name + L.S(" · ön planda", " · in front"), 0, true);
            for (var d = 0; d < 7; d++) Cell(Timesheet.Duration(account.Front[d]), d + 1);
            Cell(Timesheet.Duration(account.FrontTotal), 8, true);
            foreach (var project in account.Projects)
            {
                row++; grid.RowDefinitions.Add(new RowDefinition());
                Cell("   " + project.Name, 0, false, Subtle);
                for (var d = 0; d < 7; d++) Cell(Timesheet.Duration(project.Seconds[d]), d + 1, false, Subtle);
                Cell(Timesheet.Duration(project.Total), 8, false, Subtle);
            }
        }
        body.Children.Add(grid);
        if (!sheet.UsedAccounts.Any()) body.Children.Add(Hint(L.S("Bu hafta için kayıt yok.", "Nothing recorded this week.")));
        return PageFrame(L.S("Zaman Çizelgesi", "Timesheet"), body);
    }
}
