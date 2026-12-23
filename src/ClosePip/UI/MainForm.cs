using System.Drawing.Drawing2D;
using ClosePip.Core;

namespace ClosePip.UI;

/// <summary>The single settings window. Closing it hides it to the tray.</summary>
internal sealed class MainForm : Form
{
    private const string DefaultHint =
        "画中画存在时，按此快捷键关闭最上层画中画；否则按键照常传递。";

    private const string RecordingHint =
        "请按下新的快捷键（可带 Ctrl / Alt / Shift / Win）。按 Esc 会设为 Esc；点击“取消录制”退出。";

    private static readonly Color TextColor = Color.FromArgb(15, 23, 42);
    private static readonly Color MutedColor = Color.FromArgb(100, 116, 139);
    private static readonly Color HintColor = Color.FromArgb(100, 116, 139);
    private static readonly Color AccentColor = Color.FromArgb(37, 99, 235);
    private static readonly Color ErrorColor = Color.FromArgb(220, 38, 38);
    private static readonly Color SuccessColor = Color.FromArgb(21, 128, 61);
    private static readonly Color WarningColor = Color.FromArgb(180, 83, 9);
    private static readonly Color CardBackColor = Color.FromArgb(248, 250, 252);
    private static readonly Color CardBorderColor = Color.FromArgb(226, 232, 240);
    private static readonly Color DisabledButtonColor = Color.FromArgb(203, 213, 225);

    private readonly TrayApplicationContext _context;
    private readonly Icon _formIcon;
    private readonly Bitmap _headerBitmap;
    private readonly Label _hotkeyLabel;
    private readonly Label _hintLabel;
    private readonly Button _recordButton;
    private readonly CheckBox _enabledCheck;
    private readonly Label _statusLabel;
    private readonly Label _noticeLabel;
    private readonly LinkLabel _restoreLink;
    private readonly LinkLabel _exitLink;

    private bool _syncing;
    private bool _recording;
    private bool _allowClose;
    private bool _disposed;

    internal MainForm(TrayApplicationContext context)
    {
        _context = context;
        _formIcon = AppIconLoader.LoadIcon();
        _headerBitmap = AppIconLoader.LoadBitmap(56);

        Text = "ClosePip - 画中画快捷键";
        Icon = _formIcon;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96F, 96F);
        ClientSize = new Size(560, 500);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        MinimizeBox = true;
        ShowInTaskbar = true;
        ShowIcon = true;
        BackColor = Color.White;
        Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
        DoubleBuffered = true;
        KeyPreview = false;

