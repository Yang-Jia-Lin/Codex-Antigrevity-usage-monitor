using System.Runtime.InteropServices;
using CodexUsageMonitor.Models;
using CodexUsageMonitor.Services;

namespace CodexUsageMonitor.UI;

internal sealed class AccountSwitchDialog : Form
{
    private readonly string _displayName;
    private readonly string _targetEmail;
    private readonly string _chromeProfileLabel;
    private readonly string _chromeProfileDir;
    private readonly bool _zh;
    private readonly Color _accent;
    private readonly Color _mutedFg;
    private readonly CancellationTokenSource _userCancelCts = new();
    private readonly object _tcsLock = new();
    private TaskCompletionSource<string?>? _pendingCodeTcs;
    private string? _authUrl;
    private bool _completed;

    private readonly Label _titleLabel;
    private readonly Label _subtitleLabel;
    private readonly Label _statusLabel;
    private readonly TextBox _urlTextBox;
    private readonly SettingsButton _reopenButton;
    private readonly SettingsButton _copyLinkButton;
    private readonly Label _codePromptLabel;
    private readonly TextBox _codeTextBox;
    private readonly SettingsButton _submitButton;
    private readonly SettingsButton _cancelButton;
    private readonly Icon _windowIcon;

    public CancellationToken UserCancellationToken => _userCancelCts.Token;

