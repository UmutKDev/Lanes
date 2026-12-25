using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using Microsoft.Win32;
using Lanes.Core;

namespace Lanes.App;

/// <summary>What a Lanes window is, which decides its frame.</summary>
enum WindowKind
{
    /// <summary>Has Lanes' own title strip and Mica: the main window, the single window, the tour.</summary>
    Main,
    /// <summary>A dialog over another window: no title strip, solid ground.</summary>
    Dialog,
    /// <summary>The command palette: like a dialog, but it floats over everything.</summary>
    Popup,
}

/// <summary>Fonts, light, dark and high contrast colours, and the frame of every Lanes window.</summary>
static class Theme
{
    public static bool IsDark { get; private set; }
    public static event Action? Changed;

    /// <summary>Set by <see cref="Preview"/>: pictures have no window frame, so Lanes draws everything itself.</summary>
    public static bool Pictures { get; set; }

    static readonly List<WeakReference<Window>> windows = new();

    /// <summary>Mica, with Windows drawing the caption buttons over it, works from Windows 11 22H2.</summary>
    static bool MicaSupported => !Pictures && Environment.OSVersion.Version.Build >= 22621 && !SystemParameters.HighContrast && TransparencyOn();

    /// <summary>Whether Lanes has to draw the minimise, maximise and close buttons itself. Can change while a window is open.</summary>
    public static bool DrawsCaptionButtons => !MicaSupported;

    /// <summary>Windows 11 gives dialogs round corners and a line along them. Elsewhere Lanes draws the line.</summary>
    static bool RoundsWindows => !Pictures && Environment.OSVersion.Version.Build >= 22000;

    // MARK: Fonts

    public static void LoadFonts()
    {
        var root = new Uri("pack://application:,,,/");
        var r = Application.Current.Resources;
        r["UiFont"] = new FontFamily(root, "./Assets/Fonts/#Inter, Segoe UI");
        r["TitleFont"] = new FontFamily(root, "./Assets/Fonts/#Inter Display, Segoe UI");
        r["MonoFont"] = new FontFamily(root, "./Assets/Fonts/#Geist Mono, Consolas");
        LoadTextMenu();
    }

    public static FontFamily Font(string key) => (FontFamily)Application.Current.FindResource(key);

    /// <summary>
    /// What is wrong with the bundled fonts. WPF falls back to another font
    /// without a word when a name is wrong, and thickens a weight it can't find.
    /// </summary>
    public static List<string> FontProblems()
    {
        var problems = new List<string>();
        foreach (var (key, name, weights) in new[] { ("UiFont", "Inter", new[] { 400, 500, 600 }), ("TitleFont", "Inter Display", [600]), ("MonoFont", "Geist Mono", [400]) })
            foreach (var weight in weights)
            {
                var face = new Typeface(Font(key), FontStyles.Normal, FontWeight.FromOpenTypeWeight(weight), FontStretches.Normal);
                if (!face.TryGetGlyphTypeface(out var glyphs)) problems.Add($"{name} {weight}: not found");
                else if (!glyphs.Win32FamilyNames.Values.Concat(glyphs.FamilyNames.Values).Any(n => n.StartsWith(name, StringComparison.Ordinal))) problems.Add($"{name} {weight}: got {glyphs.FamilyNames.Values.First()}");
                else if (glyphs.Weight.ToOpenTypeWeight() != weight || glyphs.StyleSimulations != StyleSimulations.None) problems.Add($"{name} {weight}: got weight {glyphs.Weight.ToOpenTypeWeight()}, {glyphs.StyleSimulations}");
            }
        return problems;
    }

    /// <summary>The right-click menu of text fields, in Lanes' language. Called again when the language changes.</summary>
    public static void LoadTextMenu()
    {
        var menu = new ContextMenu();
        foreach (var (command, tr, en, keys) in new[]
        {
            (System.Windows.Input.ApplicationCommands.Undo, "Geri al", "Undo", "Ctrl+Z"),
            (System.Windows.Input.ApplicationCommands.Cut, "Kes", "Cut", "Ctrl+X"),
            (System.Windows.Input.ApplicationCommands.Copy, "Kopyala", "Copy", "Ctrl+C"),
            (System.Windows.Input.ApplicationCommands.Paste, "Yapıştır", "Paste", "Ctrl+V"),
            (System.Windows.Input.ApplicationCommands.SelectAll, "Tümünü seç", "Select all", "Ctrl+A"),
        })
            menu.Items.Add(new MenuItem { Command = command, Header = L.S(tr, en), InputGestureText = keys });
        // WPF opens it by itself, and pages have to wait while it is open.
        menu.Opened += (_, _) => Menu.Track(menu);
        Application.Current.Resources["TextMenu"] = menu;
    }

    /// <summary>After a change of language: open windows are made again, as after a change of theme.</summary>
    public static void LanguageChanged()
    {
        LoadTextMenu();
        Changed?.Invoke();
    }

    // MARK: Colours

