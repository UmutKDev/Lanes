using System.Windows;
using System.Windows.Controls;
using Lanes.Core;

namespace Lanes.App;

/// <summary>The scenes as cards: who opens, when it happens by itself, and a button to do it now.</summary>
sealed class ScenesPage(MainWindow window) : Page(window)
{
    protected override UIElement Build()
    {
        var scenes = Controller.Library.Scenes;
        var title = L.S("Sahneler", "Scenes");
        if (scenes.Count == 0)
            return Frame(title, null, null, Ui.Card(Ui.Empty("scenes", L.S("Henüz sahne yok", "No scenes yet"),
                L.S("Bir sahne, seçtiğin hesapları birlikte açar. Tek tıkla açabilir ya da her sabah kendiliğinden açılmasını sağlayabilirsin.",
                    "A scene opens the accounts you choose together, with one click or by itself every morning."),
                Ui.Button(L.S("Yeni sahne", "New scene"), () => Edit(null), ButtonKind.Primary, "add")), 0));
        var panel = new TilePanel(320, 12);
        foreach (var scene in scenes) panel.Children.Add(Card(scene));
        return Frame(title, L.S("Bir sahne, seçtiğin hesapları birlikte açar.", "A scene opens the accounts you choose together."),
            [Ui.Button(L.S("Yeni sahne", "New scene"), () => Edit(null), ButtonKind.Primary, "add")], panel);
    }

    UIElement Card(ProfileScene scene)
    {
        var accounts = scene.Profiles(Controller.Library).ToList();
        var top = new DockPanel();
        var more = Ui.MoreButton(() => SceneMenu(scene), L.S($"{scene.Name}, diğer", $"{scene.Name}, more")).Margin(8, -2, -6);
        more.VerticalAlignment = VerticalAlignment.Top;
        top.Children.Add(more.Docked(Dock.Right));
        if (Controller.Settings.Shortcuts.For(ShortcutTarget.Scene(scene.Id)) is { } shortcut)
        {
            var keys = Ui.KeyCaps(shortcut.ToString()).Margin(12, 3);
            keys.VerticalAlignment = VerticalAlignment.Top;
            top.Children.Add(keys.Docked(Dock.Right));
        }
        top.Children.Add(Ui.Titles(scene.Name, When(scene), "Tile"));

        var who = new WrapPanel { Margin = new Thickness(0, 16, 0, 8) };
        foreach (var account in accounts)
        {
            var chip = LinkWords.Target(account.Id, Controller.Library).Margin(0, 0, 18, 8);
            if (account.IsArchived)
            {
                chip.Children[0].Opacity = 0.5;
                chip.IsEnabled = false;
                chip.Tip(L.S("Arşivde olduğu için açılmaz", "Stays closed, because it is in the archive"));
                ToolTipService.SetShowOnDisabled(chip, true);
            }
            who.Children.Add(chip);
        }
        if (accounts.Count == 0) who.Children.Add(Ui.Text(L.S("Bu sahnede hesap kalmadı.", "This scene has no accounts left."), "Body", "T2").Margin(0, 0, 0, 8));

        var open = Ui.Button(L.T("Open"), () => Controller.OpenScene(scene), icon: "play", small: true);
        open.IsEnabled = accounts.Any(a => !a.IsArchived);
        open.Named(L.S($"{scene.Name} sahnesini aç", $"Open the {scene.Name} scene"));
        var next = scene.Schedule == null ? null : Ui.Text(L.S("Sıradaki açılış ", "Opens next ") + NextTime(scene.Schedule), "Caption").Digits();

        var card = Ui.Card(new DockPanel { Children = { top.Docked(Dock.Top), Ui.Split(open, next).Docked(Dock.Bottom), who } }, new Thickness(16, 14, 16, 14));
        card.MouseRightButtonUp += (_, e) => { e.Handled = true; Menu.Show(SceneMenu(scene), card, atPointer: true); };
        return card;
    }

    /// <summary>"Hafta içi 09.00 ve Lanes açılınca", or that it waits for the user.</summary>
    static string When(ProfileScene scene)
    {
        var time = scene.Schedule is { } s ? $"{Format.Weekdays(s.Weekdays)} {Format.Time(s.MinuteOfDay)}" : null;
        if (!scene.OpensWhenLanesStarts) return time ?? L.S("Sen açınca", "When you open it");
        return time == null ? L.S("Lanes açılınca", "When Lanes starts") : time + L.S(" ve Lanes açılınca", " and when Lanes starts");
    }

