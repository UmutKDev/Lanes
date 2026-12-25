using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Lanes.Core;

namespace Lanes.App;

/// <summary>Name, colour, letter, email, note and Claude Code folder of one account.</summary>
sealed class AccountEditor : Window
{
    public Profile Result { get; }

    readonly TextBox name = new() { Padding = new Thickness(4) };
    readonly TextBox monogram = new() { Padding = new Thickness(4), Width = 48, MaxLength = 2, HorizontalAlignment = HorizontalAlignment.Left };
    readonly TextBox email = new() { Padding = new Thickness(4) };
    readonly TextBox note = new() { Padding = new Thickness(4) };
    readonly TextBlock folder = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly WrapPanel colors = new();
    readonly CheckBox hidesFromTaskbar = new();
    readonly CheckBox sharedCode = new();
    readonly ComboBox idleQuit = new() { Width = 160, HorizontalAlignment = HorizontalAlignment.Left };
    readonly TextBox dailyLimit = new() { Padding = new Thickness(4), Width = 80, HorizontalAlignment = HorizontalAlignment.Left };
    readonly TextBox allowedFolders = new() { Padding = new Thickness(4), AcceptsReturn = true, Height = 60, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    readonly TextBox linkedFolders = new() { Padding = new Thickness(4), AcceptsReturn = true, Height = 60, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    readonly TextBox emailDomains = new() { Padding = new Thickness(4) };
    string? chosenFolder;
    bool monogramFollowsName;

    public AccountEditor(Profile profile, bool isNew)
    {
        Result = profile;
        Title = isNew ? L.T("NewAccount") : L.T("EditAccount");
        Width = 500;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");

        name.Text = profile.Name;
        monogram.Text = profile.Monogram;
        email.Text = profile.Email ?? "";
        note.Text = profile.Note ?? "";
        chosenFolder = profile.DefaultProjectFolder;
        monogramFollowsName = profile.Monogram == Profile.DefaultMonogram(profile.Name);
        name.TextChanged += (_, _) => { if (monogramFollowsName) monogram.Text = Profile.DefaultMonogram(name.Text); };
        monogram.TextChanged += (_, _) => { if (monogram.IsKeyboardFocused) monogramFollowsName = false; };

        foreach (var color in Enum.GetValues<ProfileColor>())
        {
            var swatch = new RadioButton
            {
                GroupName = "color",
                IsChecked = color == profile.Color,
                Tag = color,
                Margin = new Thickness(0, 0, 6, 6),
                ToolTip = color.ToString(),
                Template = SwatchTemplate(Ui.Brush(color)),
            };
            colors.Children.Add(swatch);
        }

        hidesFromTaskbar.Content = L.S("Görev çubuğunda gösterme (yalnız Lanes'ten aç)", "Hide from the taskbar (open from Lanes only)");
        hidesFromTaskbar.IsChecked = profile.HidesFromTaskbar;
        sharedCode.Content = L.S("Claude Code için ana hesabın klasörünü paylaş", "Share the main account's Claude Code folder");
        sharedCode.IsChecked = profile.UsesSharedClaudeCode;
        sharedCode.IsEnabled = !profile.IsDefault;
        idleQuit.Items.Add(new ComboBoxItem { Content = L.S("Kapatma", "Never"), Tag = 0 });
        foreach (var m in IdleQuitPolicy.Choices) idleQuit.Items.Add(new ComboBoxItem { Content = IdleQuitPolicy.Describe(m), Tag = m });
        idleQuit.SelectedIndex = Math.Max(0, Array.IndexOf(IdleQuitPolicy.Choices, profile.IdleQuitMinutes ?? 0) + 1);
        dailyLimit.Text = profile.DailyLimitMinutes?.ToString() ?? "";
        allowedFolders.Text = string.Join(Environment.NewLine, profile.AllowedFolders);
        linkedFolders.Text = string.Join(Environment.NewLine, profile.LinkedFolders);
        emailDomains.Text = string.Join(", ", profile.ExpectedEmailDomains);

        var tabs = new TabControl { Margin = new Thickness(12, 12, 12, 0) };
        var form = new StackPanel { Margin = new Thickness(10) };
        var limits = new StackPanel { Margin = new Thickness(10) };
        var folders = new StackPanel { Margin = new Thickness(10) };
        tabs.Items.Add(new TabItem { Header = L.S("Genel", "General"), Content = form });
        tabs.Items.Add(new TabItem { Header = L.S("Sınırlar", "Limits"), Content = limits });
        tabs.Items.Add(new TabItem { Header = L.S("Klasörler ve kimlik", "Folders and identity"), Content = folders });
        void Field(string label, UIElement control, string? hint = null, StackPanel? into = null)
        {
            var target = into ?? form;
            if (label.Length > 0) target.Children.Add(Ui.Text(label, 12, FontWeights.SemiBold));
            if (control is FrameworkElement fe) fe.Margin = new Thickness(0, 4, 0, hint == null ? 12 : 2);
            target.Children.Add(control);
            if (hint != null)
            {
                var h = Ui.Text(hint, 11, brush: (Brush)Application.Current.FindResource("Subtle"));
                h.Margin = new Thickness(0, 0, 0, 12);
                target.Children.Add(h);
            }
        }
        Field(L.T("Name"), name);
        Field(L.T("Color"), colors);
        Field(L.T("Letter"), monogram);
        Field(L.T("Email"), email, L.T("EmailHint"));
        Field(L.T("Note"), note);

        var folderRow = new DockPanel();
        var clear = Ui.Button(L.T("Clear"), () => { chosenFolder = null; UpdateFolder(); });
        var choose = Ui.Button(L.T("Choose"), ChooseFolder);
        DockPanel.SetDock(clear, Dock.Right);
        DockPanel.SetDock(choose, Dock.Right);
        folderRow.Children.Add(clear);
        folderRow.Children.Add(choose);
        folderRow.Children.Add(folder);
        Field(L.T("CodeFolder"), folderRow);
        UpdateFolder();

        if (isNew)
        {
            var hint = Ui.Text(L.T("SignInHint"), 11, brush: (Brush)Application.Current.FindResource("Subtle"));
            hint.Margin = new Thickness(0, 0, 0, 12);
            form.Children.Add(hint);
        }

        Field("", hidesFromTaskbar, profile.IsDefault ? null : L.S("Pencere açık kalır; düğmesi görev çubuğundan kalkar.", "The window stays open; its button leaves the taskbar."), limits);
        Field(L.S("Kullanılmazsa kapat", "Quit when unused for"), idleQuit, L.S("Öne gelmeyen ve boşta duran Claude kapanır, bellek boşalır.", "Claude quits when it is idle and not in front, freeing memory."), limits);
        Field(L.S("Günlük süre sınırı (dakika)", "Daily time limit (minutes)"), dailyLimit, L.S("Bu hesabı bugün bu kadar kullanınca Lanes haber verir. Boş bırakırsan sınır yok.", "Lanes tells you when you've used this account this long today. Leave empty for no limit."), limits);
        Field(L.S("Claude Code'un açılabileceği klasörler (her satıra bir tane)", "Folders Claude Code may open in (one per line)"), allowedFolders, L.S("Boşsa her klasör olur.", "Empty means any folder."), folders);
        Field(L.S("Bağlı klasörler (her satıra bir tane)", "Linked folders (one per line)"), linkedFolders, L.S("Bu klasörlerdeki projeler bu hesapla açılır.", "Projects in these folders open with this account."), folders);
        Field(L.S("Beklenen e-posta alan adları", "Expected email domains"), emailDomains, L.S("Örnek: sirket.com. Başka bir hesapla girersen Lanes uyarır.", "For example company.com. Lanes warns you when another account signs in."), folders);
        Field("", sharedCode, null, folders);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(12) };
        var cancel = Ui.Button(L.T("Cancel"), () => DialogResult = false);
        cancel.IsCancel = true;
        var save = Ui.Button(L.T("Save"), SaveAndClose, primary: true);
        save.IsDefault = true;
        buttons.Children.Add(cancel);
        buttons.Children.Add(save);
        var root = new DockPanel();
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        root.Children.Add(tabs);
        Content = root;
        Loaded += (_, _) => { name.Focus(); name.SelectAll(); };
    }

    static ControlTemplate SwatchTemplate(Brush fill)
    {
        var template = new ControlTemplate(typeof(RadioButton));
        var outer = new FrameworkElementFactory(typeof(Border));
        outer.SetValue(Border.WidthProperty, 26.0);
        outer.SetValue(Border.HeightProperty, 26.0);
        outer.SetValue(Border.CornerRadiusProperty, new CornerRadius(13));
        outer.SetValue(Border.BorderThicknessProperty, new Thickness(2));
        outer.SetValue(Border.BorderBrushProperty, Brushes.Transparent);
        outer.Name = "ring";
        var inner = new FrameworkElementFactory(typeof(Border));
        inner.SetValue(Border.MarginProperty, new Thickness(2));
        inner.SetValue(Border.CornerRadiusProperty, new CornerRadius(9));
        inner.SetValue(Border.BackgroundProperty, fill);
        outer.AppendChild(inner);
        template.VisualTree = outer;
        var trigger = new Trigger { Property = ToggleButton.IsCheckedProperty, Value = true };
        trigger.Setters.Add(new Setter(Border.BorderBrushProperty, Brushes.Black, "ring"));
        template.Triggers.Add(trigger);
        return template;
    }

    void UpdateFolder() => folder.Text = chosenFolder ?? L.T("HomeFolder");

    void ChooseFolder()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { InitialDirectory = chosenFolder ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) };
        if (dialog.ShowDialog(this) == true)
        {
            chosenFolder = dialog.FolderName;
            UpdateFolder();
        }
    }

    void SaveAndClose()
    {
        var newName = name.Text.Trim();
        if (newName.Length == 0) { name.Focus(); return; }
        Result.Name = newName;
        var letter = monogram.Text.Trim();
        Result.Monogram = letter.Length == 0 ? Profile.DefaultMonogram(newName) : letter;
        Result.Email = string.IsNullOrWhiteSpace(email.Text) ? null : email.Text.Trim();
        Result.Note = string.IsNullOrWhiteSpace(note.Text) ? null : note.Text.Trim();
        Result.DefaultProjectFolder = chosenFolder;
        Result.HidesFromTaskbar = hidesFromTaskbar.IsChecked == true;
        Result.UsesSharedClaudeCode = !Result.IsDefault && sharedCode.IsChecked == true;
        Result.IdleQuitMinutes = (idleQuit.SelectedItem as ComboBoxItem)?.Tag is int m && m > 0 ? m : null;
        Result.DailyLimitMinutes = int.TryParse(dailyLimit.Text.Trim(), out var limit) && limit > 0 ? limit : null;
        static List<string> Lines(string text) => text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Distinct().ToList();
        Result.AllowedFolders = Lines(allowedFolders.Text);
        Result.LinkedFolders = Lines(linkedFolders.Text);
        Result.ExpectedEmailDomains = emailDomains.Text.Split(',', ';', ' ').Select(d => d.Trim()).Where(d => d.Length > 0).Distinct().ToList();
        Result.Color = colors.Children.OfType<RadioButton>().FirstOrDefault(r => r.IsChecked == true)?.Tag is ProfileColor c ? c : Result.Color;
        DialogResult = true;
    }
}
