using ClosePip.Interop;

namespace ClosePip.Core;

/// <summary>
/// Tracks how many PiP windows currently exist. WinEvents make the cache react
/// immediately to browser windows appearing/disappearing; a timer reconciles.
/// </summary>
internal sealed class PipMonitor : IDisposable
{
    private readonly IntPtr _notifyWindow;
    private readonly WinEventDelegate _winEventCallback;
    private readonly List<IntPtr> _winEventHooks = [];
    private readonly System.Windows.Forms.Timer _fallbackTimer;
    private int _count = -1;
    private bool _refreshScheduled;
    private bool _disposed;

    internal PipMonitor(IntPtr notifyWindow)
    {
        _notifyWindow = notifyWindow;
        _winEventCallback = OnWinEvent;
        _fallbackTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        _fallbackTimer.Tick += (_, _) => RefreshNow();
    }

    internal event Action<int>? CountChanged;

    internal int Count => Volatile.Read(ref _count);

    internal bool HasPip => Count > 0;

    internal void Start()
    {
        if (_disposed) return;

        foreach (var eventType in new[]
                 {
                     NativeMethods.EVENT_OBJECT_DESTROY,
                     NativeMethods.EVENT_OBJECT_SHOW,
                     NativeMethods.EVENT_OBJECT_HIDE,
                     NativeMethods.EVENT_OBJECT_NAMECHANGE,
                 })
        {
            var hook = NativeMethods.SetWinEventHook(
                eventType,
                eventType,
                IntPtr.Zero,
                _winEventCallback,
                0,
                0,
                NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS);
            if (hook != IntPtr.Zero) _winEventHooks.Add(hook);
        }

        // If WinEvents cannot be installed, poll a little more often.
        _fallbackTimer.Interval = _winEventHooks.Count > 0 ? 1000 : 250;
        _fallbackTimer.Start();
        RefreshNow();
    }

    internal void ScheduleRefresh()
    {
        if (_disposed || _refreshScheduled) return;
        _refreshScheduled = true;
        if (!NativeMethods.PostMessageW(
                _notifyWindow,
                AppMessages.RefreshPip,
                IntPtr.Zero,
                IntPtr.Zero))
        {
            _refreshScheduled = false;
        }
    }

    internal void RefreshNow()
    {
        _refreshScheduled = false;
        if (_disposed) return;

        int count;
        try
        {
            count = PipDetector.FindAll().Count;
        }
        catch
        {
            count = 0;
        }

        if (count == Volatile.Read(ref _count)) return;
        Volatile.Write(ref _count, count);
        CountChanged?.Invoke(count);
    }

    private void OnWinEvent(
        IntPtr hWinEventHook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime)
    {
        if (hwnd == IntPtr.Zero) return;
        if (idObject != NativeMethods.OBJID_WINDOW || idChild != NativeMethods.CHILDID_SELF) return;
        ScheduleRefresh();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _fallbackTimer.Stop();
        _fallbackTimer.Dispose();
        foreach (var hook in _winEventHooks)
        {
            NativeMethods.UnhookWinEvent(hook);
        }

        _winEventHooks.Clear();
    }
}
