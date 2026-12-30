using System.Runtime.InteropServices;
using CodexUsageMonitor.Models;
using CodexUsageMonitor.Services;

namespace CodexUsageMonitor.UI;

internal sealed class CodexSwitchDialog : Form
{
    private readonly bool _zh;
    private readonly CancellationTokenSource _userCancelCts = new();
    private readonly Label _statusLabel;
    private readonly TextBox _urlTextBox;
    private readonly SettingsButton _copyLinkButton;
    private readonly SettingsButton _cancelButton;
    private readonly Icon _windowIcon;
    private string? _authUrl;
    private bool _completed;

    public CancellationToken UserCancellationToken => _userCancelCts.Token;

    public CodexSwitchDialog(AppSettings settings, CodexAccountConfig target, int slot, string? codexHome = null)
    {
        _zh = settings.Language is AppLanguage.ChineseSimplified or AppLanguage.ChineseTraditional;
        string displayName = target.DisplayName(slot);
        string homeDesc = string.IsNullOrWhiteSpace(codexHome) ? "~/.codex" : Path.GetFileName(codexHome.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        string targetHint = string.IsNullOrWhiteSpace(codexHome)
            ? (_zh ? "桌面共享目录 ~/.codex · 绑定后自动保存快照并重启桌面端" : "Shared desktop ~/.codex · saves snapshot & relaunches")
            : slot == 2
                ? (_zh ? $"独立目录 {homeDesc} · 不影响账号 1 与桌面端" : $"Isolated {homeDesc} · independent of Account 1 & Desktop")
                : (_zh ? $"独立目录 {homeDesc} · 不影响账号 2 与桌面端" : $"Isolated {homeDesc} · independent of Account 2 & Desktop");

        AppSettings resolved = AppearanceTheme.Resolve(settings);
        var colors = CompactBarPaletteCatalog.Get(resolved.CodexPalette, resolved.ThemeVariant);
        Color bg = HexColor.ParseOrDefault(colors.Background, Color.FromArgb(24, 26, 31));
        Color fg = HexColor.ParseOrDefault(colors.Foreground, Color.FromArgb(236, 239, 244));
        Color surface = SettingsPaint.Blend(bg, fg, 0.055f);
        Color editor = SettingsPaint.Blend(bg, fg, 0.09f);
        Color accent = HexColor.ParseOrDefault(colors.Accent, Color.FromArgb(56, 189, 248));
        Color mutedFg = SettingsPaint.Blend(bg, fg, 0.62f);

        _windowIcon = TrayIconFactory.LoadAppIcon(32);
        Icon = _windowIcon;
        Font = new Font(_zh ? "Microsoft YaHei UI" : "Segoe UI", 9.5f);
        Text = _zh ? $"登录 Codex 账号 {slot} · {displayName}（{homeDesc}）" : $"Sign in Codex Account {slot} · {displayName} ({homeDesc})";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = true;
        StartPosition = FormStartPosition.Manual;
        TopMost = false;
        BackColor = bg;
        ForeColor = fg;
        ClientSize = new Size(540, 268);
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

        var titleLabel = new Label
        {
            Text = _zh ? $"登录 Codex 账号 {slot}「{displayName}」" : $"Sign in Codex Account {slot} ({displayName})",
            Font = new Font(Font.FontFamily, 11.5f, FontStyle.Bold),
            ForeColor = fg,
            BackColor = surface,
            AutoSize = true,
            Location = new Point(16, 14)
        };
        var subtitleLabel = new Label
        {
            Text = $"{targetHint}  ·  " + (_zh ? "授权完成自动关闭" : "Closes automatically after login"),
            Font = new Font(Font.FontFamily, 8.75f),
            ForeColor = mutedFg,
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
            ForeColor = SettingsPaint.Blend(accent, fg, 0.25f),
            BackColor = surface,
            Location = new Point(16, 78),
            Size = new Size(card.Width - 32, 24),
            AutoEllipsis = true
        };
        _urlTextBox = new TextBox
        {
            ReadOnly = true,
            BackColor = editor,
            ForeColor = mutedFg,
            BorderStyle = BorderStyle.FixedSingle,
            Font = new Font(Font.FontFamily, 8.5f),
            Location = new Point(16, 108),
            Size = new Size(card.Width - 32, 23),
            Text = _zh ? "等待浏览器登录回调（若 CLI 输出链接将显示在此处）…" : "Waiting for browser login callback…"
        };
        _urlTextBox.Click += (_, _) =>
        {
            if (!string.IsNullOrWhiteSpace(_authUrl))
                _urlTextBox.SelectAll();
        };

        _copyLinkButton = new SettingsButton
        {
            Text = _zh ? "复制完整链接" : "Copy full URL",
            BackColor = editor,
            ForeColor = fg,
            Accent = accent,
            Enabled = false,
            Location = new Point(16, 140),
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
                    _statusLabel.Text = _zh ? "已复制完整登录链接到剪贴板。" : "Full sign-in URL copied to clipboard.";
                }
                catch { }
            }
        };

        card.Controls.AddRange([titleLabel, subtitleLabel, divider, _statusLabel, _urlTextBox, _copyLinkButton]);

        _cancelButton = new SettingsButton
        {
            Text = _zh ? "取消" : "Cancel",
            BackColor = editor,
            ForeColor = fg,
            Accent = accent,
            Location = new Point(ClientSize.Width - 102, ClientSize.Height - 48),
            Size = new Size(86, 34),
            DialogResult = DialogResult.Cancel
        };
        _cancelButton.Click += (_, _) =>
        {
            if (!_userCancelCts.IsCancellationRequested)
                _userCancelCts.Cancel();
            Close();
        };

        Controls.Add(_cancelButton);
        CancelButton = _cancelButton;

        HandleCreated += (_, _) => ApplyTitleBarTheme(bg, fg, CompactBarTheme.IsLight(resolved.ThemeVariant));
        FormClosing += (_, _) =>
        {
            if (!_completed && !_userCancelCts.IsCancellationRequested)
                _userCancelCts.Cancel();
        };
        Disposed += (_, _) =>
        {
            _userCancelCts.Dispose();
            _windowIcon.Dispose();
        };
    }

    public void SetStatus(string text) => RunOnUi(() =>
    {
        if (!IsDisposed)
            _statusLabel.Text = text;
    });

    public void SetAuthUrl(string url) => RunOnUi(() =>
    {
        if (IsDisposed) return;
        _authUrl = url;
        _urlTextBox.Text = url;
        _urlTextBox.ForeColor = ForeColor;
        _copyLinkButton.Enabled = true;
    });

    public void CompleteAndClose() => RunOnUi(() =>
    {
        _completed = true;
        if (!IsDisposed && Visible)
            Close();
    });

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
        if (!IsHandleCreated) { action(); return; }
        if (InvokeRequired) { try { BeginInvoke(action); } catch { } return; }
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
