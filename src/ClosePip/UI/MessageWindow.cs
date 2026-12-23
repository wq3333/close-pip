using ClosePip.Interop;

namespace ClosePip.UI;

/// <summary>
/// A hidden top-level window used as the message target for hooks, timers and
/// the TaskbarCreated broadcast. It is intentionally not a message-only window
/// because those do not receive broadcasts.
/// </summary>
internal sealed class MessageWindow : NativeWindow, IDisposable
{
    private bool _disposed;

    internal MessageWindow()
    {
        CreateHandle(new CreateParams
        {
            Caption = "ClosePip.MessageWindow",
            Style = 0,
            ExStyle = 0,
            X = 0,
            Y = 0,
            Width = 0,
            Height = 0,
        });
    }

    internal event Action<int>? MessageReceived;

    internal bool Post(int message)
    {
        if (_disposed || Handle == IntPtr.Zero) return false;
        return NativeMethods.PostMessageW(Handle, unchecked((uint)message), IntPtr.Zero, IntPtr.Zero);
    }

    protected override void WndProc(ref Message m)
    {
        try
        {
            if (!_disposed) MessageReceived?.Invoke(m.Msg);
        }
        finally
        {
            base.WndProc(ref m);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        MessageReceived = null;
        if (Handle != IntPtr.Zero) DestroyHandle();
    }
}