        var header = BuildHeader();
        var body = BuildBody(out _hotkeyLabel, out _hintLabel, out _recordButton, out _enabledCheck,
            out _statusLabel, out _noticeLabel, out _restoreLink, out _exitLink);

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Margin = Padding.Empty,
            Padding = Padding.Empty,
            BackColor = Color.White,
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 96F));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        root.Controls.Add(header, 0, 0);
        root.Controls.Add(body, 0, 1);
        Controls.Add(root);

        _recordButton.Click += (_, _) => ToggleRecording();
        _enabledCheck.CheckedChanged += (_, _) =>
        {
            if (!_syncing) _context.SetEnabled(_enabledCheck.Checked);
        };
        _restoreLink.LinkClicked += (_, _) =>
        {
            CancelRecording();
            _context.SetHotkey(Hotkey.Default);
        };
        _exitLink.LinkClicked += (_, _) =>
        {
            CancelRecording();
            _context.RequestExit();
        };

        SyncFromSettings(_context.Settings);
    }

    internal void SyncFromSettings(AppSettings settings)
    {
        _syncing = true;
        try
        {
            _enabledCheck.Enabled = _context.HookAvailable;
            _enabledCheck.Checked = settings.Enabled;
            if (!_recording)
            {
                _hotkeyLabel.Text = settings.Hotkey.DisplayText;
                _hotkeyLabel.ForeColor = TextColor;
                _recordButton.Text = "录制快捷键";
                _hintLabel.Text = DefaultHint;
                _hintLabel.ForeColor = HintColor;
            }
        }
        finally
        {
            _syncing = false;
        }

        UpdateRecordButtonAppearance();
        UpdateStatus();
    }

    internal void UpdateStatus()
    {
        if (!_context.HookAvailable)
        {
            _statusLabel.Text = "● 全局快捷键不可用";
            _statusLabel.ForeColor = ErrorColor;
            return;
        }

        if (!_context.Settings.Enabled)
        {
            _statusLabel.Text = "● 快捷键已停用";
            _statusLabel.ForeColor = WarningColor;
            return;
        }

        var count = _context.PipCount;
        if (count > 0)
        {
            _statusLabel.Text = $"● 检测到 {count} 个画中画";
            _statusLabel.ForeColor = SuccessColor;
        }
        else
        {
            _statusLabel.Text = "● 未检测到画中画";
            _statusLabel.ForeColor = MutedColor;
        }
    }

    internal void SetPersistenceWarning(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            _noticeLabel.Visible = false;
            _noticeLabel.Text = string.Empty;
        }
        else
        {
            _noticeLabel.Text = message;
            _noticeLabel.Visible = true;
        }
    }

    internal void HandleCaptureAttempt(CaptureAttempt? attempt)
    {
        if (!_recording || attempt is null) return;
        _recording = false;

        if (attempt.Hotkey is { } hotkey)
        {
            _context.SetHotkey(hotkey);
            return;
        }

        _hotkeyLabel.Text = _context.Settings.Hotkey.DisplayText;
        _hotkeyLabel.ForeColor = TextColor;
        _recordButton.Text = "录制快捷键";
        _hintLabel.Text = attempt.Error ?? "这个快捷键不可用，请换一个。";
        _hintLabel.ForeColor = ErrorColor;
        UpdateRecordButtonAppearance();
        UpdateStatus();
    }

    internal void PrepareForExit()
    {
        _allowClose = true;
        CancelRecording();
    }

    protected override void OnDeactivate(EventArgs e)
    {
        if (_recording) CancelRecording();
        base.OnDeactivate(e);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // A real title-bar click arrives as UserClosing. A WM_CLOSE sent by
        // automation or the shell can arrive as None; both mean "hide to tray",
        // never "exit". Only the explicit exit path sets _allowClose, and OS
        // shutdown / Task Manager closing are allowed through.
        if (!_allowClose && e.CloseReason is CloseReason.UserClosing or CloseReason.None)
        {
            e.Cancel = true;
            CancelRecording();
            Hide();
            _context.OnSettingsHidden();
            return;
        }

        CancelRecording();
        base.OnFormClosing(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        base.OnFormClosed(e);
        if (!_allowClose) _context.OnFormClosedExternally();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposed)
        {
            _disposed = true;
        }

        base.Dispose(disposing);

        if (disposing)
        {
            _formIcon.Dispose();
            _headerBitmap.Dispose();
        }
    }

    private void ToggleRecording()
    {
        if (_recording)
        {
            CancelRecording();
            return;
        }

        if (!_context.HookAvailable) return;

        _recording = true;
        _context.BeginHotkeyCapture();
        _hotkeyLabel.Text = "等待按键…";
        _hotkeyLabel.ForeColor = AccentColor;
        _recordButton.Text = "取消录制";
        _hintLabel.Text = RecordingHint;
        _hintLabel.ForeColor = AccentColor;
        UpdateRecordButtonAppearance();
    }

    private void CancelRecording()
    {
        if (!_recording) return;
        _recording = false;
        _context.CancelHotkeyCapture();
        _hotkeyLabel.Text = _context.Settings.Hotkey.DisplayText;
        _hotkeyLabel.ForeColor = TextColor;
        _recordButton.Text = "录制快捷键";
        _hintLabel.Text = DefaultHint;
        _hintLabel.ForeColor = HintColor;
        UpdateRecordButtonAppearance();
        UpdateStatus();
    }

    private void UpdateRecordButtonAppearance()
    {
        _recordButton.Enabled = _context.HookAvailable;
        if (!_context.HookAvailable)
        {
            _recordButton.BackColor = DisabledButtonColor;
            _recordButton.ForeColor = Color.White;
            _recordButton.FlatAppearance.MouseOverBackColor = DisabledButtonColor;
            _recordButton.FlatAppearance.MouseDownBackColor = DisabledButtonColor;
            return;
        }

        var color = _recording ? Color.FromArgb(220, 38, 38) : AccentColor;
        var hover = _recording ? Color.FromArgb(185, 28, 28) : Color.FromArgb(29, 78, 216);
        var pressed = _recording ? Color.FromArgb(153, 27, 27) : Color.FromArgb(30, 58, 138);
        _recordButton.BackColor = color;
        _recordButton.ForeColor = Color.White;
        _recordButton.FlatAppearance.MouseOverBackColor = hover;
        _recordButton.FlatAppearance.MouseDownBackColor = pressed;
    }

    private Control BuildHeader()
    {
        var header = new HeaderPanel
        {
            Dock = DockStyle.Fill,
            Margin = Padding.Empty,
        };

        var icon = new PictureBox
        {
            Image = _headerBitmap,
            SizeMode = PictureBoxSizeMode.Zoom,
            Size = new Size(56, 56),
            Location = new Point(26, 20),
            BackColor = Color.Transparent,
        };
        var title = new Label
        {
            Text = "ClosePip",
            AutoSize = true,
            Font = new Font("Microsoft YaHei UI", 18F, FontStyle.Bold, GraphicsUnit.Point),
            ForeColor = Color.White,
            BackColor = Color.Transparent,
            Location = new Point(94, 19),
        };
        var subtitle = new Label
        {
            Text = "全局关闭浏览器画中画",
            AutoSize = true,
            Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Regular, GraphicsUnit.Point),
            ForeColor = Color.FromArgb(219, 234, 254),
            BackColor = Color.Transparent,
            Location = new Point(96, 59),
        };

        header.Controls.Add(icon);
        header.Controls.Add(title);
        header.Controls.Add(subtitle);
        return header;
    }

    private Control BuildBody(
        out Label hotkeyLabel,
        out Label hintLabel,
        out Button recordButton,
        out CheckBox enabledCheck,
        out Label statusLabel,
        out Label noticeLabel,
        out LinkLabel restoreLink,
        out LinkLabel exitLink)
    {
        var body = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 8,
            Padding = new Padding(28, 18, 28, 14),
            Margin = Padding.Empty,
            BackColor = Color.White,
        };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        for (var row = 0; row < 8; row++)
        {
            body.RowStyles.Add(row == 5
                ? new RowStyle(SizeType.Percent, 100F)
                : new RowStyle(SizeType.AutoSize));
        }

        var sectionLabel = new Label
        {
            Text = "全局快捷键",
            AutoSize = true,
            Font = new Font("Microsoft YaHei UI", 10.5F, FontStyle.Bold, GraphicsUnit.Point),
            ForeColor = TextColor,
            Margin = new Padding(0, 0, 0, 8),
        };
        body.Controls.Add(sectionLabel, 0, 0);

        var card = new RoundedPanel
        {
            Dock = DockStyle.Fill,
            // Set the eventual width before adding right/bottom anchored
            // children; otherwise their anchor margins are computed against
            // the panel's default 200px width and they end up off-window.
            Size = new Size(504, 124),
            BackColor = CardBackColor,
            BorderColor = CardBorderColor,
            CornerRadius = 14,
            Margin = new Padding(0, 0, 0, 14),
        };

        var caption = new Label
        {
            Text = "当前快捷键",
            AutoSize = true,
            Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular, GraphicsUnit.Point),
            ForeColor = MutedColor,
            BackColor = Color.Transparent,
            Location = new Point(21, 14),
        };
        hotkeyLabel = new Label
        {
            Text = Hotkey.Default.DisplayText,
            AutoSize = false,
            Size = new Size(314, 40),
            Location = new Point(19, 32),
            Font = new Font("Microsoft YaHei UI", 18F, FontStyle.Bold, GraphicsUnit.Point),
            ForeColor = TextColor,
            BackColor = Color.Transparent,
            AutoEllipsis = true,
            TextAlign = ContentAlignment.MiddleLeft,
            UseMnemonic = false,
        };
        recordButton = new Button
        {
            Text = "录制快捷键",
            Size = new Size(128, 38),
            Location = new Point(356, 20),
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
            FlatStyle = FlatStyle.Flat,
            BackColor = AccentColor,
            ForeColor = Color.White,
            Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Bold, GraphicsUnit.Point),
            Cursor = Cursors.Hand,
            TabIndex = 0,
            UseVisualStyleBackColor = false,
        };
        recordButton.FlatAppearance.BorderSize = 0;
        recordButton.FlatAppearance.MouseOverBackColor = Color.FromArgb(29, 78, 216);
        recordButton.FlatAppearance.MouseDownBackColor = Color.FromArgb(30, 58, 138);
        hintLabel = new Label
        {
            Text = DefaultHint,
            AutoSize = false,
            Size = new Size(462, 38),
            Location = new Point(21, 78),
            Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom,
            Font = new Font("Microsoft YaHei UI", 8.8F, FontStyle.Regular, GraphicsUnit.Point),
            ForeColor = HintColor,
            BackColor = Color.Transparent,
            UseMnemonic = false,
        };
        card.Controls.Add(caption);
        card.Controls.Add(hotkeyLabel);
        card.Controls.Add(recordButton);
        card.Controls.Add(hintLabel);
        body.Controls.Add(card, 0, 1);

        enabledCheck = new CheckBox
        {
            Text = "启用全局快捷键",
            AutoSize = true,
            Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Regular, GraphicsUnit.Point),
            ForeColor = TextColor,
            BackColor = Color.White,
            Margin = new Padding(1, 0, 0, 10),
            TabIndex = 1,
            UseVisualStyleBackColor = false,
        };
        body.Controls.Add(enabledCheck, 0, 2);

        statusLabel = new Label
        {
            Text = "● 未检测到画中画",
            AutoSize = true,
            Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Regular, GraphicsUnit.Point),
            ForeColor = MutedColor,
            Margin = new Padding(1, 0, 0, 6),
            UseMnemonic = false,
        };
        body.Controls.Add(statusLabel, 0, 3);

        noticeLabel = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(504, 0),
            Font = new Font("Microsoft YaHei UI", 8.8F, FontStyle.Regular, GraphicsUnit.Point),
            ForeColor = WarningColor,
            BackColor = Color.White,
            Margin = new Padding(1, 0, 0, 6),
            Visible = false,
            UseMnemonic = false,
        };
        body.Controls.Add(noticeLabel, 0, 4);

        var spacer = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty, BackColor = Color.White };
        body.Controls.Add(spacer, 0, 5);

        var links = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0, 0, 0, 8),
            BackColor = Color.White,
        };
        links.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
        links.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
        links.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        restoreLink = new LinkLabel
        {
            Text = "恢复默认快捷键",
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Font = new Font("Microsoft YaHei UI", 8.8F, FontStyle.Regular, GraphicsUnit.Point),
            LinkColor = AccentColor,
            ActiveLinkColor = Color.FromArgb(29, 78, 216),
            VisitedLinkColor = AccentColor,
            LinkBehavior = LinkBehavior.HoverUnderline,
            Margin = Padding.Empty,
            TabIndex = 2,
        };
        exitLink = new LinkLabel
        {
            Text = "退出程序",
            AutoSize = true,
            Anchor = AnchorStyles.Right,
            Font = new Font("Microsoft YaHei UI", 8.8F, FontStyle.Regular, GraphicsUnit.Point),
            LinkColor = AccentColor,
            ActiveLinkColor = Color.FromArgb(29, 78, 216),
            VisitedLinkColor = AccentColor,
            LinkBehavior = LinkBehavior.HoverUnderline,
            Margin = Padding.Empty,
            TabIndex = 3,
        };
        links.Controls.Add(restoreLink, 0, 0);
        links.Controls.Add(exitLink, 1, 0);
        body.Controls.Add(links, 0, 6);

        var footer = new Label
        {
            Text = "关闭窗口后仍在托盘运行；快捷键仅在检测到画中画时生效。",
            AutoSize = true,
            MaximumSize = new Size(504, 0),
            Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular, GraphicsUnit.Point),
            ForeColor = MutedColor,
            Margin = Padding.Empty,
            UseMnemonic = false,
        };
        body.Controls.Add(footer, 0, 7);
        return body;
    }

    private sealed class HeaderPanel : Panel
    {
        internal HeaderPanel()
        {
            SetStyle(
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw |
                ControlStyles.UserPaint,
                true);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            if (ClientSize.Width <= 0 || ClientSize.Height <= 0) return;
            using var brush = new LinearGradientBrush(
                ClientRectangle,
                Color.FromArgb(30, 58, 138),
                Color.FromArgb(37, 99, 235),
                LinearGradientMode.Horizontal);
            e.Graphics.FillRectangle(brush, ClientRectangle);
        }
    }

    private sealed class RoundedPanel : Panel
    {
        internal Color BorderColor = CardBorderColor;
        internal int CornerRadius = 14;

        internal RoundedPanel()
        {
            SetStyle(
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw |
                ControlStyles.UserPaint,
                true);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            if (ClientSize.Width <= 0 || ClientSize.Height <= 0) return;
            e.Graphics.Clear(Parent?.BackColor ?? BackColor);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var path = CreateRoundedPath(new Rectangle(0, 0, Width - 1, Height - 1), CornerRadius);
            using var brush = new SolidBrush(BackColor);
            e.Graphics.FillPath(brush, path);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (ClientSize.Width <= 0 || ClientSize.Height <= 0) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var path = CreateRoundedPath(new Rectangle(0, 0, Width - 1, Height - 1), CornerRadius);
            using var pen = new Pen(BorderColor, 1F);
            e.Graphics.DrawPath(pen, path);
        }

        private static GraphicsPath CreateRoundedPath(Rectangle bounds, int radius)
        {
            var path = new GraphicsPath();
            var diameter = Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height));
            if (diameter <= 0)
            {
                path.AddRectangle(bounds);
                return path;
            }

            var arc = new Rectangle(bounds.Location, new Size(diameter, diameter));
            path.AddArc(arc, 180, 90);
            arc.X = bounds.Right - diameter;
            path.AddArc(arc, 270, 90);
            arc.Y = bounds.Bottom - diameter;
            path.AddArc(arc, 0, 90);
            arc.X = bounds.Left;
            path.AddArc(arc, 90, 90);
            path.CloseFigure();
            return path;
        }
    }
}
