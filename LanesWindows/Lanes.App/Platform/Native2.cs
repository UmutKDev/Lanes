using System.Runtime.InteropServices;

namespace Lanes.App.Platform;

static partial class Native
{
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint vk);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr hwnd, int id);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
    [DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out Rect value, int size);
    [DllImport("user32.dll")] public static extern bool GetLastInputInfo(ref LastInputInfo info);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint type);
    [DllImport("user32.dll")] static extern IntPtr GetKeyboardLayout(uint thread);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ToUnicodeEx(uint vk, uint scan, byte[] state, [Out] char[] text, int size, uint flags, IntPtr layout);
    [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr hwnd, uint which);
    [DllImport("user32.dll")] public static extern IntPtr GetLastActivePopup(IntPtr hwnd);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] static extern int GetWindowLong(IntPtr hwnd, int index);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int GetPackagesByPackageFamily(string family, ref uint count, [Out] IntPtr[]? names, ref uint length, [Out] char[]? buffer);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int GetPackagePathByFullName(string name, ref uint length, [Out] char[]? path);

    /// <summary>The folder Windows installed a package in for this user, or null when it isn't installed.</summary>
    public static string? PackageFolder(string family)
    {
        const int moreData = 122;
        uint count = 0, length = 0;
        if (GetPackagesByPackageFamily(family, ref count, null, ref length, null) != moreData || count == 0) return null;
        var buffer = new char[length];
        if (GetPackagesByPackageFamily(family, ref count, new IntPtr[count], ref length, buffer) != 0) return null;
        // The names stand one after the other, each with a zero at its end.
        var name = new string(buffer).Split('\0')[0];
        uint size = 0;
        if (GetPackagePathByFullName(name, ref size, null) != moreData) return null;
        var path = new char[size];
        return GetPackagePathByFullName(name, ref size, path) == 0 ? new string(path).TrimEnd('\0') : null;
    }

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)] static extern int AssocQueryStringW(int flags, int what, string scheme, string? extra, [Out] char[] text, ref int length);
    [DllImport("shell32.dll")] static extern void SHChangeNotify(int what, uint flags, IntPtr first, IntPtr second);

    /// <summary>The registered class Windows opens a scheme with, or null when it can't tell.</summary>
    public static string? SchemeOwner(string scheme)
    {
        const int isProtocol = 0x1000, progId = 20;
        var text = new char[512];
        var length = text.Length;
        return AssocQueryStringW(isProtocol, progId, scheme, null, text, ref length) == 0 ? new string(text).Split('\0')[0] : null;
    }

    /// <summary>Tells Windows to read again which app opens what.</summary>
    public static void AssociationsChanged() => SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);

    public delegate void WinEventProc(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);
    [DllImport("user32.dll")] public static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc proc, uint pid, uint thread, uint flags);
    [DllImport("user32.dll")] public static extern bool UnhookWinEvent(IntPtr hook);

    public const uint EVENT_SYSTEM_FOREGROUND = 3;
    /// <summary>The user starts to move or resize a window, and is done with it.</summary>
    public const uint EVENT_SYSTEM_MOVESIZESTART = 10, EVENT_SYSTEM_MOVESIZEEND = 11;
    public const uint WINEVENT_OUTOFCONTEXT = 0;
    public const int WM_HOTKEY = 0x0312;
    public const uint WM_CLOSE = 0x0010;
    public const uint MOD_ALT = 1, MOD_CONTROL = 2, MOD_SHIFT = 4, MOD_WIN = 8, MOD_NOREPEAT = 0x4000;
    public const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40, SWP_ASYNCWINDOWPOS = 0x4000;
    public const int SW_HIDE = 0, SW_MINIMIZE = 6, SW_SHOWNOACTIVATE = 4;

    [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] public struct LastInputInfo { public uint Size; public uint Time; }

    /// <summary>Seconds since the user last touched the keyboard or mouse.</summary>
    public static double IdleSeconds()
    {
        var info = new LastInputInfo { Size = (uint)Marshal.SizeOf<LastInputInfo>() };
        return GetLastInputInfo(ref info) ? unchecked((uint)Environment.TickCount - info.Time) / 1000.0 : 0;
    }

    /// <summary>Whether a mouse button is down right now, also before its message arrived.</summary>
    public static bool IsMouseDown() => GetAsyncKeyState(1) < 0 || GetAsyncKeyState(2) < 0;

    /// <summary>The character a key types by itself, or null when it types none.</summary>
    public static char? CharacterOf(int virtualKey)
    {
        const uint MAPVK_VK_TO_CHAR = 2;
        var typed = (char)(MapVirtualKey((uint)virtualKey, MAPVK_VK_TO_CHAR) & 0x7FFF);
        return typed > ' ' ? typed : null;
    }

    /// <summary>The character a key types together with AltGr on the keyboard in use, such as @ on Q. Null when there is none.</summary>
    public static char? TypedWithAltGr(int virtualKey)
    {
        const int VK_CONTROL = 0x11, VK_MENU = 0x12;
        const uint LeavesTheKeyboardAlone = 4;
        var state = new byte[256];
        state[VK_CONTROL] = state[VK_MENU] = 0x80;
        var text = new char[8];
        var count = ToUnicodeEx((uint)virtualKey, MapVirtualKey((uint)virtualKey, 0), state, text, text.Length, LeavesTheKeyboardAlone, GetKeyboardLayout(0));
        // Below zero is an accent that waits for its letter.
        return count != 0 && text[0] > ' ' ? text[0] : null;
    }

    const uint GA_ROOTOWNER = 3;

    /// <summary>The window a dialog belongs to, or the window itself.</summary>
    public static IntPtr OwnerOf(IntPtr hwnd) => GetAncestor(hwnd, GA_ROOTOWNER);

    /// <summary>Whether this is an app's real window: one the user can resize, not a message or a small box that floats over everything.</summary>
    public static bool IsMainWindow(IntPtr hwnd)
    {
        const int GWL_STYLE = -16, GWL_EXSTYLE = -20, WS_THICKFRAME = 0x40000, WS_EX_TOPMOST = 0x8;
        return hwnd != IntPtr.Zero && IsWindowVisible(hwnd) && GetWindow(hwnd, GW_OWNER) == IntPtr.Zero
            && (GetWindowLong(hwnd, GWL_STYLE) & WS_THICKFRAME) != 0 && (GetWindowLong(hwnd, GWL_EXSTYLE) & WS_EX_TOPMOST) == 0;
    }

    /// <summary>
    /// Puts a window of another program above the others without giving it the keyboard. Windows
    /// often refuses a plain "to the top" for it, but not on and off again as "always on top".
    /// </summary>
    public static void Lift(IntPtr hwnd)
    {
        const uint flags = SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_ASYNCWINDOWPOS;
        SetWindowPos(hwnd, new IntPtr(-1), 0, 0, 0, 0, flags);
        SetWindowPos(hwnd, new IntPtr(-2), 0, 0, 0, 0, flags);
    }

    /// <summary>Whether the first window stands above the second.</summary>
    public static bool IsAbove(IntPtr first, IntPtr second)
    {
        const uint GW_HWNDNEXT = 2;
        for (var at = GetWindow(first, GW_HWNDNEXT); at != IntPtr.Zero; at = GetWindow(at, GW_HWNDNEXT))
            if (at == second) return true;
        return false;
    }

    /// <summary>The part of a window the user sees. Windows adds an invisible border for resizing around it.</summary>
    public static Rect VisibleRect(IntPtr hwnd)
    {
        GetWindowRect(hwnd, out var whole);
        const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
        return DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out var visible, Marshal.SizeOf<Rect>()) == 0 && visible.Right > visible.Left ? visible : whole;
    }

    public static int ProcessOf(IntPtr hwnd)
    {
        GetWindowThreadProcessId(hwnd, out var pid);
        return pid;
    }

    [ComImport, Guid("56FDF344-FD6D-11d0-958A-006097C9A090"), ClassInterface(ClassInterfaceType.None)]
    class TaskbarListClass;

    [ComImport, Guid("56FDF342-FD6D-11d0-958A-006097C9A090"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ITaskbarList
    {
        void HrInit();
        void AddTab(IntPtr hwnd);
        void DeleteTab(IntPtr hwnd);
        void ActivateTab(IntPtr hwnd);
        void SetActiveAlt(IntPtr hwnd);
    }

    static ITaskbarList? taskbar;

    /// <summary>Takes a window's button off the taskbar, or puts it back.</summary>
    public static void SetTaskbarButton(IntPtr hwnd, bool visible)
    {
        try
        {
            if (taskbar == null)
            {
                taskbar = (ITaskbarList)new TaskbarListClass();
                taskbar.HrInit();
            }
            if (visible) taskbar.AddTab(hwnd); else taskbar.DeleteTab(hwnd);
        }
        catch (COMException) { }
    }
}