    public AccountSwitchDialog(
        AppSettings settings,
        AntigravityAccountConfig target,
        int slot,
        string chromeProfileFriendlyLabel)
    {
        _zh = settings.Language is AppLanguage.ChineseSimplified or AppLanguage.ChineseTraditional;
        _displayName = target.DisplayName(slot);
        _targetEmail = string.IsNullOrWhiteSpace(target.Email) ? (_zh ? "未填写邮箱" : "No email set") : target.Email.Trim();
        _chromeProfileDir = target.ChromeProfileDir;
        _chromeProfileLabel = string.IsNullOrWhiteSpace(chromeProfileFriendlyLabel)
            ? (_zh ? "默认浏览器" : "Default browser")
            : chromeProfileFriendlyLabel;

        AppSettings resolved = AppearanceTheme.Resolve(settings);
        var colors = CompactBarPaletteCatalog.Get(resolved.CodexPalette, resolved.ThemeVariant);
        Color bg = HexColor.ParseOrDefault(colors.Background, Color.FromArgb(24, 26, 31));
        Color fg = HexColor.ParseOrDefault(colors.Foreground, Color.FromArgb(236, 239, 244));
        Color surface = SettingsPaint.Blend(bg, fg, 0.055f);
        Color editor = SettingsPaint.Blend(bg, fg, 0.09f);
        _accent = HexColor.ParseOrDefault(colors.Accent, Color.FromArgb(56, 189, 248));
        _mutedFg = SettingsPaint.Blend(bg, fg, 0.62f);

        _windowIcon = TrayIconFactory.LoadAppIcon(32);
        Icon = _windowIcon;
        Font = new Font(_zh ? "Microsoft YaHei UI" : "Segoe UI", 9.5f);
        Text = _zh ? $"切换 Antigravity 账号 · {_displayName}" : $"Switch Antigravity Account · {_displayName}";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = true;
        StartPosition = FormStartPosition.Manual;
        TopMost = false;
        BackColor = bg;
        ForeColor = fg;
        ClientSize = new Size(560, 330);
        PlaceBottomRight();

        var card = new Panel
        {
            BackColor = surface,
            Location = new Point(16, 14),
            Size = new Size(ClientSize.Width - 32, ClientSize.Height - 78)
        };
        card.Paint += (_, e) =>
        {
            using var pen = new Pen(SettingsPaint.Blend(bg, fg, 0.14f));
            e.Graphics.DrawRectangle(pen, 0, 0, card.Width - 1, card.Height - 1);
        };
        Controls.Add(card);

        _titleLabel = new Label
        {
            Text = _zh ? $"切换到「{_displayName}」" : $"Switch to {_displayName}",
            Font = new Font(Font.FontFamily, 11.5f, FontStyle.Bold),
            ForeColor = fg,
            BackColor = surface,
            AutoSize = true,
            Location = new Point(16, 14)
        };
        _subtitleLabel = new Label
        {
            Text = $"{_targetEmail}  ·  Chrome: {_chromeProfileLabel}",
            Font = new Font(Font.FontFamily, 8.75f),
            ForeColor = _mutedFg,
            BackColor = surface,
            Location = new Point(16, 42),
            Size = new Size(card.Width - 32, 20),
            AutoEllipsis = true
        };

        var divider = new Panel
        {
            BackColor = SettingsPaint.Blend(bg, fg, 0.12f),
            Location = new Point(16, 68),
            Size = new Size(card.Width - 32, 1)
        };

        _statusLabel = new Label
        {
            Text = _zh ? "正在准备切换…" : "Preparing account switch…",
            ForeColor = SettingsPaint.Blend(_accent, fg, 0.25f),
            BackColor = surface,
            Location = new Point(16, 78),
            Size = new Size(card.Width - 32, 22),
            AutoEllipsis = true
        };

        _urlTextBox = new TextBox
        {
            ReadOnly = true,
            BackColor = editor,
            ForeColor = _mutedFg,
            BorderStyle = BorderStyle.FixedSingle,
            Font = new Font(Font.FontFamily, 8.5f),
            Location = new Point(16, 106),
            Size = new Size(card.Width - 32, 23),
            Text = _zh ? "等待生成登录链接…" : "Waiting for sign-in URL…"
        };
        _urlTextBox.Click += (_, _) =>
        {
            if (!string.IsNullOrWhiteSpace(_authUrl))
                _urlTextBox.SelectAll();
        };

        _reopenButton = new SettingsButton
        {
            Text = _zh ? "重新打开 Chrome" : "Reopen Chrome",
            BackColor = editor,
            ForeColor = fg,
            Accent = _accent,
            Enabled = false,
            Location = new Point(16, 138),
            Size = new Size(164, 32),
            Padding = new Padding(8, 2, 8, 2)
        };
        _reopenButton.Click += (_, _) =>
        {
            if (!string.IsNullOrWhiteSpace(_authUrl))
                ChromeProfileDetector.OpenUrlInProfile(_authUrl, _chromeProfileDir);
        };

        _copyLinkButton = new SettingsButton
        {
            Text = _zh ? "复制完整链接" : "Copy full URL",
            BackColor = editor,
            ForeColor = fg,
            Accent = _accent,
            Enabled = false,
            Location = new Point(190, 138),
            Size = new Size(138, 32),
            Padding = new Padding(8, 2, 8, 2)
        };
        _copyLinkButton.Click += (_, _) =>
        {
            if (!string.IsNullOrWhiteSpace(_authUrl))
            {
                try
                {
                    Clipboard.SetText(_authUrl);
                    _statusLabel.Text = _zh ? "已复制完整登录链接到剪贴板（可粘贴到任意浏览器打开）。" : "Full sign-in URL copied to clipboard.";
                }
                catch { }
            }
        };

        _codePromptLabel = new Label
        {
            Text = _zh ? "若浏览器显示授权码，请粘贴到下方：" : "Paste authorization code from browser:",
            ForeColor = _mutedFg,
            BackColor = surface,
            Font = new Font(Font.FontFamily, 8.75f),
            Location = new Point(16, 182),
            AutoSize = true
        };

        _codeTextBox = new TextBox
        {
            BackColor = editor,
            ForeColor = fg,
            BorderStyle = BorderStyle.FixedSingle,
            Location = new Point(16, 206),
            Size = new Size(card.Width - 32, 26),
            Enabled = true
        };

        card.Controls.AddRange([_titleLabel, _subtitleLabel, divider, _statusLabel, _urlTextBox, _reopenButton, _copyLinkButton, _codePromptLabel, _codeTextBox]);

        _cancelButton = new SettingsButton
        {
            Text = _zh ? "取消" : "Cancel",
            BackColor = editor,
            ForeColor = fg,
            Accent = _accent,
            Location = new Point(ClientSize.Width - 102, ClientSize.Height - 48),
            Size = new Size(86, 34),
            DialogResult = DialogResult.Cancel
        };
        _cancelButton.Click += (_, _) => CancelSwitch();

        _submitButton = new SettingsButton
        {
            Text = _zh ? "提交授权码" : "Submit Code",
            BackColor = _accent,
            ForeColor = (0.299 * _accent.R + 0.587 * _accent.G + 0.114 * _accent.B) >= 150 ? Color.FromArgb(18, 22, 28) : Color.White,
            Accent = fg,
            Location = new Point(ClientSize.Width - 230, ClientSize.Height - 48),
            Size = new Size(118, 34)
        };
        _submitButton.Click += (_, _) => SubmitCode();

        Controls.Add(_submitButton);
        Controls.Add(_cancelButton);
        AcceptButton = _submitButton;
        CancelButton = _cancelButton;

        HandleCreated += (_, _) => ApplyTitleBarTheme(bg, fg, CompactBarTheme.IsLight(resolved.ThemeVariant));
        FormClosing += (_, _) =>
        {
            if (!_completed && !_userCancelCts.IsCancellationRequested)
            {
                _userCancelCts.Cancel();
                lock (_tcsLock)
                {
                    _pendingCodeTcs?.TrySetCanceled();
                    _pendingCodeTcs = null;
                }
            }
        };
        Disposed += (_, _) =>
        {
            _userCancelCts.Dispose();
            _windowIcon.Dispose();
        };
    }

