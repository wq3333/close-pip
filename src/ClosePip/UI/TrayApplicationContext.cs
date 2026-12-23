using System.ComponentModel;
using ClosePip.Core;
using ClosePip.Interop;

namespace ClosePip.UI;

/// <summary>Owns the tray icon, hidden message window, hooks and settings window.</summary>
internal sealed class TrayApplicationContext : ApplicationContext
{
    private readonly SettingsStore _settingsStore;
    private AppSettings _settings;
    private readonly MessageWindow _messageWindow;
    private readonly PipScanner _scanner;
    private readonly PipMonitor _monitor;
    private readonly PipCloseService _closeService;
    private readonly KeyboardHook? _hook;
    private readonly string? _hookError;
    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _trayMenu;
    private readonly ToolStripMenuItem _closeNowItem;
    private readonly ToolStripMenuItem _enabledItem;
    private readonly Icon _trayIcon;
    private readonly MainForm _form;
    private readonly EventWaitHandle _showEvent;
    private readonly uint _taskbarCreatedMessage;
    private RegisteredWaitHandle? _showWait;
    private DateTime _lastFailureNoticeUtc = DateTime.MinValue;
    private bool _firstHideBalloonShown;
    private bool _exiting;
    private bool _cleanedUp;

    internal TrayApplicationContext()
    {
        _settingsStore = new SettingsStore();
        var loadResult = _settingsStore.Load();
        _settings = loadResult.Settings;

        _showEvent = new EventWaitHandle(
            initialState: false,
            EventResetMode.AutoReset,
            AppIdentity.ShowSettingsEventName);
        _messageWindow = new MessageWindow();
        _messageWindow.MessageReceived += OnMessage;
        _taskbarCreatedMessage = NativeMethods.RegisterWindowMessageW("TaskbarCreated");

        _scanner = new PipScanner();
        _closeService = new PipCloseService(_scanner);
        _monitor = new PipMonitor(_scanner);
        _monitor.CountChanged += OnPipCountChanged;

        try
        {
            _hook = new KeyboardHook(
                _messageWindow.Handle,
                () => _settings.Enabled,
                () => _settings.Hotkey,
                () => _monitor.HasPip);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            _hook = null;
            _hookError = ex.Message;
        }

        _trayMenu = new ContextMenuStrip();
        var openItem = new ToolStripMenuItem("打开设置");
        openItem.Click += (_, _) => ShowSettings();
        _closeNowItem = new ToolStripMenuItem("立即关闭画中画") { Enabled = false };
        _closeNowItem.Click += (_, _) =>
        {
            if (_monitor.HasPip) _ = CloseTopmostAsync();
        };
        _enabledItem = new ToolStripMenuItem("启用快捷键");
        _enabledItem.Click += (_, _) => SetEnabled(!_settings.Enabled);
        var exitItem = new ToolStripMenuItem("退出");
        exitItem.Click += (_, _) => RequestExit();
        _trayMenu.Items.Add(openItem);
        _trayMenu.Items.Add(_closeNowItem);
        _trayMenu.Items.Add(new ToolStripSeparator());
        _trayMenu.Items.Add(_enabledItem);
        _trayMenu.Items.Add(new ToolStripSeparator());
        _trayMenu.Items.Add(exitItem);

        _trayIcon = AppIconLoader.LoadIcon(SystemInformation.SmallIconSize);
        _notifyIcon = new NotifyIcon
        {
            Icon = _trayIcon,
            Text = "ClosePip",
            ContextMenuStrip = _trayMenu,
            Visible = true,
        };
        _notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) ShowSettings();
        };

        _form = new MainForm(this);
        _form.SetPersistenceWarning(loadResult.Notice);
        _monitor.Start();
        UpdateTray();
        _form.Show();

        _showWait = ThreadPool.RegisterWaitForSingleObject(
            _showEvent,
            (_, timedOut) =>
            {
                if (!timedOut && !_exiting) _messageWindow.Post(AppMessages.ShowSettings);
            },
            state: null,
            Timeout.Infinite,
            executeOnlyOnce: false);

        if (_hookError is not null)
        {
            _form.BeginInvoke(new Action(ShowHookError));
        }
    }

    internal AppSettings Settings => _settings;

    internal bool HookAvailable => _hook is not null;

    internal int PipCount => _monitor.Count;

    internal void SetHotkey(Hotkey hotkey)
    {
        if (_settings.Hotkey == hotkey)
        {
            _form.SyncFromSettings(_settings);
            return;
        }

        _settings = _settings with { Hotkey = hotkey };
        ApplyAndPersist();
    }

    internal void SetEnabled(bool enabled)
    {
        if (_settings.Enabled == enabled)
        {
            _form.SyncFromSettings(_settings);
            return;
        }

        _settings = _settings with { Enabled = enabled };
        ApplyAndPersist();
    }

    internal void BeginHotkeyCapture() => _hook?.BeginCapture();

    internal void CancelHotkeyCapture() => _hook?.CancelCapture();

    internal void OnSettingsHidden()
    {
        if (_firstHideBalloonShown || _exiting) return;
        _firstHideBalloonShown = true;

        string message;
        if (_hook is null)
        {
            message = "全局快捷键当前不可用。右键托盘图标可重新打开设置或退出。";
        }
        else if (!_settings.Enabled)
        {
            message = "快捷键当前已停用。右键托盘图标可重新打开设置。";
        }
        else
        {
            message = $"按 {_settings.Hotkey.DisplayText} 可关闭画中画。右键托盘图标可退出。";
        }

        ShowBalloon("ClosePip 仍在托盘运行", message, ToolTipIcon.Info);
    }

    internal void OnFormClosedExternally()
    {
        if (!_exiting) RequestExit();
    }

    internal void RequestExit()
    {
        if (_exiting) return;
        _exiting = true;
        Cleanup();
        ExitThread();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) Cleanup();
        base.Dispose(disposing);
    }

    private void ApplyAndPersist()
    {
        var saveResult = _settingsStore.Save(_settings);
        _form.SyncFromSettings(_settings);
        if (saveResult.Success)
        {
            _form.SetPersistenceWarning(null);
        }
        else
        {
            _form.SetPersistenceWarning("设置无法保存：" + saveResult.Error);
            ShowBalloon(
                "设置未能保存",
                "新设置已在本会话生效，但无法写入设置文件。",
                ToolTipIcon.Warning);
        }

        UpdateTray();
    }

    private void OnPipCountChanged(int count)
    {
        if (_exiting) return;
        UpdateTray();
        _form.UpdateStatus();
    }

    private void OnMessage(int message)
    {
        if (_exiting) return;

        if (_taskbarCreatedMessage != 0 && (uint)message == _taskbarCreatedMessage)
        {
            RestoreTrayIcon();
            return;
        }

        switch (message)
        {
            case AppMessages.CloseRequested:
                _ = CloseTopmostAsync();
                break;
            case AppMessages.HotkeyCaptured:
                _form.HandleCaptureAttempt(_hook?.TakeCaptureAttempt());
                break;
            case AppMessages.ShowSettings:
                ShowSettings();
                break;
        }
    }

    private async Task CloseTopmostAsync()
    {
        if (_exiting) return;
        try
        {
            var result = await _closeService.CloseTopmostAsync();
            if (_exiting) return;

            _monitor.RefreshNow();
            if (result.Outcome == CloseOutcome.Failed)
            {
                var now = DateTime.UtcNow;
                if ((now - _lastFailureNoticeUtc).TotalSeconds >= 2)
                {
                    _lastFailureNoticeUtc = now;
                    ShowBalloon(
                        "无法关闭画中画",
                        result.Message ?? "浏览器没有响应关闭请求。",
                        ToolTipIcon.Warning);
                }
            }
        }
        catch (ObjectDisposedException)
        {
            // The application is shutting down.
        }
        catch (Exception ex)
        {
            if (!_exiting)
            {
                ShowBalloon("无法关闭画中画", ex.Message, ToolTipIcon.Warning);
            }
        }
    }

    private void ShowSettings()
    {
        if (_exiting) return;
        if (_form.WindowState == FormWindowState.Minimized)
        {
            _form.WindowState = FormWindowState.Normal;
        }

        if (!_form.Visible) _form.Show();
        _form.ShowInTaskbar = true;
        _form.Activate();
        _form.BringToFront();
    }

    private void UpdateTray()
    {
        if (_exiting) return;
        _enabledItem.Enabled = _hook is not null;
        _enabledItem.Checked = _settings.Enabled;
        _closeNowItem.Enabled = _monitor.HasPip;

        if (_hook is null)
        {
            _notifyIcon.Text = "ClosePip - 快捷键不可用";
        }
        else if (!_settings.Enabled)
        {
            _notifyIcon.Text = "ClosePip - 快捷键已停用";
        }
        else
        {
            _notifyIcon.Text = $"ClosePip - 快捷键: {_settings.Hotkey.DisplayText}";
        }
    }

    private void RestoreTrayIcon()
    {
        if (_exiting) return;
        try
        {
            _notifyIcon.Visible = false;
            _notifyIcon.Visible = true;
            UpdateTray();
        }
        catch
        {
            // Explorer may still be starting; TaskbarCreated will be sent again
            // if it restarts.
        }
    }

    private void ShowHookError()
    {
        if (_exiting) return;
        MessageBox.Show(
            _form,
            "无法安装全局键盘钩子，快捷键暂时不可用。\n\n" +
            _hookError +
            "\n\n仍可通过托盘菜单的“立即关闭画中画”手动关闭。",
            "ClosePip",
            MessageBoxButtons.OK,
            MessageBoxIcon.Warning);
    }

    private void ShowBalloon(string title, string message, ToolTipIcon icon)
    {
        if (_exiting) return;
        try
        {
            _notifyIcon.ShowBalloonTip(4000, title, message, icon);
        }
        catch
        {
            // Notifications are best-effort; the settings window shows the state too.
        }
    }

    private void Cleanup()
    {
        if (_cleanedUp) return;
        _cleanedUp = true;

        try
        {
            _showWait?.Unregister(null);
        }
        catch
        {
            // Ignore cleanup races.
        }

        _showWait = null;

        try
        {
            _hook?.Dispose();
        }
        catch
        {
            // Continue cleanup.
        }

        try
        {
            _monitor.Dispose();
        }
        catch
        {
            // Continue cleanup.
        }

        try
        {
            if (!_form.IsDisposed)
            {
                _form.PrepareForExit();
                _form.Close();
                _form.Dispose();
            }
        }
        catch
        {
            // Continue cleanup.
        }

        try
        {
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
        }
        catch
        {
            // Continue cleanup.
        }

        try
        {
            _trayMenu.Dispose();
            _trayIcon.Dispose();
        }
        catch
        {
            // Continue cleanup.
        }

        try
        {
            _showEvent.Dispose();
        }
        catch
        {
            // Continue cleanup.
        }

        try
        {
            _messageWindow.Dispose();
        }
        catch
        {
            // Continue cleanup.
        }

        try
        {
            _closeService.Dispose();
        }
        catch
        {
            // Continue cleanup.
        }

        _scanner.Dispose();
    }
}