    public static bool SystemPrefersDark() => Personalize("AppsUseLightTheme") == 0;
    static bool TransparencyOn() => Personalize("EnableTransparency") != 0;

    static int? Personalize(string name)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue(name) as int?;
        }
        catch (Exception) { return null; }
    }

    /// <summary>What Lanes uses of Windows' own look: light or dark, contrast, transparency and the contrast colours.</summary>
    static (bool, bool, bool, int) Look(AppTheme choice) => SystemParameters.HighContrast
        ? (HighContrast.IsDark, true, TransparencyOn(), HighContrast.Fingerprint)
        : (choice == AppTheme.Dark || choice == AppTheme.System && SystemPrefersDark(), false, TransparencyOn(), 0);

    static (bool, bool, bool, int) applied;

    /// <summary>
    /// Windows said that a setting changed, which can be anything. Only a different look is applied,
    /// because every page is made again for it.
    /// </summary>
    public static void SystemChanged(AppTheme choice) { if (Look(choice) != applied) Apply(choice); }

    public static void Apply(AppTheme choice)
    {
        applied = Look(choice);
        Application.Current.Resources["PopupMotion"] = SystemParameters.ClientAreaAnimation ? PopupAnimation.Fade : PopupAnimation.None;
        ResourceDictionary colors;
        if (SystemParameters.HighContrast)
        {
            colors = HighContrast.Colors();
            IsDark = HighContrast.IsDark;
        }
        else
        {
            IsDark = choice == AppTheme.Dark || (choice == AppTheme.System && SystemPrefersDark());
            colors = new ResourceDictionary { Source = new Uri($"pack://application:,,,/Theme/{(IsDark ? "Dark" : "Light")}.xaml") };
        }
        var merged = Application.Current.Resources.MergedDictionaries;
        if (merged.Count > 0) merged[0] = colors; else merged.Insert(0, colors);
        foreach (var weak in windows.ToList())
        {
            if (weak.TryGetTarget(out var w)) Backdrop(w); else windows.Remove(weak);
        }
        Changed?.Invoke();
    }

    // MARK: Windows

    /// <summary>The size a window opens with, smaller on a small screen, so that its title bar stays on it.</summary>
    public static (double Width, double Height) StartSize(double width, double height)
    {
        var room = SystemParameters.WorkArea;
        return (Math.Min(width, room.Width - 32), Math.Min(height, room.Height - 32));
    }

    /// <summary>The screen a window is on, without the taskbar, in the window's own units.</summary>
    public static Rect RoomOf(Window window)
    {
        var area = System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(window).Handle).WorkingArea;
        var dpi = VisualTreeHelper.GetDpi(window);
        return new Rect(area.X / dpi.DpiScaleX, area.Y / dpi.DpiScaleY, area.Width / dpi.DpiScaleX, area.Height / dpi.DpiScaleY);
    }

    /// <summary>WPF centres a window on the screen with the pointer, which may be lower than the main one. The title bar has to stay in reach.</summary>
    static void KeepOnScreen(Window window)
    {
        var room = RoomOf(window);
        if (window.WindowState != WindowState.Normal || window.Top >= room.Top) return;
        window.Height = Math.Min(window.Height, room.Height - 32);
        window.Top = room.Top + 16;
    }

    static readonly DependencyProperty KindProperty = DependencyProperty.RegisterAttached("Kind", typeof(WindowKind), typeof(Theme));

    /// <summary>Gives a window Lanes' font, colours and frame. Call it first in the constructor.</summary>
    /// <param name="resizes">False for a window with a fixed size, such as the tour. It paints its whole ground and draws its own close button.</param>
    public static void Prepare(Window window, WindowKind kind, bool resizes = true)
    {
        window.SetValue(KindProperty, kind);
        if (!resizes) window.ResizeMode = ResizeMode.NoResize;
        window.SetResourceReference(Control.FontFamilyProperty, "UiFont");
        window.FontSize = 13;
        window.SetResourceReference(Control.ForegroundProperty, "T1");
        window.SetResourceReference(Control.BackgroundProperty, kind == WindowKind.Main ? "WindowBackground" : "Pop");
        window.UseLayoutRounding = true;
        window.SnapsToDevicePixels = true;
        // Text over Mica can't use ClearType, and mixing the two looks uneven. The bundled fonts
        // have no hints, which stretch small text to whole pixels, so "Ideal" keeps their true shape.
        TextOptions.SetTextRenderingMode(window, TextRenderingMode.Grayscale);
        TextOptions.SetTextFormattingMode(window, TextFormattingMode.Ideal);
        window.Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/Assets/Lanes.ico"));
        if (kind != WindowKind.Main)
        {
            window.WindowStyle = WindowStyle.None;
            window.ResizeMode = ResizeMode.NoResize;
            window.ShowInTaskbar = false;
        }
        WindowChrome.SetWindowChrome(window, new WindowChrome
        {
            GlassFrameThickness = new Thickness(-1),
            // Windows adds the resize border, which together makes the 40 of the title strip.
            CaptionHeight = kind != WindowKind.Main ? 0 : resizes ? 34 : 40,
            CornerRadius = new CornerRadius(0),
            ResizeBorderThickness = window.ResizeMode == ResizeMode.NoResize ? new Thickness(0) : new Thickness(6),
            UseAeroCaptionButtons = kind == WindowKind.Main && resizes && MicaSupported,
        });
        windows.Add(new WeakReference<Window>(window));
        window.SourceInitialized += (_, _) =>
        {
            Backdrop(window);
            if (kind == WindowKind.Main && !Pictures) KeepOnScreen(window);
            // A window sized to its content is measured with the old frame first.
            if (window.SizeToContent != SizeToContent.Manual) window.InvalidateMeasure();
        };
    }

    /// <summary>The line around a dialog or the palette, where Windows doesn't draw one.</summary>
    public static Border Edge(UIElement content)
    {
        var edge = new Border { Child = content, BorderThickness = new Thickness(RoundsWindows ? 0 : 1) };
        edge.SetResourceReference(Border.BorderBrushProperty, "PopLine");
        return edge;
    }

    static void Backdrop(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero || Pictures) return;
        var dark = IsDark ? 1 : 0;
        DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
        var round = DWMWCP_ROUND;
        DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
        if ((WindowKind)window.GetValue(KindProperty) != WindowKind.Main)
        {
            if (!RoundsWindows) return;
            var line = ((SolidColorBrush)Ui.Res("PopLine")).Color;
            var color = line.R | line.G << 8 | line.B << 16;
            DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref color, sizeof(int));
            return;
        }
        var mica = MicaSupported;
        if (window.ResizeMode != ResizeMode.NoResize) WindowChrome.GetWindowChrome(window).UseAeroCaptionButtons = mica;
        // Windows draws its buttons under the window's content, so nothing may cover them.
        if (mica) window.Background = Brushes.Transparent;
        else window.SetResourceReference(Control.BackgroundProperty, "WindowBackground");
        if (HwndSource.FromHwnd(hwnd) is { CompositionTarget: { } target })
            target.BackgroundColor = mica ? Colors.Transparent : ((SolidColorBrush)Ui.Res("WindowBackground")).Color;
        var type = mica ? DWMSBT_TABBEDWINDOW : DWMSBT_NONE;
        DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref type, sizeof(int));
    }

    const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    const int DWMWA_BORDER_COLOR = 34;
    const int DWMWA_SYSTEMBACKDROP_TYPE = 38;
    const int DWMWCP_ROUND = 2;
    const int DWMSBT_NONE = 1;
    /// <summary>"Mica Alt", the stronger one: the ground around a page has to be darker than the page.</summary>
    const int DWMSBT_TABBEDWINDOW = 4;

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}

