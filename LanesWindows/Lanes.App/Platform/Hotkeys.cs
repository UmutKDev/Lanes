using System.Windows.Interop;
using Lanes.Core;

namespace Lanes.App.Platform;

/// <summary>System-wide shortcuts through <c>RegisterHotKey</c> on a hidden message window.</summary>
sealed class Hotkeys : IDisposable
{
    readonly HwndSource source;
    readonly Dictionary<int, string> targets = new();
    readonly Action<string> fire;
    int nextId = 1;

    public Hotkeys(Action<string> fire)
    {
        this.fire = fire;
        source = new HwndSource(new HwndSourceParameters("LanesHotkeys") { Width = 0, Height = 0, WindowStyle = 0, ParentWindow = new IntPtr(-3) });
        source.AddHook(Hook);
    }

    /// <summary>Registers every binding. Returns the targets whose keys another program already holds.</summary>
    public List<string> Apply(ShortcutBindings bindings)
    {
        Clear();
        var failed = new List<string>();
        foreach (var (target, shortcut) in bindings.ByTarget)
        {
            if (!shortcut.IsAllowed) continue;
            var id = nextId++;
            if (Native.RegisterHotKey(source.Handle, id, Modifiers(shortcut.Modifiers) | Native.MOD_NOREPEAT, (uint)shortcut.VirtualKey)) targets[id] = target;
            else failed.Add(target);
        }
        return failed;
    }

    static uint Modifiers(ShortcutModifiers m) =>
        (m.HasFlag(ShortcutModifiers.Alt) ? Native.MOD_ALT : 0) | (m.HasFlag(ShortcutModifiers.Control) ? Native.MOD_CONTROL : 0)
        | (m.HasFlag(ShortcutModifiers.Shift) ? Native.MOD_SHIFT : 0) | (m.HasFlag(ShortcutModifiers.Windows) ? Native.MOD_WIN : 0);

    void Clear()
    {
        foreach (var id in targets.Keys) Native.UnregisterHotKey(source.Handle, id);
        targets.Clear();
    }

    IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Native.WM_HOTKEY && targets.TryGetValue(wParam.ToInt32(), out var target))
        {
            handled = true;
            fire(target);
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        Clear();
        source.Dispose();
    }
}
