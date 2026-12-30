using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using CodexUsageMonitor.Models;
using CodexUsageMonitor.Services;

namespace CodexUsageMonitor.UI;

public sealed class CompactBarForm : Form
{
    private readonly ToolStripMenuItem _refreshMenu = new();
    private readonly ToolStripMenuItem _switchCodexMenu = new();
    private readonly ToolStripMenuItem _switchCodex1Item = new();
    private readonly ToolStripMenuItem _switchCodex2Item = new();
    private readonly ToolStripMenuItem _switchAccountMenu = new();
    private readonly ToolStripMenuItem _switchAccount1Item = new();
    private readonly ToolStripMenuItem _switchAccount2Item = new();
    private readonly ToolStripMenuItem _toggleResetTimeMenu = new();
    private readonly ToolStripMenuItem _settingsMenu = new();
    private readonly ToolStripMenuItem _hideMenu = new();
    private readonly ContextMenuStrip _contextMenu = new();
    private readonly ThemedMenuRenderer _menuRenderer = new();
    private readonly ToolTip _quotaToolTip = new() { ShowAlways = true };
    private readonly ProviderHoverPopup _hoverPopup = new();
    private readonly System.Windows.Forms.Timer _activityPulseTimer = new() { Interval = 650 };
    private readonly System.Windows.Forms.Timer _topMostTimer = new() { Interval = 500 };
    private string _visibleQuotaTooltip = "";
    private CompactBarRenderer.ProviderKind? _hoveredProvider;
    private List<CompactBarRenderer.ProviderColumnBounds> _providerColumns = [];
    private int _visiblePanelLeft;
    private int _visiblePanelRight;
    private AppSettings _settings = new();
    private AppSettings? _resolvedSettingsSource;
    private AppSettings? _resolvedSettings;
    private ThemeVariant? _resolvedSystemVariant;
    private Bitmap? _renderBitmap;
    private uint _renderBitmapDpi;
    private UsageSnapshot _snapshot = UsageSnapshot.Waiting;
    private SystemUsageSnapshot _systemUsage = SystemUsageSnapshot.Empty;
    private ProviderActivityStates _activityStates = ProviderActivityStates.Unknown;
    private bool _activityPulseBright = true;
    private bool _dragging;
    private bool _renderingSuspended;
    private Point _dragCursorStart;
    private Point _dragWindowStart;
    private float _renderScale = 1f;
    private LowLevelMouseProc? _outsideClickProc;
    private IntPtr _outsideClickHook;
    private int _menuOpenVersion;

    public event EventHandler? SettingsRequested;
    public event EventHandler? RefreshRequested;
    public event Action<int>? SwitchCodexAccountRequested;
    public event Action<int>? SwitchAntigravityAccountRequested;
    public event EventHandler? ResetTimeToggleRequested;
    public event EventHandler? PositionChanged;
    public event EventHandler? HideRequested;
    public Point StoredPosition => new(_settings.WindowPositionX, _settings.WindowPositionY);

    public CompactBarForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;

        _refreshMenu.Click += (_, _) => RefreshRequested?.Invoke(this, EventArgs.Empty);
        _switchCodex1Item.Click += (_, _) => SwitchCodexAccountRequested?.Invoke(1);
        _switchCodex2Item.Click += (_, _) => SwitchCodexAccountRequested?.Invoke(2);
        _switchAccount1Item.Click += (_, _) => SwitchAntigravityAccountRequested?.Invoke(1);
        _switchAccount2Item.Click += (_, _) => SwitchAntigravityAccountRequested?.Invoke(2);
        _toggleResetTimeMenu.Click += (_, _) => ResetTimeToggleRequested?.Invoke(this, EventArgs.Empty);
        _settingsMenu.Click += (_, _) => SettingsRequested?.Invoke(this, EventArgs.Empty);
        _hideMenu.Click += (_, _) => HideRequested?.Invoke(this, EventArgs.Empty);

        var menuFont = new Font("Microsoft YaHei UI", 10f, FontStyle.Regular, GraphicsUnit.Point);
        _contextMenu.Font = menuFont;
        _contextMenu.Padding = new Padding(4, 5, 4, 5);
        _contextMenu.ShowImageMargin = true;
        _contextMenu.Renderer = _menuRenderer;
        foreach (ToolStripMenuItem item in new[] { _refreshMenu, _switchCodexMenu, _switchCodex1Item, _switchCodex2Item, _switchAccountMenu, _switchAccount1Item, _switchAccount2Item, _toggleResetTimeMenu, _settingsMenu, _hideMenu })
        {
            item.Font = menuFont;
            item.Padding = new Padding(4, 6, 18, 6);
            item.AutoSize = true;
        }
        _switchCodexMenu.DropDownItems.AddRange([_switchCodex1Item, _switchCodex2Item]);
        if (_switchCodexMenu.DropDown is ToolStripDropDownMenu codexDropDown)
        {
            codexDropDown.Renderer = _menuRenderer;
            codexDropDown.Padding = new Padding(4, 5, 4, 5);
            codexDropDown.ShowImageMargin = true;
        }
        _switchAccountMenu.DropDownItems.AddRange([_switchAccount1Item, _switchAccount2Item]);
        if (_switchAccountMenu.DropDown is ToolStripDropDownMenu dropDown)
        {
            dropDown.Renderer = _menuRenderer;
            dropDown.Padding = new Padding(4, 5, 4, 5);
            dropDown.ShowImageMargin = true;
        }
        _contextMenu.Items.AddRange([_refreshMenu, _switchCodexMenu, _switchAccountMenu, _toggleResetTimeMenu, _settingsMenu, _hideMenu]);
        _contextMenu.Opening += (_, _) =>
        {
            HideQuotaTooltip();
            UpdateSwitchAccountMenu();
            UpdateMenuTheme();
        };
        _contextMenu.Opened += (_, _) => { _menuOpenVersion++; StartOutsideClickHook(); };
        _contextMenu.Closed += (_, _) => StopOutsideClickHook();
        ContextMenuStrip = _contextMenu;
        ApplyLanguage();