/// <summary>Windows' contrast themes: the same colour names, filled from the user's system colours.</summary>
static class HighContrast
{
    public static int Fingerprint => HashCode.Combine(SystemColors.WindowColor, SystemColors.WindowTextColor, SystemColors.HighlightColor, SystemColors.HighlightTextColor,
        SystemColors.ControlColor, SystemColors.ControlTextColor, SystemColors.GrayTextColor);

    public static bool IsDark => SystemColors.WindowColor.R + SystemColors.WindowColor.G + SystemColors.WindowColor.B < 384;

    public static ResourceDictionary Colors()
    {
        var d = new ResourceDictionary();
        void Put(Color color, params string[] keys)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            foreach (var key in keys) d[key] = brush;
        }
        Put(SystemColors.WindowColor, "WindowBackground", "Layer", "Card", "Sub", "Pop", "Field", "Seg", "Stage", "OkSoft", "WarnSoft", "BadSoft", "InfoSoft");
        // Over the lines of the timesheet, which have to go on through it.
        Put(System.Windows.Media.Colors.Transparent, "Today");
        Put(SystemColors.WindowTextColor, "T1", "T2", "T3", "LayerLine", "CardLine", "Hair", "PopLine", "SegLine", "SwOff", "FieldEdge", "Ok", "OkDot", "OkLine", "Warn", "WarnLine", "Bad", "BadLine", "Info", "InfoLine", "Thumb", "Stub");
        Put(SystemColors.HighlightColor, "Acc", "AccH", "AccP", "SegOn", "Selection", "BadFill", "BadFillH");
        Put(SystemColors.HighlightTextColor, "AccT", "Knob", "SegOnT", "BadFillT");
        Put(Color.FromArgb(0x55, SystemColors.HighlightColor.R, SystemColors.HighlightColor.G, SystemColors.HighlightColor.B), "AccSoft", "Hover", "Press", "Sel");
        Put(SystemColors.ControlColor, "Ctl", "CtlH", "CtlP", "CtlDis", "Track");
        Put(SystemColors.ControlTextColor, "CtlLine", "CtlLine1", "CtlLine2");
        Put(SystemColors.GrayTextColor, "Dis");
        Put(Color.FromArgb(0x99, 0, 0, 0), "Smoke");
        d["ShadowColor"] = System.Windows.Media.Colors.Transparent;
        return d;
    }
}
