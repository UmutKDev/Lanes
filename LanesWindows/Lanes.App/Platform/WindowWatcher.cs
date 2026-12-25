namespace Lanes.App.Platform;

/// <summary>Tells Lanes about windows of any program the moment something happens to them, such as one coming to the front.</summary>
sealed class WindowWatcher : IDisposable
{
    readonly Native.WinEventProc proc;
    readonly IntPtr hook;

    /// <param name="first">The first and last event to hear of, from <see cref="Native"/>.</param>
    /// <param name="seen">Gets the event and its window, on the thread that made the watcher.</param>
    public WindowWatcher(uint first, uint last, Action<uint, IntPtr> seen)
    {
        const int wholeWindow = 0;
        proc = (_, what, hwnd, part, _, _, _) => { if (part == wholeWindow) seen(what, hwnd); };
        hook = Native.SetWinEventHook(first, last, IntPtr.Zero, proc, 0, 0, Native.WINEVENT_OUTOFCONTEXT);
    }

    public void Dispose()
    {
        if (hook != IntPtr.Zero) Native.UnhookWinEvent(hook);
    }
}
