using System.ComponentModel;
using System.Runtime.InteropServices;
using ClosePip.Interop;

namespace ClosePip.Core;

/// <summary>
/// A WH_KEYBOARD_LL hook that watches the configured shortcut globally. It only
/// consumes the key when a PiP window is known to exist, or while recording a
/// new shortcut. The callback never enumerates windows or performs I/O.
/// </summary>
internal sealed class KeyboardHook : IDisposable
{
    private readonly IntPtr _notifyWindow;
    private readonly Func<bool> _isEnabled;
    private readonly Func<Hotkey> _getHotkey;
    private readonly Func<bool> _hasPip;
    private readonly LowLevelKeyboardProc _callback;
    private IntPtr _hook;
    private bool _capturing;
    private int _captureSwallowVirtualKey;
    private int _closeSwallowVirtualKey;
    private CaptureAttempt? _pendingCapture;
    private bool _disposed;

    internal KeyboardHook(
        IntPtr notifyWindow,
        Func<bool> isEnabled,
        Func<Hotkey> getHotkey,
        Func<bool> hasPip)
    {
        _notifyWindow = notifyWindow;
        _isEnabled = isEnabled;
        _getHotkey = getHotkey;
        _hasPip = hasPip;
        _callback = HookCallback;

        var module = NativeMethods.GetModuleHandleW(null);
        _hook = NativeMethods.SetWindowsHookExW(NativeMethods.WH_KEYBOARD_LL, _callback, module, 0);
        if (_hook == IntPtr.Zero)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "无法安装全局键盘钩子。");
        }
    }

    internal bool IsInstalled => _hook != IntPtr.Zero;

    internal void BeginCapture()
    {
        if (_disposed) return;
        _pendingCapture = null;
        _capturing = true;
    }

    internal void CancelCapture()
    {
        _capturing = false;
        _pendingCapture = null;
    }

    internal CaptureAttempt? TakeCaptureAttempt()
    {
        var attempt = _pendingCapture;
        _pendingCapture = null;
        return attempt;
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode < NativeMethods.HC_ACTION)
        {
            return NativeMethods.CallNextHookEx(_hook, nCode, wParam, lParam);
        }

        try
        {
            var message = wParam.ToInt32();
            var isKeyDown = message == NativeMethods.WM_KEYDOWN || message == NativeMethods.WM_SYSKEYDOWN;
            var isKeyUp = message == NativeMethods.WM_KEYUP || message == NativeMethods.WM_SYSKEYUP;
            if (!isKeyDown && !isKeyUp)
            {
                return NativeMethods.CallNextHookEx(_hook, nCode, wParam, lParam);
            }

            var data = Marshal.PtrToStructure<NativeMethods.KBDLLHOOKSTRUCT>(lParam);
            var virtualKey = (int)(data.vkCode & 0xFF);

            if (isKeyDown)
            {
                // Repeats from a key that was already consumed stay consumed.
                if (_captureSwallowVirtualKey == virtualKey || _closeSwallowVirtualKey == virtualKey)
                {
                    return (IntPtr)1;
                }

                if (_capturing)
                {
                    if (Hotkey.IsModifierKey(virtualKey))
                    {
                        // Let modifiers pass; the main key will be captured.
                        return NativeMethods.CallNextHookEx(_hook, nCode, wParam, lParam);
                    }

                    _capturing = false;
                    var modifiers = Hotkey.GetCurrentModifiers();
                    _pendingCapture = Hotkey.TryCreate(virtualKey, modifiers, out var captured, out var error)
                        ? new CaptureAttempt(captured, null)
                        : new CaptureAttempt(null, error);
                    _captureSwallowVirtualKey = virtualKey;
                    NativeMethods.PostMessageW(
                        _notifyWindow,
                        AppMessages.HotkeyCaptured,
                        IntPtr.Zero,
                        IntPtr.Zero);
                    return (IntPtr)1;
                }

                if (!_isEnabled())
                {
                    return NativeMethods.CallNextHookEx(_hook, nCode, wParam, lParam);
                }

                var hotkey = _getHotkey();
                if (hotkey.Matches(virtualKey, Hotkey.GetCurrentModifiers()) && _hasPip())
                {
                    if (!NativeMethods.PostMessageW(
                            _notifyWindow,
                            AppMessages.CloseRequested,
                            IntPtr.Zero,
                            IntPtr.Zero))
                    {
                        return NativeMethods.CallNextHookEx(_hook, nCode, wParam, lParam);
                    }

                    _closeSwallowVirtualKey = virtualKey;
                    return (IntPtr)1;
                }

                return NativeMethods.CallNextHookEx(_hook, nCode, wParam, lParam);
            }

            if (_captureSwallowVirtualKey == virtualKey)
            {
                _captureSwallowVirtualKey = 0;
                return (IntPtr)1;
            }

            if (_closeSwallowVirtualKey == virtualKey)
            {
                _closeSwallowVirtualKey = 0;
                return (IntPtr)1;
            }

            return NativeMethods.CallNextHookEx(_hook, nCode, wParam, lParam);
        }
        catch
        {
            // Never let a managed exception escape a native hook callback.
            return NativeMethods.CallNextHookEx(_hook, nCode, wParam, lParam);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _capturing = false;
        _pendingCapture = null;
        if (_hook != IntPtr.Zero)
        {
            NativeMethods.UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
        }
    }
}
