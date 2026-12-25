namespace Lanes.App.Platform;

/// <summary>Tells Lanes which window is in front, the moment it changes.</summary>
sealed class ForegroundWatcher : IDisposable
{
    readonly Native.WinEventProc proc;
    readonly IntPtr hook;

    public ForegroundWatcher(Action<IntPtr> changed)
    {
        proc = (_, _, hwnd, _, _, _, _) => changed(hwnd);
        hook = Native.SetWinEventHook(Native.EVENT_SYSTEM_FOREGROUND, Native.EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, proc, 0, 0, Native.WINEVENT_OUTOFCONTEXT);
    }

    public void Dispose()
    {
        if (hook != IntPtr.Zero) Native.UnhookWinEvent(hook);
    }
}