    public void SetStatus(string text)
    {
        RunOnUi(() =>
        {
            if (!IsDisposed)
                _statusLabel.Text = text;
        });
    }

    public void SetAuthUrl(string url, string chromeProfileDir)
    {
        RunOnUi(() =>
        {
            if (IsDisposed) return;
            _authUrl = url;
            _urlTextBox.Text = url;
            _urlTextBox.ForeColor = ForeColor;
            _reopenButton.Enabled = true;
            _copyLinkButton.Enabled = true;
            _codeTextBox.Focus();
        });
    }

    public Task<string?> WaitForSubmittedCodeAsync(CancellationToken cancellationToken)
    {
        var tcs = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_tcsLock)
        {
            if (_completed || _userCancelCts.IsCancellationRequested || cancellationToken.IsCancellationRequested)
            {
                tcs.TrySetCanceled();
                return tcs.Task;
            }
            _pendingCodeTcs?.TrySetCanceled();
            _pendingCodeTcs = tcs;
        }

        CancellationTokenRegistration reg = cancellationToken.Register(() =>
        {
            lock (_tcsLock)
            {
                if (ReferenceEquals(_pendingCodeTcs, tcs))
                    _pendingCodeTcs = null;
            }
            tcs.TrySetCanceled(cancellationToken);
        });
        tcs.Task.ContinueWith(_ => reg.Dispose(), TaskScheduler.Default);
        return tcs.Task;
    }

    public void CompleteAndClose()
    {
        RunOnUi(() =>
        {
            _completed = true;
            lock (_tcsLock)
            {
                _pendingCodeTcs?.TrySetResult(null);
                _pendingCodeTcs = null;
            }
            if (!IsDisposed && Visible)
                Close();
        });
    }

    private void SubmitCode()
    {
        string code = _codeTextBox.Text.Trim();
        if (code.Length == 0)
        {
            _statusLabel.Text = _zh ? "请先粘贴浏览器中显示的授权码。" : "Please paste the authorization code first.";
            _codeTextBox.Focus();
            return;
        }

        _codeTextBox.Clear();
        TaskCompletionSource<string?>? tcs;
        lock (_tcsLock)
        {
            tcs = _pendingCodeTcs;
            _pendingCodeTcs = null;
        }
        tcs?.TrySetResult(code);
    }

    private void CancelSwitch()
    {
        if (!_userCancelCts.IsCancellationRequested)
            _userCancelCts.Cancel();
        lock (_tcsLock)
        {
            _pendingCodeTcs?.TrySetCanceled();
            _pendingCodeTcs = null;
        }
        Close();
    }

    private void PlaceBottomRight()
    {
        Rectangle area = Screen.FromPoint(Cursor.Position).WorkingArea;
        Location = new Point(
            Math.Max(area.Left + 16, area.Right - Width - 24),
            Math.Max(area.Top + 16, area.Bottom - Height - 24));
    }

    private void RunOnUi(Action action)
    {
        if (IsDisposed) return;
        if (!IsHandleCreated)
        {
            action();
            return;
        }
        if (InvokeRequired)
        {
            try { BeginInvoke(action); } catch { }
            return;
        }
        action();
    }

    private void ApplyTitleBarTheme(Color background, Color foreground, bool isLight)
    {
        try
        {
            int dark = isLight ? 0 : 1;
            int caption = ColorTranslator.ToWin32(background);
            int text = ColorTranslator.ToWin32(foreground);
            DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
            DwmSetWindowAttribute(Handle, 35, ref caption, sizeof(int));
            DwmSetWindowAttribute(Handle, 36, ref text, sizeof(int));
        }
        catch { }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
}
