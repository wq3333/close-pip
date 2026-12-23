using ClosePip.Interop;

namespace ClosePip.Core;

/// <summary>
/// Tracks how many PiP windows currently exist. WinEvents make the cache react
/// immediately to browser windows appearing/disappearing; a timer reconciles.
/// </summary>
internal sealed class PipMonitor : IDisposable
{
    private readonly PipScanner _scanner;
    private readonly WinEventDelegate _winEventCallback;
    private readonly List<IntPtr> _winEventHooks = [];
    private readonly System.Windows.Forms.Timer _fallbackTimer;
    private int _count = -1;
    private bool _refreshPending;
    private bool _refreshing;
    private bool _disposed;

    internal PipMonitor(PipScanner scanner)
    {
        _scanner = scanner;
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
        if (_disposed) return;
        _refreshPending = true;
        if (!_refreshing) _ = RefreshLoopAsync();
    }

    internal void RefreshNow() => ScheduleRefresh();

    private async Task RefreshLoopAsync()
    {
        _refreshing = true;
        try
        {
            while (!_disposed && _refreshPending)
            {
                _refreshPending = false;
                int count;
                try
                {
                    count = (await _scanner.ScanAsync()).Count;
                }
                catch
                {
                    count = 0;
                }

                if (_disposed) return;
                if (count == Volatile.Read(ref _count)) continue;
                Volatile.Write(ref _count, count);
                CountChanged?.Invoke(count);
            }
        }
        finally
        {
            _refreshing = false;
            if (!_disposed && _refreshPending) _ = RefreshLoopAsync();
        }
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
