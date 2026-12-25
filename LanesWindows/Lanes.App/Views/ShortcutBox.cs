using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Lanes.App.Platform;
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
    readonly string name;
    bool recording;

    public bool IsRecording => recording;

    /// <summary>
    /// Raised when a field starts to wait for keys, and when it is done. Until then Windows must not
    /// act on the shortcuts Lanes has, or they would never reach the field.
    /// </summary>
    public static event Action<bool>? RecordingChanged;

    void Record(bool on)
    {
        if (recording == on) return;
        recording = on;
        RecordingChanged?.Invoke(on);
    }

    /// <param name="write">Saves the shortcut (null clears it) and returns why it couldn't, or null.</param>
    public ShortcutBox(Func<KeyShortcut?> read, Func<KeyShortcut?, string?> write, string name)
    {
        this.read = read;
        this.write = write;
        this.name = name;
        SetResourceReference(StyleProperty, typeof(Button));
        Width = 172;
        Height = 30;
        Padding = new Thickness(10, 0, 4, 0);
        HorizontalAlignment = HorizontalAlignment.Right;
        VerticalAlignment = VerticalAlignment.Center;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        FontWeight = FontWeights.Normal;
        clear = Ui.IconButton("dismiss", L.S("Kısayolu kaldır", "Remove the shortcut"), () => Save(null), 22);
        clear.Named(L.S($"{name}, kısayolu kaldır", $"{name}, remove the shortcut")).IsTabStop = false;
        var line = new DockPanel();
        line.Children.Add(clear.Docked(Dock.Right));
        line.Children.Add(text);
        text.VerticalAlignment = VerticalAlignment.Center;
        Content = line;
        Show();
    }

    void Show(string? error = null)
    {
        var shortcut = read();
        Say(error ?? (recording ? L.S("Tuşlara bas", "Press the keys") : shortcut?.ToString() ?? L.S("Yok", "None")));
        text.SetResourceReference(TextBlock.ForegroundProperty, error != null ? "Bad" : recording || shortcut == null ? "T3" : "T1");
        clear.Visibility = shortcut != null && !recording && error == null ? Visibility.Visible : Visibility.Hidden;
        ToolTip = error;
    }

    void Say(string words)
    {
        text.Text = words;
        this.Named($"{name}, {words}");
    }

    void Save(KeyShortcut? shortcut)
    {
        var problem = write(shortcut);
        Record(false);
        Show(problem);
    }

    protected override void OnClick()
    {
        base.OnClick();
        Focus();
        Record(true);
        Show();
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        Record(false);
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
        if (plain && key == Key.Escape) { Record(false); Show(); return; }
        if (plain && key is Key.Delete or Key.Back) { Save(null); return; }
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.None) return;
        var modifiers = ShortcutModifiers.None;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) modifiers |= ShortcutModifiers.Control;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) modifiers |= ShortcutModifiers.Alt;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) modifiers |= ShortcutModifiers.Shift;
        if (Keyboard.IsKeyDown(Key.LWin) || Keyboard.IsKeyDown(Key.RWin)) modifiers |= ShortcutModifiers.Windows;
        var shortcut = new KeyShortcut(KeyInterop.VirtualKeyFromKey(key), modifiers, KeyName(key));
        if (!shortcut.IsAllowed) { Say(L.S("Ctrl, Alt ya da Win ekle", "Add Ctrl, Alt or Win")); return; }
        // AltGr is Ctrl and Alt for Windows, so the shortcut would take the character away from every program.
        // Letters such as æ, which nobody needs from a Turkish keyboard, are left to the user.
        if (modifiers == (ShortcutModifiers.Control | ShortcutModifiers.Alt) && Native.TypedWithAltGr(shortcut.VirtualKey) is { } typed and (<= '~' or '€' or '₺'))
        {
            Say(L.S($"AltGr ile {typed} yazılıyor", $"AltGr types {typed}"));
            ToolTip = L.S($"Bu tuşlar kısayol olursa {typed} yazamazsın. Shift ekleyerek dene.", $"With this shortcut you couldn't type {typed} any more. Try it with Shift.");
            return;
        }
        Save(shortcut);
    }

    static string KeyName(Key key) => key switch
    {
        >= Key.D0 and <= Key.D9 => ((char)('0' + (key - Key.D0))).ToString(),
        >= Key.NumPad0 and <= Key.NumPad9 => "Num " + (key - Key.NumPad0),
        Key.Return => "Enter",
        Key.Prior => "PageUp",
        Key.Next => "PageDown",
        // Ş, Ğ or a comma: what these keys type depends on the keyboard.
        _ when key.ToString().StartsWith("Oem", StringComparison.Ordinal) && Native.CharacterOf(KeyInterop.VirtualKeyFromKey(key)) is { } typed
            // Shortcuts are written with a plus between the keys.
            => typed == '+' ? L.S("Artı", "Plus") : typed.ToString().ToUpper(System.Globalization.CultureInfo.GetCultureInfo("tr-TR")),
        _ => key.ToString(),
    };
}