    static string NextTime(SceneSchedule schedule)
    {
        var next = schedule.Next(DateTime.Now);
        if (next.Date == DateTime.Today) return L.S($"bugün {Format.Time(next)}", $"today {Format.Time(next)}");
        return next.Date < DateTime.Today.AddDays(7) ? Format.Until(next) : $"{Format.Date(next)} {Format.Time(next)}";
    }

    Menu SceneMenu(ProfileScene scene)
    {
        var index = Controller.Library.Scenes.IndexOf(scene);
        return new Menu()
            .Item(L.T("Edit"), () => Edit(scene), "edit")
            .Item(L.T("MoveUp"), () => Move(scene, index - 1), "up", index > 0)
            .Item(L.T("MoveDown"), () => Move(scene, index + 1), "down", index < Controller.Library.Scenes.Count - 1)
            .Line()
            .Item(L.T("Delete"), () => Delete(scene), "trash", danger: true);
    }

    void Edit(ProfileScene? scene) => new SceneDialog(Controller, scene).Ask(Shell);

    void Move(ProfileScene scene, int to)
    {
        Controller.Library.MoveScene(scene.Id, to);
        Controller.Save();
    }

    void Delete(ProfileScene scene)
    {
        if (!Dialog.Confirm(Shell, L.S($"{scene.Name} sahnesi silinsin mi?", $"Delete the {scene.Name} scene?"),
            L.S("Sahnedeki hesaplar ve açık pencereleri olduğu gibi kalır.", "The accounts in it and their open windows stay as they are."), L.S("Sil", "Delete"), danger: true)) return;
        Controller.Library.RemoveScene(scene.Id);
        Controller.Settings.SceneLastOpened.Remove(scene.Id);
        Controller.SetShortcut(ShortcutTarget.Scene(scene.Id), null);
        Controller.Save();
    }
}

/// <summary>The accounts of a scene and when they open. It works on a copy, so nothing changes before "Kaydet".</summary>
sealed class SceneDialog : Dialog
{
    readonly AppController controller;
    readonly ProfileScene scene;
    readonly TextBox name, time;
    readonly FieldError nameError, accountsError, timeError;
    readonly List<(string Id, TextBlock Place)> places = [];
    List<int> days;
    bool scheduled;
    KeyShortcut? shortcut;

    public SceneDialog(AppController controller, ProfileScene? scene) : base(scene == null ? L.S("Yeni sahne", "New scene") : L.S("Sahneyi düzenle", "Edit scene"), 520)
    {
        this.controller = controller;
        this.scene = scene?.Clone() ?? new ProfileScene();
        this.scene.ProfileIds.RemoveAll(id => controller.Library.Find(id) == null);
        shortcut = controller.Settings.Shortcuts.For(ShortcutTarget.Scene(this.scene.Id));
        scheduled = this.scene.Schedule != null;
        days = this.scene.Schedule?.Weekdays ?? [2, 3, 4, 5, 6];

        name = Ui.Input(this.scene.Name, L.S("Örneğin Sabah", "Such as Morning"), name: L.T("Name"));
        nameError = new FieldError(name);

        // An archived account stays in the list while it is in the scene, so that it can be taken out.
        var accounts = controller.Library.Profiles.Where(p => !p.IsArchived || this.scene.ProfileIds.Contains(p.Id)).ToList();
        accountsError = new FieldError();
        var list = Ui.Rows(accounts.Select(AccountRow));
        ShowOrder();

        time = Ui.TimeInput(this.scene.Schedule?.MinuteOfDay ?? 9 * 60, L.S("Saat", "Time"));
        timeError = new FieldError(time);
        var hours = Ui.Stack(0, Ui.Hairline(), Ui.Row(L.S("Günler", "Days"), trailing: Ui.DayToggles(days, chosen => days = chosen)));
        void ShowHours() => time.Visibility = hours.Visibility = scheduled ? Visibility.Visible : Visibility.Collapsed;
        ShowHours();
        var atTime = Ui.Switch(scheduled, on => { scheduled = on; timeError.Show(null); ShowHours(); }, L.S("Belirli bir saatte", "At a set time"));
        var when = Ui.Rows(
            Ui.SwitchRow(L.S("Lanes açılınca", "When Lanes starts"), null, this.scene.OpensWhenLanesStarts, on => this.scene.OpensWhenLanesStarts = on),
            Ui.Stack(0, Ui.Row(Ui.Stack(0, Ui.Text(L.S("Belirli bir saatte", "At a set time"), "Row"), timeError), Ui.Line(16, time, atTime)), hours),
            Ui.Row(L.S("Kısayol", "Shortcut"), trailing: new ShortcutBox(() => shortcut, SetShortcut, L.S("Kısayol", "Shortcut"))));

        Body.Children.Add(Ui.Stack(20,
            Ui.Labelled(L.T("Name"), name, error: nameError),
            Ui.Labelled(L.T("Accounts"), list, L.S("Hesaplar seçtiğin sırayla açılır.", "The accounts open in the order you choose them."), accountsError),
            Ui.Labelled(L.S("Ne zaman açılsın?", "When should it open?"), when)).Margin(0, 6));
        Buttons(Ui.Button(L.T("Save"), Save, ButtonKind.Primary), Ui.Button(L.T("Cancel"), Close));
        Loaded += (_, _) => { name.Focus(); name.SelectAll(); };
    }

