using ClosePip.Interop;

namespace ClosePip.Core;

internal enum CloseOutcome
{
    Closed,
    NoPip,
    Failed,
}

internal sealed record CloseResult(CloseOutcome Outcome, PipWindow? Window, string? Message);

/// <summary>Serializes close requests and politely asks the browser to close one PiP window.</summary>
internal sealed class PipCloseService : IDisposable
{
    private const int CloseTimeoutMilliseconds = 1000;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly PipScanner _scanner;
    private bool _disposed;

    internal PipCloseService(PipScanner scanner)
    {
        _scanner = scanner;
    }

    internal async Task<CloseResult> CloseTopmostAsync()
    {
        if (_disposed) return new CloseResult(CloseOutcome.NoPip, null, null);
        await _gate.WaitAsync().ConfigureAwait(true);
        try
        {
            if (_disposed) return new CloseResult(CloseOutcome.NoPip, null, null);

            // Re-enumerate every time. A cached HWND can be recycled by Windows
            // between the time it was seen and the time the shortcut is pressed.
            var window = (await _scanner.ScanAsync()).FirstOrDefault();
            if (window is null) return new CloseResult(CloseOutcome.NoPip, null, null);

            if (!NativeMethods.PostMessageW(
                    window.Handle,
                    NativeMethods.WM_CLOSE,
                    IntPtr.Zero,
                    IntPtr.Zero))
            {
                return new CloseResult(
                    CloseOutcome.Failed,
                    window,
                    "无法向画中画窗口发送关闭消息。若浏览器以管理员身份运行，请以相同权限运行 ClosePip。");
            }

            var deadline = Environment.TickCount64 + CloseTimeoutMilliseconds;
            while (Environment.TickCount64 < deadline)
            {
                await Task.Delay(40).ConfigureAwait(true);
                if (!IsStillVisible(window.Handle))
                {
                    return new CloseResult(CloseOutcome.Closed, window, null);
                }
            }

            return IsStillVisible(window.Handle)
                ? new CloseResult(
                    CloseOutcome.Failed,
                    window,
                    "浏览器没有在预期时间内关闭画中画窗口。请稍后重试，或使用浏览器自己的关闭按钮。")
                : new CloseResult(CloseOutcome.Closed, window, null);
        }
        finally
        {
            if (!_disposed) _gate.Release();
        }
    }

    private static bool IsStillVisible(IntPtr hWnd) =>
        NativeMethods.IsWindow(hWnd) && NativeMethods.IsWindowVisible(hWnd);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _gate.Dispose();
    }
}