        MouseDown += BeginDrag;
        MouseMove += ContinueDrag;
        MouseMove += (_, args) => UpdateQuotaTooltip(args.Location);
        MouseLeave += (_, _) => HideQuotaTooltip();
        MouseUp += EndDrag;
        MouseDoubleClick += (_, _) => SettingsRequested?.Invoke(this, EventArgs.Empty);
        _activityPulseTimer.Tick += (_, _) =>
        {
            if (!_activityStates.AnyWorking || !_settings.ShowActivityPanel
                || !Visible || _renderingSuspended || _dragging)
                return;
            _activityPulseBright = !_activityPulseBright;
            RenderAtStoredPosition(updateZOrder: false);
        };
        _topMostTimer.Tick += (_, _) => ReassertTopMost();
        _topMostTimer.Start();
    }

    protected override bool ShowWithoutActivation => true;

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            StopOutsideClickHook();
            _renderBitmap?.Dispose();
            _renderBitmap = null;
            _quotaToolTip.Dispose();
            _hoverPopup.Dispose();
            _activityPulseTimer.Dispose();
            _topMostTimer.Dispose();
            _contextMenu.Dispose();
        }
        base.Dispose(disposing);
    }

    public void ApplyLanguage()
    {
        bool zh = _settings.Language is AppLanguage.ChineseSimplified or AppLanguage.ChineseTraditional;
        _refreshMenu.Text = Localization.Text("Refresh");
        _switchCodexMenu.Text = zh ? "Codex 账号" : "Codex accounts";
        _switchAccountMenu.Text = zh ? "切换 Antigravity 账号" : "Switch Antigravity account";
        _toggleResetTimeMenu.Text = Localization.Text("ResetTime");
        _toggleResetTimeMenu.Checked = _settings.ResetTimeDisplayMode != ResetTimeDisplayMode.None;
        _settingsMenu.Text = Localization.Text("Settings");
        _hideMenu.Text = Localization.Text("Hide");
        UpdateSwitchAccountMenu();
    }

    private void UpdateSwitchAccountMenu()
    {
        bool showCodex = _settings.EnableCodex
                         && (_settings.CodexAccount2.Enabled
                             || !string.IsNullOrWhiteSpace(_settings.CodexAccount2.Email));
        _switchCodexMenu.Visible = showCodex;
        if (showCodex)
        {
            bool zh = _settings.Language is AppLanguage.ChineseSimplified or AppLanguage.ChineseTraditional;
            string FormatCodexAcct(int slot, CodexAccountConfig acct, string? liveEmail, bool liveOnline)
            {
                string name = acct.DisplayName(slot);
                string email = !string.IsNullOrWhiteSpace(liveEmail) ? liveEmail! : acct.Email.Trim();
                string action = liveOnline
                    ? (zh ? "重新登录" : "Re-login")
                    : (zh ? "登录" : "Sign in");
                return string.IsNullOrWhiteSpace(email)
                    ? $"{action} · {slot} · {name}"
                    : $"{action} · {slot} · {name} ({email})";
            }
            bool codex1Online = _snapshot.CodexPrimary is { IsCached: false, HasAnyQuota: true };
            bool codex2Online = _snapshot.CodexSecondary is { IsCached: false, HasAnyQuota: true };

            _switchCodex1Item.Text = FormatCodexAcct(1, _settings.CodexAccount1, _snapshot.ActiveCodexEmail ?? _snapshot.CodexPrimary?.AccountEmail, codex1Online);
            _switchCodex1Item.Checked = codex1Online;
            _switchCodex2Item.Text = FormatCodexAcct(2, _settings.CodexAccount2, _snapshot.SecondaryCodexEmail ?? _snapshot.CodexSecondary?.AccountEmail, codex2Online);
            _switchCodex2Item.Checked = codex2Online;
        }

        bool show = _settings.EnableAntigravity
                    && (_settings.AntigravityAccount2.Enabled
                        || !string.IsNullOrWhiteSpace(_settings.AntigravityAccount2.Email)
                        || !string.IsNullOrWhiteSpace(_settings.AntigravityAccount2.ChromeProfileDir));
        _switchAccountMenu.Visible = show;
        if (!show) return;

        string activeEmail = (_snapshot.ActiveAntigravityEmail ?? _snapshot.Antigravity?.AccountEmail ?? "").Trim();
        string FormatAcct(int slot, AntigravityAccountConfig acct)
        {
            string name = acct.DisplayName(slot);
            return string.IsNullOrWhiteSpace(acct.Email) ? $"{slot} · {name}" : $"{slot} · {name} ({acct.Email})";
        }
        bool isAcct1Active = _snapshot.Antigravity is { IsCached: false }
            || (!string.IsNullOrWhiteSpace(activeEmail)
                && string.Equals(activeEmail, _settings.AntigravityAccount1.Email.Trim(), StringComparison.OrdinalIgnoreCase));
        bool isAcct2Active = _snapshot.AntigravitySecondary is { IsCached: false }
            || (!string.IsNullOrWhiteSpace(activeEmail)
                && string.Equals(activeEmail, _settings.AntigravityAccount2.Email.Trim(), StringComparison.OrdinalIgnoreCase));

        _switchAccount1Item.Text = FormatAcct(1, _settings.AntigravityAccount1);
        _switchAccount1Item.Checked = isAcct1Active && !isAcct2Active;
        _switchAccount2Item.Text = FormatAcct(2, _settings.AntigravityAccount2);
        _switchAccount2Item.Checked = isAcct2Active;
    }

    private void UpdateMenuTheme()
    {
        AppSettings resolved = RenderSettings();
        bool light = CompactBarTheme.IsLight(resolved.ThemeVariant);
        _menuRenderer.LightTheme = light;
        Color bg = light ? Color.FromArgb(250, 251, 253) : Color.FromArgb(30, 33, 39);
        Color fg = light ? Color.FromArgb(20, 24, 30) : Color.FromArgb(240, 242, 246);
        _contextMenu.BackColor = bg;
        _contextMenu.ForeColor = fg;
        foreach (ToolStripItem item in _contextMenu.Items)
            item.ForeColor = fg;
        foreach (ToolStripMenuItem subMenu in new[] { _switchCodexMenu, _switchAccountMenu })
        {
            if (subMenu.DropDown is ToolStripDropDownMenu dropDown)
            {
                dropDown.BackColor = bg;
                dropDown.ForeColor = fg;
                foreach (ToolStripItem sub in dropDown.Items)
                    sub.ForeColor = fg;
            }
        }
    }

    public void BeginPreview()
    {
        _renderingSuspended = false;
        if (_settings.ShowCompactBar && _settings.HasAnyMetricEnabled())
        {
            if (!Visible)
                Show();
            if (!_dragging)
                RenderAtStoredPosition(updateZOrder: true);
        }
        _renderingSuspended = true;
        UpdateActivityAnimation();
    }

    public void ResumeRendering()
    {
        _renderingSuspended = false;
        PositionWindow();
        UpdateActivityAnimation();
    }

    protected override CreateParams CreateParams
    {
        get
        {
            const int wsExLayered = 0x00080000;
            const int wsExToolWindow = 0x00000080;
            const int wsExNoActivate = 0x08000000;
            CreateParams parameters = base.CreateParams;
            parameters.ExStyle |= wsExLayered | wsExToolWindow | wsExNoActivate;
            return parameters;
        }
    }

    public void Apply(AppSettings settings, UsageSnapshot snapshot, SystemUsageSnapshot systemUsage)
    {
        _snapshot = snapshot;
        _systemUsage = systemUsage;
        if (_renderingSuspended)
            return;

        SetSettings(settings);

        bool shouldShow = settings.ShowCompactBar && settings.HasAnyMetricEnabled();
        if (!shouldShow)
        {
            Hide();
            UpdateActivityAnimation();
            return;
        }

        if (!Visible)
            Show();
        if (!_dragging && !_renderingSuspended)
            RenderAtStoredPosition();
        UpdateActivityAnimation();
    }

    public void Preview(AppSettings settings)
    {
        settings.WindowPositionX = _settings.WindowPositionX;
        settings.WindowPositionY = _settings.WindowPositionY;
        SetSettings(settings);
        if (!settings.ShowCompactBar || !settings.HasAnyMetricEnabled())
        {
            Hide();
            UpdateActivityAnimation();
            return;
        }

        if (!Visible)
            Show();
        if (!_dragging)
            RenderAtStoredPosition(updateZOrder: true);
        UpdateActivityAnimation();
    }

    public void UpdateData(UsageSnapshot snapshot, SystemUsageSnapshot systemUsage)
    {
        _snapshot = snapshot;
        _systemUsage = systemUsage;
        if (_renderingSuspended || !Visible || _dragging)
            return;
        // Explorer can rebuild or reorder taskbar windows. Reassert the
        // topmost position on each data refresh so the bar cannot remain
        // hidden behind the taskbar after that happens.
        RenderAtStoredPosition(updateZOrder: true);
    }

    public void UpdateActivity(CodexActivityState state) =>
        UpdateActivities(new ProviderActivityStates(state, _activityStates.Codex2, _activityStates.Antigravity));

    public void UpdateActivities(ProviderActivityStates states)
    {
        if (_activityStates == states)
            return;
        _activityStates = states;
        _activityPulseBright = true;
        UpdateActivityAnimation();
        if (!_renderingSuspended && Visible && !_dragging)
            RenderAtStoredPosition(updateZOrder: false);
    }

    private void ReassertTopMost()
    {
        if (!Visible || !_settings.ShowCompactBar || _renderingSuspended || _dragging || _contextMenu.Visible || !IsHandleCreated)
            return;
        if (_hoverPopup.Visible && GetWindowRect(Handle, out NativeRect rect))
        {
            Point cursor = PhysicalCursorPosition();
            if (cursor.X < rect.Left || cursor.X > rect.Right || cursor.Y < rect.Top || cursor.Y > rect.Bottom)
                HideQuotaTooltip();
        }
        if (WindowState == FormWindowState.Minimized)
            WindowState = FormWindowState.Normal;
        SetWindowPos(Handle, HwndTopMost, 0, 0, 0, 0, SwpNoActivate | SwpNoMove | SwpNoSize | SwpShowWindow);
    }

    private void UpdateActivityAnimation()
    {
        bool animate = _activityStates.AnyWorking
                       && _settings.ShowActivityPanel
                       && _settings.ShowCompactBar
                       && Visible
                       && !_renderingSuspended;
        if (animate)
        {
            if (!_activityPulseTimer.Enabled)
                _activityPulseTimer.Start();
        }
        else
        {
            _activityPulseTimer.Stop();
            _activityPulseBright = true;
        }
    }

    private void SetSettings(AppSettings settings)
    {
        _settings = settings;
        _toggleResetTimeMenu.Checked = settings.ResetTimeDisplayMode != ResetTimeDisplayMode.None;
        _resolvedSettingsSource = null;
        _resolvedSettings = null;
        _resolvedSystemVariant = null;
    }

    private AppSettings RenderSettings()
    {
        if (!_settings.FollowSystemTheme)
            return _settings;

        ThemeVariant systemVariant = AppearanceTheme.SystemVariant();
        if (ReferenceEquals(_resolvedSettingsSource, _settings)
            && _resolvedSystemVariant == systemVariant
            && _resolvedSettings is not null)
        {
            return _resolvedSettings;
        }

        _resolvedSettingsSource = _settings;
        _resolvedSystemVariant = systemVariant;
        _resolvedSettings = AppearanceTheme.Resolve(_settings, systemVariant);
        return _resolvedSettings;
    }

    public void PositionWindow()
    {
        if (Visible && !_dragging && !_renderingSuspended)
            RenderAtStoredPosition();
    }

    public void ResetPosition()
    {
        _settings.WindowPositionX = -1;
        _settings.WindowPositionY = -1;
        if (Visible && !_dragging && !_renderingSuspended)
            RenderAtStoredPosition();
        else
            PositionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void RenderAtStoredPosition(bool updateZOrder = true)
    {
        bool hasStoredPosition = _settings.WindowPositionX != -1 && _settings.WindowPositionY != -1;
        Point anchor = hasStoredPosition
            ? new Point(_settings.WindowPositionX, _settings.WindowPositionY)
            : PhysicalCursorPosition();
        float scale = ScaleForPoint(anchor, out uint dpi);
        Size size = CalculateWindowSize(scale, anchor);
        Point targetScreenPoint = hasStoredPosition
            ? WindowCenter(anchor, size)
            : anchor;
        float targetScale = ScaleForPoint(targetScreenPoint, out uint targetDpi);
        if (targetDpi != dpi)
        {
            scale = targetScale;
            dpi = targetDpi;
            size = CalculateWindowSize(scale, targetScreenPoint);
            targetScreenPoint = WindowCenter(anchor, size);
        }
        Screen targetScreen = Screen.FromPoint(targetScreenPoint);
        Rectangle defaultArea = targetScreen.WorkingArea;
        int defaultX = defaultArea.Left + Math.Max(0, (defaultArea.Width - size.Width) / 2);
        int defaultY = defaultArea.Top + Math.Max(0, (defaultArea.Height - size.Height) / 2);
        var requested = new Point(
            hasStoredPosition ? _settings.WindowPositionX : defaultX,
            hasStoredPosition ? _settings.WindowPositionY : defaultY);
        Point location = ClampToScreenArea(requested, size, targetScreen.Bounds);
        bool positionChanged = _settings.WindowPositionX != location.X
                               || _settings.WindowPositionY != location.Y;
        _settings.WindowPositionX = location.X;
        _settings.WindowPositionY = location.Y;
        RenderLayeredWindow(location, size, updateZOrder, scale, dpi);
        if (positionChanged)
            PositionChanged?.Invoke(this, EventArgs.Empty);
    }

    internal static Point WindowCenter(Point location, Size size) =>
        new(
            location.X + size.Width / 2,
            location.Y + size.Height / 2);

    internal static Point ClampToScreenArea(
        Point location,
        Size size,
        Rectangle screenArea,
        int minimumVisible = 32)
    {
        int visibleX = Math.Min(
            Math.Max(1, minimumVisible),
            Math.Max(1, Math.Min(size.Width, screenArea.Width)));
        int visibleY = Math.Min(
            Math.Max(1, minimumVisible),
            Math.Max(1, Math.Min(size.Height, screenArea.Height)));
        int minimumX = screenArea.Left - size.Width + visibleX;
        int maximumX = screenArea.Right - visibleX;
        int minimumY = screenArea.Top - size.Height + visibleY;
        int maximumY = screenArea.Bottom - visibleY;
        return new Point(
            Math.Clamp(location.X, minimumX, maximumX),
            Math.Clamp(location.Y, minimumY, maximumY));
    }

    internal static Point ExtendDragAtScreenEdge(
        Point location,
        Size size,
        Point cursor,
        Rectangle screenArea,
        int minimumVisible = 32,
        int edgeTolerance = 1)
    {
        int visibleX = Math.Min(
            Math.Max(1, minimumVisible),
            Math.Max(1, Math.Min(size.Width, screenArea.Width)));
        int visibleY = Math.Min(
            Math.Max(1, minimumVisible),
            Math.Max(1, Math.Min(size.Height, screenArea.Height)));
        int tolerance = Math.Max(0, edgeTolerance);
        int x = location.X;
        int y = location.Y;

        if (cursor.X <= screenArea.Left + tolerance)
            x = screenArea.Left - size.Width + visibleX;
        else if (cursor.X >= screenArea.Right - 1 - tolerance)
            x = screenArea.Right - visibleX;

        if (cursor.Y <= screenArea.Top + tolerance)
            y = screenArea.Top - size.Height + visibleY;
        else if (cursor.Y >= screenArea.Bottom - 1 - tolerance)
            y = screenArea.Bottom - visibleY;

        return new Point(x, y);
    }

    private Size CalculateWindowSize(float scale, Point location)
    {
        Size baseSize = CompactBarRenderer.CalculateSize(
            _settings,
            scale,
            TaskbarHeight(scale, location));
        return ScaleSize(baseSize, _settings.CompactBarScalePercent);
    }

    internal static float UserScale(int scalePercent) =>
        Math.Clamp(scalePercent, 50, 200) / 100f;

    internal static Size ScaleSize(Size size, int scalePercent)
    {
        float userScale = UserScale(scalePercent);
        return new Size(
            Math.Max(1, (int)Math.Round(size.Width * userScale)),
            Math.Max(1, (int)Math.Round(size.Height * userScale)));
    }

    private static int TaskbarHeight(float scale, Point location)
    {
        Screen screen = Screen.FromPoint(location);
        Rectangle bounds = screen.Bounds;
        Rectangle working = screen.WorkingArea;
        int top = Math.Max(0, working.Top - bounds.Top);
        int bottom = Math.Max(0, bounds.Bottom - working.Bottom);
        int horizontalTaskbar = Math.Max(top, bottom);
        return horizontalTaskbar > 0
            ? horizontalTaskbar
            : Math.Max(1, (int)Math.Round(48 * scale));
    }

    private void RenderLayeredWindow(
        Point location,
        Size size,
        bool updateZOrder,
        float scale,
        uint dpi)
    {
        _renderScale = scale;
        Bitmap bitmap = GetRenderBitmap(size, dpi);
        using (Graphics graphics = Graphics.FromImage(bitmap))
        {
            graphics.Clear(Color.Transparent);
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.CompositingMode = CompositingMode.SourceOver;
            DrawContent(graphics, size, scale);
        }

        IntPtr screenDc = GetDC(IntPtr.Zero);
        IntPtr memoryDc = CreateCompatibleDC(screenDc);
        IntPtr bitmapHandle = bitmap.GetHbitmap(Color.FromArgb(0));
        IntPtr oldBitmap = SelectObject(memoryDc, bitmapHandle);
        try
        {
            var destination = new NativePoint(location.X, location.Y);
            var source = new NativePoint(0, 0);
            var nativeSize = new NativeSize(size.Width, size.Height);
            var blend = new BlendFunction
            {
                BlendOp = AcSrcOver,
                SourceConstantAlpha = 255,
                AlphaFormat = AcSrcAlpha
            };
            UpdateLayeredWindow(
                Handle,
                screenDc,
                ref destination,
                ref nativeSize,
                memoryDc,
                ref source,
                0,
                ref blend,
                UlwAlpha);
        }
        finally
        {
            SelectObject(memoryDc, oldBitmap);
            DeleteObject(bitmapHandle);
            DeleteDC(memoryDc);
            ReleaseDC(IntPtr.Zero, screenDc);
        }

        if (updateZOrder)
            SetWindowPos(Handle, HwndTopMost, location.X, location.Y, size.Width, size.Height, SwpNoActivate | SwpShowWindow);
    }

    private Bitmap GetRenderBitmap(Size size, uint dpi)
    {
        if (_renderBitmap is not null
            && _renderBitmap.Size == size
            && _renderBitmapDpi == dpi)
        {
            return _renderBitmap;
        }

        _renderBitmap?.Dispose();
        _renderBitmap = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppArgb);
        _renderBitmap.SetResolution(dpi, dpi);
        _renderBitmapDpi = dpi;
        return _renderBitmap;
    }

    private void DrawContent(Graphics graphics, Size size, float scale)
    {
        float userScale = UserScale(_settings.CompactBarScalePercent);
        (_visiblePanelLeft, _visiblePanelRight) = VisiblePanelHorizontalBounds(
            size.Width, scale, _settings.CompactBarScalePercent);
        graphics.ScaleTransform(userScale, userScale);
        var logicalSize = new Size(
            Math.Max(1, (int)Math.Round(size.Width / userScale)),
            Math.Max(1, (int)Math.Round(size.Height / userScale)));
        CompactBarRenderer.DrawWithRegions(
            graphics,
            logicalSize,
            RenderSettings(),
            _snapshot,
            _systemUsage,
            scale,
            regions: null,
            themeResolved: true,
            activityStates: _activityStates,
            activityPulseBright: _activityPulseBright);
        _providerColumns = CompactBarRenderer.GetProviderColumns(
            RenderSettings(),
            scale,
            Math.Max(1, logicalSize.Height - Math.Max(1, (int)Math.Round(4 * scale))));
    }

    private void UpdateQuotaTooltip(Point clientPoint)
    {
        if (_dragging || _contextMenu.Visible || !ClientRectangle.Contains(clientPoint) || !IsHandleCreated || !Visible)
        {
            HideQuotaTooltip();
            return;
        }

        float userScale = UserScale(_settings.CompactBarScalePercent);
        var logicalPoint = new Point(
            (int)Math.Round(clientPoint.X / userScale),
            (int)Math.Round(clientPoint.Y / userScale));

        CompactBarRenderer.ProviderColumnBounds? hit = null;
        foreach (CompactBarRenderer.ProviderColumnBounds column in _providerColumns)
        {
            if (column.Bounds.Contains(logicalPoint))
            {
                hit = column;
                break;
            }
        }

        if (hit is null && _providerColumns.Count > 0)
        {
            // Snap cleanly to the horizontally nearest provider column when hovering a divider gap
            hit = _providerColumns
                .OrderBy(c => Math.Abs(logicalPoint.X - (c.Bounds.Left + c.Bounds.Width / 2)))
                .First();
        }

        if (hit is null)
        {
            HideQuotaTooltip();
            return;
        }

        if (_hoveredProvider == hit.Provider && _hoverPopup.Visible)
            return;

        _hoveredProvider = hit.Provider;
        _visibleQuotaTooltip = hit.Provider.ToString();

        Point barOrigin = GetWindowRect(Handle, out NativeRect rect)
            ? new Point(rect.Left, rect.Top)
            : PointToScreen(Point.Empty);
        var targetScreenRect = new Rectangle(
            barOrigin.X + (int)Math.Round(hit.Bounds.X * userScale),
            barOrigin.Y,
            Math.Max(1, (int)Math.Round(hit.Bounds.Width * userScale)),
            Height);

        CodexActivityState hoverState = hit.Provider switch
        {
            CompactBarRenderer.ProviderKind.ChatGpt => _activityStates.Codex1,
            CompactBarRenderer.ProviderKind.ChatGpt2 => _activityStates.Codex2,
            CompactBarRenderer.ProviderKind.Gemini or CompactBarRenderer.ProviderKind.Claude
                or CompactBarRenderer.ProviderKind.Gemini2 or CompactBarRenderer.ProviderKind.Claude2 => _activityStates.Antigravity,
            _ => CodexActivityState.Unknown
        };
        uint dpi = _renderBitmapDpi > 0 ? _renderBitmapDpi : (uint)Math.Max(96, DeviceDpi);
        _hoverPopup.ShowForProvider(
            hit.Provider,
            targetScreenRect,
            Screen.FromPoint(barOrigin).Bounds,
            RenderSettings(),
            _snapshot,
            _systemUsage,
            hoverState,
            _renderScale,
            dpi);
    }

    internal static (int Left, int Right) VisiblePanelHorizontalBounds(
        int barWidth, float dpiScale, int scalePercent)
    {
        int padding = (int)Math.Round(Math.Max(1, Math.Round(2 * dpiScale)) * UserScale(scalePercent));
        int left = Math.Min(barWidth, padding);
        return (left, Math.Max(left, barWidth - padding));
    }

    internal static Point EdgeAlignedQuotaTooltipLocation(
        Size barSize, int visiblePanelLeft, int visiblePanelRight, Size tooltipSize,
        Point barScreenOrigin, Rectangle screenBounds)
    {
        int panelCenterX = barScreenOrigin.X + visiblePanelLeft
                           + (visiblePanelRight - visiblePanelLeft) / 2;
        int screenCenterX = screenBounds.Left + screenBounds.Width / 2;
        int edgeAlignedX = panelCenterX <= screenCenterX
            ? visiblePanelLeft
            : visiblePanelRight - tooltipSize.Width;
        int minX = screenBounds.Left - barScreenOrigin.X;
        int maxX = screenBounds.Right - tooltipSize.Width - barScreenOrigin.X;
        int x = maxX < minX ? minX : Math.Clamp(edgeAlignedX, minX, maxX);
        const int panelGap = 2;
        int aboveY = -tooltipSize.Height - panelGap;
        int y = barScreenOrigin.Y + aboveY >= screenBounds.Top ? aboveY : barSize.Height + panelGap;
        return new Point(x, y);
    }

    private void HideQuotaTooltip()
    {
        _quotaToolTip.Hide(this);
        _quotaToolTip.SetToolTip(this, "");
        _hoverPopup.Dismiss();
        _hoveredProvider = null;
        _visibleQuotaTooltip = "";
    }

    private void StartOutsideClickHook()
    {
        if (_outsideClickHook != IntPtr.Zero) return;
        // This layered window never activates, so its context menu needs an
        // outside-click signal even when the click belongs to another process.
        _outsideClickProc = OnOutsideClick;
        _outsideClickHook = SetWindowsHookEx(14, _outsideClickProc, IntPtr.Zero, 0);
    }

    private void StopOutsideClickHook()
    {
        if (_outsideClickHook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_outsideClickHook);
            _outsideClickHook = IntPtr.Zero;
        }
        _outsideClickProc = null;
    }

    private IntPtr OnOutsideClick(int code, IntPtr message, IntPtr data)
    {
        if (code >= 0 && data != IntPtr.Zero && message.ToInt64() is 0x0201 or 0x0204 or 0x0207 or 0x020B)
        {
            NativePoint point = Marshal.PtrToStructure<LowLevelMouseHookData>(data).Point;
            DismissMenuForOutsideClick(new Point(point.X, point.Y));
        }
        return CallNextHookEx(_outsideClickHook, code, message, data);
    }

    internal void DismissMenuForOutsideClick(Point screenPoint)
    {
        if (!_contextMenu.Visible || _contextMenu.Bounds.Contains(screenPoint) || !IsHandleCreated) return;
        int version = _menuOpenVersion;
        BeginInvoke(() =>
        {
            if (!IsDisposed && _contextMenu.Visible && _menuOpenVersion == version)
                _contextMenu.Close();
        });
    }

    private void DrawQuotaMetric(
        Graphics graphics,
        Rectangle bounds,
        string title,
        QuotaWindow? window,
        MetricSettings settings,
        float scale)
    {
        double? percent = window is null
            ? null
            : _settings.PercentageMode == PercentageMode.Remaining
                ? window.RemainingPercent
                : window.UsedPercent;
        DrawMetric(graphics, bounds, title, percent, settings, scale);
    }

    private void DrawMetric(
        Graphics graphics,
        Rectangle bounds,
        string title,
        double? percent,
        MetricSettings settings,
        float scale)
    {
        string percentText = percent is null ? "--%" : $"{Math.Round(percent.Value):0}%";
        using var font = new Font("Segoe UI", 9f, FontStyle.Regular, GraphicsUnit.Point);
        using var boldFont = new Font(font, FontStyle.Bold);
        using var textBrush = new SolidBrush(Color.White);
        float textX = bounds.X + 5f * scale;
        float textY = bounds.Y + 2f * scale;

        if (_settings.CompactBarStyle == CompactBarStyle.LabelBoxes)
        {
            DrawLabelBoxMetric(
                graphics,
                bounds,
                title,
                percent,
                percentText,
                settings,
                boldFont,
                textBrush,
                scale);
            return;
        }

        if (settings.Presentation == MetricPresentation.PercentOnly)
        {
            graphics.DrawString($"{title}  {percentText}", font, textBrush, textX, textY);
            return;
        }

        graphics.DrawString(title, font, textBrush, textX, textY);
        SizeF titleSize = graphics.MeasureString(title, font);
        int valueWidth = 0;
        if (settings.Presentation == MetricPresentation.PercentAndBar)
        {
            SizeF labelSize = graphics.MeasureString(percentText, boldFont);
            valueWidth = (int)Math.Ceiling(labelSize.Width) + Scale(5, scale);
            graphics.DrawString(percentText, boldFont, textBrush, bounds.Right - labelSize.Width - 4f * scale, textY);
        }

        int trackX = bounds.X + (int)Math.Ceiling(titleSize.Width) + Scale(9, scale);
        var track = new Rectangle(
            trackX,
            bounds.Y + Scale(7, scale),
            Math.Max(Scale(8, scale), bounds.Right - trackX - valueWidth - Scale(5, scale)),
            Scale(6, scale));
        Color trackColor = HexColor.ParseOrDefault(settings.TrackColor, Color.FromArgb(58, 61, 69));
        Color fillColor = HexColor.ParseOrDefault(settings.FillColor, Color.FromArgb(98, 214, 167));
        using (var trackBrush = new SolidBrush(trackColor))
        using (GraphicsPath path = RoundedRectangle(track, Scale(3, scale)))
            graphics.FillPath(trackBrush, path);

        int fillWidth = percent is null
            ? 0
            : (int)Math.Round(track.Width * Math.Clamp(percent.Value, 0d, 100d) / 100d);
        if (fillWidth <= 0)
            return;

        var fill = new Rectangle(track.X, track.Y, Math.Min(track.Width, Math.Max(fillWidth, Scale(5, scale))), track.Height);
        using var fillBrush = new SolidBrush(fillColor);
        using GraphicsPath fillPath = RoundedRectangle(fill, Scale(3, scale));
        graphics.FillPath(fillBrush, fillPath);
    }

    private static void DrawLabelBoxMetric(
        Graphics graphics,
        Rectangle bounds,
        string title,
        double? percent,
        string percentText,
        MetricSettings settings,
        Font boldFont,
        Brush valueBrush,
        float scale)
    {
        Color fillColor = HexColor.ParseOrDefault(settings.FillColor, Color.FromArgb(98, 214, 167));
        Color labelColor = Color.FromArgb(255, fillColor.R, fillColor.G, fillColor.B);
        Color labelBackground = Color.FromArgb(
            Math.Clamp(fillColor.A / 4, 24, 64),
            fillColor.R,
            fillColor.G,
            fillColor.B);
        var labelBounds = new Rectangle(
            bounds.X + Scale(1, scale),
            bounds.Y + Scale(1, scale),
            Scale(38, scale),
            Math.Max(Scale(16, scale), bounds.Height - Scale(2, scale)));

        using (var labelBackgroundBrush = new SolidBrush(labelBackground))
        using (GraphicsPath labelPath = RoundedRectangle(labelBounds, Scale(4, scale)))
            graphics.FillPath(labelBackgroundBrush, labelPath);

        using var labelBrush = new SolidBrush(labelColor);
        using var labelFormat = new StringFormat
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center,
            FormatFlags = StringFormatFlags.NoWrap
        };
        graphics.DrawString(title, boldFont, labelBrush, labelBounds, labelFormat);

        int contentX = labelBounds.Right + Scale(5, scale);
        float textY = bounds.Y + 2f * scale;
        if (settings.Presentation == MetricPresentation.PercentOnly)
        {
            graphics.DrawString(percentText, boldFont, valueBrush, contentX, textY);
            return;
        }

        int valueWidth = 0;
        if (settings.Presentation == MetricPresentation.PercentAndBar)
        {
            SizeF valueSize = graphics.MeasureString(percentText, boldFont);
            valueWidth = (int)Math.Ceiling(valueSize.Width) + Scale(5, scale);
            graphics.DrawString(percentText, boldFont, valueBrush, bounds.Right - valueSize.Width - 3f * scale, textY);
        }

        var track = new Rectangle(
            contentX,
            bounds.Y + Scale(7, scale),
            Math.Max(Scale(8, scale), bounds.Right - contentX - valueWidth - Scale(4, scale)),
            Scale(6, scale));
        Color trackColor = HexColor.ParseOrDefault(settings.TrackColor, Color.FromArgb(58, 61, 69));
        using (var trackBrush = new SolidBrush(trackColor))
        using (GraphicsPath trackPath = RoundedRectangle(track, Scale(3, scale)))
            graphics.FillPath(trackBrush, trackPath);

        int fillWidth = percent is null
            ? 0
            : (int)Math.Round(track.Width * Math.Clamp(percent.Value, 0d, 100d) / 100d);
        if (fillWidth <= 0)
            return;

        var fill = new Rectangle(track.X, track.Y, Math.Min(track.Width, Math.Max(fillWidth, Scale(5, scale))), track.Height);
        using var fillBrush = new SolidBrush(fillColor);
        using GraphicsPath fillPath = RoundedRectangle(fill, Scale(3, scale));
        graphics.FillPath(fillBrush, fillPath);
    }

    private int MetricWidth(MetricSettings settings, float scale)
    {
        int width = settings.Presentation switch
        {
            MetricPresentation.PercentOnly => 94,
            MetricPresentation.BarOnly => 124,
            _ => 152
        };
        if (_settings.CompactBarStyle == CompactBarStyle.LabelBoxes)
            width += 6;
        return Scale(width, scale);
    }

    private static int Scale(int value, float scale) => Math.Max(1, (int)Math.Round(value * scale));

    private static GraphicsPath RoundedRectangle(Rectangle rectangle, int requestedRadius)
    {
        int radius = Math.Max(1, Math.Min(requestedRadius, Math.Min(rectangle.Width, rectangle.Height) / 2));
        int diameter = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(rectangle.X, rectangle.Y, diameter, diameter, 180, 90);
        path.AddArc(rectangle.Right - diameter, rectangle.Y, diameter, diameter, 270, 90);
        path.AddArc(rectangle.Right - diameter, rectangle.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(rectangle.X, rectangle.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }

    private void BeginDrag(object? sender, MouseEventArgs args)
    {
        if (args.Button != MouseButtons.Left)
            return;
        HideQuotaTooltip();
        _dragging = true;
        _dragCursorStart = PhysicalCursorPosition();
        _dragWindowStart = GetWindowRect(Handle, out NativeRect rectangle)
            ? new Point(rectangle.Left, rectangle.Top)
            : Location;
        Capture = true;
    }

    private void ContinueDrag(object? sender, MouseEventArgs args)
    {
        if (!_dragging)
            return;

        Point cursor = PhysicalCursorPosition();
        int x = _dragWindowStart.X + cursor.X - _dragCursorStart.X;
        int y = _dragWindowStart.Y + cursor.Y - _dragCursorStart.Y;
        if (GetWindowRect(Handle, out NativeRect rectangle))
        {
            Point extended = ExtendDragAtScreenEdge(
                new Point(x, y),
                new Size(
                    Math.Max(1, rectangle.Right - rectangle.Left),
                    Math.Max(1, rectangle.Bottom - rectangle.Top)),
                cursor,
                Screen.FromPoint(cursor).Bounds);
            x = extended.X;
            y = extended.Y;
        }
        SetWindowPos(Handle, HwndTopMost, x, y, 0, 0, SwpNoActivate | SwpNoSize | SwpShowWindow);
    }

    private void EndDrag(object? sender, MouseEventArgs args)
    {
        if (!_dragging || args.Button != MouseButtons.Left)
            return;

        Capture = false;
        _dragging = false;
        if (GetWindowRect(Handle, out NativeRect rectangle))
        {
            Point cursor = PhysicalCursorPosition();
            var location = new Point(rectangle.Left, rectangle.Top);
            var size = new Size(
                Math.Max(1, rectangle.Right - rectangle.Left),
                Math.Max(1, rectangle.Bottom - rectangle.Top));
            Point extended = ExtendDragAtScreenEdge(
                location,
                size,
                cursor,
                Screen.FromPoint(cursor).Bounds);
            _settings.WindowPositionX = extended.X;
            _settings.WindowPositionY = extended.Y;
        }
        PositionChanged?.Invoke(this, EventArgs.Empty);
        RenderAtStoredPosition();
    }

    protected override void WndProc(ref Message message)
    {
        const int wmDisplayChange = 0x007E;
        const int wmDpiChanged = 0x02E0;
        const int wmSettingChange = 0x001A;

        if (message.Msg == wmDpiChanged)
        {
            uint dpi = unchecked((ushort)(long)message.WParam);
            base.WndProc(ref message);
            if (_dragging && IsHandleCreated && GetWindowRect(Handle, out NativeRect rectangle))
            {
                float scale = Math.Max(1f, dpi) / 96f;
                var location = new Point(rectangle.Left, rectangle.Top);
                Size size = CalculateWindowSize(scale, location);
                RenderLayeredWindow(location, size, updateZOrder: false, scale, dpi);
            }
            else if (IsHandleCreated)
            {
                BeginInvoke(PositionWindow);
            }
            return;
        }

        base.WndProc(ref message);
        if (message.Msg is wmDisplayChange or wmSettingChange && IsHandleCreated)
            BeginInvoke(PositionWindow);
    }

    private float ScaleForPoint(Point point, out uint dpi)
    {
        IntPtr monitor = MonitorFromPoint(new NativePoint(point.X, point.Y), MonitorDefaultToNearest);
        if (monitor != IntPtr.Zero
            && GetDpiForMonitor(monitor, MonitorDpiType.Effective, out uint dpiX, out _) == 0
            && dpiX > 0)
        {
            dpi = dpiX;
            return dpi / 96f;
        }

        dpi = GetDpiForWindow(Handle);
        if (dpi == 0)
            dpi = (uint)Math.Max(96, DeviceDpi);
        return dpi / 96f;
    }

    private static Point PhysicalCursorPosition() =>
        GetPhysicalCursorPos(out NativePoint point)
            ? new Point(point.X, point.Y)
            : Cursor.Position;

    private const byte AcSrcOver = 0;
    private const byte AcSrcAlpha = 1;
    private const uint UlwAlpha = 0x00000002;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpShowWindow = 0x0040;
    private const uint MonitorDefaultToNearest = 0x00000002;
    private static readonly IntPtr HwndTopMost = new(-1);

    private delegate IntPtr LowLevelMouseProc(int code, IntPtr message, IntPtr data);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc callback, IntPtr module, uint threadId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hook);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);

    [StructLayout(LayoutKind.Sequential)]
    private struct LowLevelMouseHookData
    {
        public NativePoint Point;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr window);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr window, IntPtr dc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr dc);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr dc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr dc, IntPtr value);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr value);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UpdateLayeredWindow(
        IntPtr window,
        IntPtr destinationDc,
        ref NativePoint destination,
        ref NativeSize size,
        IntPtr sourceDc,
        ref NativePoint source,
        int colorKey,
        ref BlendFunction blend,
        uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr window, out NativeRect rectangle);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr window);

    [DllImport("user32.dll")]
    private static extern bool GetPhysicalCursorPos(out NativePoint point);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(NativePoint point, uint flags);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(
        IntPtr monitor,
        MonitorDpiType dpiType,
        out uint dpiX,
        out uint dpiY);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(
        IntPtr window,
        IntPtr insertAfter,
        int x,
        int y,
        int width,
        int height,
        uint flags);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;

        public NativePoint(int x, int y)
        {
            X = x;
            Y = y;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeSize
    {
        public int Width;
        public int Height;

        public NativeSize(int width, int height)
        {
            Width = width;
            Height = height;
        }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct BlendFunction
    {
        public byte BlendOp;
        public byte BlendFlags;
        public byte SourceConstantAlpha;
        public byte AlphaFormat;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    private enum MonitorDpiType
    {
        Effective = 0
    }

    private sealed class ThemedMenuRenderer : ToolStripProfessionalRenderer
    {
        public bool LightTheme { get; set; }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            Color bg = LightTheme ? Color.FromArgb(250, 251, 253) : Color.FromArgb(30, 33, 39);
            using var brush = new SolidBrush(bg);
            e.Graphics.FillRectangle(brush, e.AffectedBounds);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            Color border = LightTheme ? Color.FromArgb(210, 216, 224) : Color.FromArgb(62, 68, 78);
            using var pen = new Pen(border, 1);
            e.Graphics.DrawRectangle(pen, 0, 0, e.AffectedBounds.Width - 1, e.AffectedBounds.Height - 1);
        }

        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
        {
            // Keep uniform background across margin and item body
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected) return;
            Color hover = LightTheme ? Color.FromArgb(232, 237, 244) : Color.FromArgb(52, 58, 68);
            var rect = new Rectangle(4, 1, e.Item.Width - 8, e.Item.Height - 2);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var path = RoundedRectangle(rect, 6);
            using var brush = new SolidBrush(hover);
            e.Graphics.FillPath(brush, path);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            Color accent = LightTheme ? Color.FromArgb(14, 118, 220) : Color.FromArgb(90, 169, 255);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = e.ImageRectangle;
            int cx = r.X + r.Width / 2;
            int cy = r.Y + r.Height / 2;
            using var pen = new Pen(accent, 2.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            e.Graphics.DrawLines(pen, new Point[] { new Point(cx - 5, cy), new Point(cx - 1, cy + 4), new Point(cx + 6, cy - 4) });
        }
    }
}
