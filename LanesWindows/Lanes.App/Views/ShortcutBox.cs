using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Lanes.Core;

namespace Lanes.App;

/// <summary>
/// Shows a shortcut and records a new one: click it, then press the keys. Tab
/// and Esc keep their usual meaning, so the field never traps the keyboard.
/// </summary>
sealed class ShortcutBox : Button
{
    readonly Func<KeyShortcut?> read;
    readonly Func<KeyShortcut?, string?> write;
    readonly TextBlock text = Ui.Text("", "Body").Digits();
    readonly Button clear;
    bool recording;

    /// <param name="write">Saves the shortcut (null clears it) and returns why it couldn't, or null.</param>
    public ShortcutBox(Func<KeyShortcut?> read, Func<KeyShortcut?, string?> write, string name)
    {
        this.read = read;
        this.write = write;
        SetResourceReference(StyleProperty, typeof(Button));
        Width = 172;
        Height = 30;
        Padding = new Thickness(10, 0, 4, 0);
        HorizontalAlignment = HorizontalAlignment.Right;
        VerticalAlignment = VerticalAlignment.Center;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        FontWeight = FontWeights.Normal;
        clear = Ui.IconButton("dismiss", L.S("Kısayolu kaldır", "Remove the shortcut"), () => Save(null), 22);
        clear.IsTabStop = false;
        var line = new DockPanel();
        line.Children.Add(clear.Docked(Dock.Right));
        line.Children.Add(text);
        text.VerticalAlignment = VerticalAlignment.Center;
        Content = line;
        this.Named(name);
        Show();
    }

    void Show(string? error = null)
    {
        var shortcut = read();
        text.Text = error ?? (recording ? L.S("Tuşlara bas", "Press the keys") : shortcut?.ToString() ?? L.S("Yok", "None"));
        text.SetResourceReference(TextBlock.ForegroundProperty, error != null ? "Bad" : recording || shortcut == null ? "T3" : "T1");
        clear.Visibility = shortcut != null && !recording && error == null ? Visibility.Visible : Visibility.Hidden;
        ToolTip = error;
    }

    void Save(KeyShortcut? shortcut)
    {
        recording = false;
        Show(write(shortcut));
    }

    protected override void OnClick()
    {
        base.OnClick();
        recording = true;
        Show();
        Focus();
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        recording = false;
        Show();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (!recording) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var plain = Keyboard.Modifiers == ModifierKeys.None;
        if (key == Key.Tab || key == Key.F4 && Keyboard.Modifiers == ModifierKeys.Alt) return;
        e.Handled = true;
        if (plain && key == Key.Escape) { recording = false; Show(); return; }
        if (plain && key is Key.Delete or Key.Back) { Save(null); return; }
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.None) return;
        var modifiers = ShortcutModifiers.None;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) modifiers |= ShortcutModifiers.Control;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) modifiers |= ShortcutModifiers.Alt;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) modifiers |= ShortcutModifiers.Shift;
        if (Keyboard.IsKeyDown(Key.LWin) || Keyboard.IsKeyDown(Key.RWin)) modifiers |= ShortcutModifiers.Windows;
        var shortcut = new KeyShortcut(KeyInterop.VirtualKeyFromKey(key), modifiers, KeyName(key));
        if (!shortcut.IsAllowed) { text.Text = L.S("Ctrl, Alt ya da Win ekle", "Add Ctrl, Alt or Win"); return; }
        Save(shortcut);
    }

    static string KeyName(Key key) => key switch
    {
        >= Key.D0 and <= Key.D9 => ((char)('0' + (key - Key.D0))).ToString(),
        >= Key.NumPad0 and <= Key.NumPad9 => "Num " + (key - Key.NumPad0),
        Key.Return => "Enter",
        Key.Prior => "PageUp",
        Key.Next => "PageDown",
        Key.OemComma => ",",
        Key.OemPeriod => ".",
        Key.OemMinus => "-",
        Key.OemPlus => "=",
        _ => key.ToString(),
    };
}