    CheckBox AccountRow(Profile account)
    {
        var place = Ui.Text("", "Caption").Digits();
        places.Add((account.Id, place));
        var row = new CheckBox
        {
            IsChecked = scene.ProfileIds.Contains(account.Id),
            Content = Ui.Split(Ui.IconText(new AccountBadge(account, 24), Ui.Text(account.IsArchived ? L.S($"{account.Name} (arşivde)", $"{account.Name} (archived)") : account.Name, "Row"), 12), place),
        };
        row.SetResourceReference(StyleProperty, "CheckRow");
        row.Click += (_, _) =>
        {
            scene.ProfileIds.Remove(account.Id);
            if (row.IsChecked == true) scene.ProfileIds.Add(account.Id);
            accountsError.Show(null);
            ShowOrder();
        };
        return row.Named(account.Name);
    }

    void ShowOrder()
    {
        foreach (var (id, place) in places)
            place.Text = scene.ProfileIds.IndexOf(id) is >= 0 and var at && scene.ProfileIds.Count > 1 ? L.S($"{at + 1}. sırada", $"No. {at + 1}") : "";
    }

    /// <summary>Keeps the shortcut for "Kaydet". Says who has it already, if someone does.</summary>
    string? SetShortcut(KeyShortcut? keys)
    {
        if (keys != null && controller.Settings.Shortcuts.Conflict(keys, ShortcutTarget.Scene(scene.Id)) is { } other) return L.S($"Kullanımda: {controller.ShortcutName(other)}", $"In use: {controller.ShortcutName(other)}");
        shortcut = keys;
        return null;
    }

    void Save()
    {
        var minute = Format.ParseTime(time.Text);
        if (!FieldError.Passes(
            (nameError, name.Text.Trim().Length > 0, L.S("Sahneye bir ad ver.", "Give the scene a name.")),
            (accountsError, scene.ProfileIds.Count > 0, L.S("En az bir hesap seç.", "Choose at least one account.")),
            (timeError, !scheduled || minute != null, L.S("Saati 09.30 gibi yaz.", "Write the time like 09:30.")))) return;
        scene.Name = name.Text.Trim();
        scene.Schedule = scheduled ? new SceneSchedule { MinuteOfDay = minute!.Value, Weekdays = days } : null;
        scene.PruneWindowFrames();

        // A time that has just passed would open the scene at once; the user means the next one.
        var opened = controller.Settings.SceneLastOpened;
        if (scene.Schedule?.IsDue(DateTime.Now, opened.TryGetValue(scene.Id, out var last) ? last : null) == true) opened[scene.Id] = DateTime.Now;
        if (controller.Library.FindScene(scene.Id) == null) controller.Library.AddScene(scene); else controller.Library.UpdateScene(scene);
        controller.SetShortcut(ShortcutTarget.Scene(scene.Id), shortcut);
        controller.Save();
        DialogResult = true;
    }
}
