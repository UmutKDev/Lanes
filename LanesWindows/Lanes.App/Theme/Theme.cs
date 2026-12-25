using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using Lanes.Core;

namespace Lanes.App;

/// <summary>Light and dark colours, Mica behind every Lanes window, and the dark title bar.</summary>
static class Theme
{
    public static bool IsDark { get; private set; }
    public static event Action? Changed;

    static readonly List<WeakReference<Window>> windows = new();

    public static bool SystemPrefersDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int light && light == 0;
        }
        catch (Exception) { return false; }
    }

    public static void Apply(AppTheme choice)
    {
        var dark = choice == AppTheme.Dark || (choice == AppTheme.System && SystemPrefersDark());
        IsDark = dark;
        var merged = Application.Current.Resources.MergedDictionaries;
        var colors = new ResourceDictionary { Source = new Uri($"pack://application:,,,/Theme/{(dark ? "Dark" : "Light")}.xaml") };
        if (merged.Count > 0) merged[0] = colors; else merged.Insert(0, colors);
        foreach (var weak in windows.ToList())
        {
            if (weak.TryGetTarget(out var w)) Backdrop(w); else windows.Remove(weak);
        }
        Changed?.Invoke();
    }

    /// <summary>Gives a window Lanes' font, colours and backdrop.</summary>
    public static void Prepare(Window window, bool mica = true)
    {
        window.FontFamily = (FontFamily)Application.Current.FindResource("UiFont");
        window.SetResourceReference(Control.ForegroundProperty, "TextPrimary");
        window.SetResourceReference(Window.BackgroundProperty, "WindowBackground");
        window.UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(window, TextFormattingMode.Ideal);
        windows.Add(new WeakReference<Window>(window));
        window.Tag = mica;
        window.SourceInitialized += (_, _) => Backdrop(window);
    }

    static bool MicaSupported => Environment.OSVersion.Version.Build >= 22621;

    static void Backdrop(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;
        var dark = IsDark ? 1 : 0;
        DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
        var round = DWMWCP_ROUND;
        DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
        if (window.Tag is not true || !MicaSupported || window.WindowStyle == WindowStyle.None) return;
        // Mica shows through a transparent WPF surface with the frame extended over it.
        window.Background = Brushes.Transparent;
        if (HwndSource.FromHwnd(hwnd) is { CompositionTarget: { } target }) target.BackgroundColor = Colors.Transparent;
        var margins = new Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 };
        DwmExtendFrameIntoClientArea(hwnd, ref margins);
        var mica = DWMSBT_MAINWINDOW;
        DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref mica, sizeof(int));
    }

    const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    const int DWMWA_SYSTEMBACKDROP_TYPE = 38;
    const int DWMWCP_ROUND = 2;
    const int DWMSBT_MAINWINDOW = 2;

    [StructLayout(LayoutKind.Sequential)]
    struct Margins { public int Left, Right, Top, Bottom; }

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    [DllImport("dwmapi.dll")] static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref Margins margins);
}
