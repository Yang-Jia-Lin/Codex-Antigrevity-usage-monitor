using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using CodexUsageMonitor.Models;
using CodexUsageMonitor.Services;

namespace CodexUsageMonitor.UI;

public sealed partial class SettingsForm : Form
{
    private static readonly CompactBarStyle[] StyleValues =
    [
        CompactBarStyle.Light,
        CompactBarStyle.LabelBoxes,
        CompactBarStyle.NeonGlow,
        CompactBarStyle.Gradient
    ];
    private static readonly CodexPalette[] CuratedPalettes =
    [
        CodexPalette.Codex,
        CodexPalette.TokyoNight,
        CodexPalette.Catppuccin,
        CodexPalette.Nord,
        CodexPalette.GitHub,
        CodexPalette.Dracula,
        CodexPalette.Linear,
        CodexPalette.Vercel
    ];
    private readonly CodexPalette[] _availablePalettes;

    private static readonly Color Codex1Accent = Color.FromArgb(16, 185, 129);  // Emerald
    private static readonly Color Codex2Accent = Color.FromArgb(14, 165, 233);  // Sky blue
    private static readonly Color Agy1Accent = Color.FromArgb(59, 130, 246);    // Royal blue
    private static readonly Color Agy2Accent = Color.FromArgb(139, 92, 246);    // Violet

    private readonly AppSettings _draft;
    private readonly List<Action> _colorButtonUpdates = [];
    private readonly List<Action> _refreshDraftEditors = [];
    private readonly List<SettingsRow> _responsiveRows = [];
    private readonly List<GroupBox> _responsiveSections = [];
    private readonly List<Control> _tabContents = [];
    private readonly Dictionary<TabPage, List<SettingsRow>> _tabRows = [];
    private readonly Dictionary<TabPage, List<GroupBox>> _tabSections = [];
    private readonly Dictionary<TabPage, (int Width, int Zoom)> _tabLayoutCache = [];
    private readonly List<(DisplayItemId Item, Control Row)> _metricColorRows = [];
    private TabPage? _buildingTab;

    // Cached GDI fonts (prevent leaks across repaints & status updates)
    private Font _uiFont = null!;
    private Font _uiFontBold = null!;
    private Font _uiFontSmall = null!;
    private Font _uiFontTitle = null!;
    private Font _uiFontGroupHeader = null!;
    private string _cachedFontFamily = "";
    private float _cachedFontZoom = -1f;
    private readonly List<Font> _retiredFonts = [];

    private string? _activeCodexEmail;
    private string? _activeCodexPlanType;
    private bool _codex1SignedIn;
    private string? _secondaryCodexEmail;
    private string? _secondaryCodexPlanType;
    private bool _codex2SignedIn;
    private string? _desktopCodexEmail;
    private string? _desktopCodexPlanType;
    private CodexDesktopVaultStatus _desktopVaultStatus = new(
        new CodexDesktopSlotInfo(false, null, null, null),
        new CodexDesktopSlotInfo(false, null, null, null),
        null);
    private bool _desktopCodexBusy;
    private int _accountsPlatformIndex; // 0 = Codex, 1 = Antigravity
    private string? _activeAntigravityEmail;
    private bool _checkingAntigravityStatus;
    private Color _currentAccent = Color.FromArgb(56, 189, 248);
    private Color _currentEditorBg = Color.FromArgb(40, 44, 52);
    private Color _currentForeground = Color.White;

    private AppLanguage _displayLanguage;
    private bool _updatingLanguage;
    private bool _loadingControls;
    private bool _chromeProfilesLoaded;

    // Chrome / structural refs
    private Panel _bottomBarDivider = null!;
    private Panel _accountsSegmentTrack = null!;
    private SettingsSection _codexDesktopSection = null!;
    private SettingsSection _cliAdvancedSection = null!;
    private SettingsSection _metricColorsSection = null!;
    private Label _versionPill = null!;
    private FlowLayoutPanel _bgSectionRows = null!;
    private Control _bgColorRow = null!;
    private Control _resetBgRow = null!;
    private FlowLayoutPanel _metricColorSectionRows = null!;
    private FlowLayoutPanel _notifSectionRows = null!;
    private FlowLayoutPanel _sourceSectionRows = null!;

    // General tab controls
    private readonly SettingsToggle _showCompactBar = new() { AutoSize = true };
    private readonly SettingsToggle _startWithWindows = new() { AutoSize = true };
    private readonly SettingsComboBox _language = NewCombo(230);
    private readonly SettingsNumericUpDown _refreshSeconds = new() { Minimum = 30, Maximum = 1800, Increment = 30, Width = 96 };
    private readonly SettingsToggle _quotaNotifications = new() { AutoSize = true };
    private readonly SettingsNumericUpDown _fiveHourNotificationPercent = new() { Minimum = 1, Maximum = 99, Width = 84 };
    private readonly SettingsNumericUpDown _weeklyNotificationPercent = new() { Minimum = 1, Maximum = 99, Width = 84 };
    private readonly SettingsToggle _quietHours = new() { AutoSize = true };
    private readonly SettingsNumericUpDown _quietHoursStart = new() { Minimum = 0, Maximum = 23, Width = 90 };
    private readonly SettingsNumericUpDown _quietHoursEnd = new() { Minimum = 0, Maximum = 23, Width = 90 };
    private Control _notif5hRow = null!;
    private Control _notifWkRow = null!;
    private Control _quietHoursRow = null!;
    private Control _quietStartRow = null!;
    private Control _quietEndRow = null!;

    // Accounts tab controls
    private readonly SettingsButton _accountsCodexTabBtn = new() { Height = 36 };
    private readonly SettingsButton _accountsAgyTabBtn = new() { Height = 36 };
    private TableLayoutPanel _accountsSegmentBar = null!;
    private BufferedFlowLayoutPanel _codexAccountsPanel = null!;
    private BufferedFlowLayoutPanel _agyAccountsPanel = null!;
    private readonly Label _codexDesktopActiveLabel = new() { AutoSize = true };
    private readonly SettingsButton _refreshCodexDesktopBtn = new() { AutoSize = true };
    private readonly Label _codexDesktopSlot1Label = new() { AutoSize = true, AutoEllipsis = true };
    private readonly Label _codexDesktopSlot2Label = new() { AutoSize = true, AutoEllipsis = true };
    private readonly SettingsButton _codexDesktopSlot1PrimaryBtn = new() { AutoSize = true };
    private readonly SettingsButton _codexDesktopSlot1SecondaryBtn = new() { AutoSize = true };
    private readonly SettingsButton _codexDesktopSlot2PrimaryBtn = new() { AutoSize = true };
    private readonly SettingsButton _codexDesktopSlot2SecondaryBtn = new() { AutoSize = true };
    private readonly Label _codexDesktopHintLabel = new() { AutoSize = true };
    private readonly Label _codexMonitorGroupLabel = new() { AutoSize = true };
    private readonly Label _codexDuplicateWarnLabel = new() { AutoSize = true, Visible = false };
    private readonly Label _codex1StatusBadge = new() { AutoSize = true, AutoEllipsis = true };
    private readonly Label _codex2StatusBadge = new() { AutoSize = true, AutoEllipsis = true };
    private readonly SettingsTextBox _codex1Label = new() { Width = 220 };
    private readonly SettingsButton _codex1SwitchBtn = new() { AutoSize = true };
    private readonly SettingsButton _codex1LogoutBtn = new() { AutoSize = true };
    private readonly SettingsTextBox _codex2Label = new() { Width = 220 };
    private readonly SettingsButton _codex2SwitchBtn = new() { AutoSize = true };
    private readonly SettingsButton _codex2LogoutBtn = new() { AutoSize = true };
    private readonly Label _agyActiveStatusLabel = new() { AutoSize = true };
    private readonly SettingsButton _refreshAgyStatusBtn = new() { AutoSize = true };
    private readonly Label _agy1StatusBadge = new() { AutoSize = true, AutoEllipsis = true };
    private readonly Label _agy2StatusBadge = new() { AutoSize = true, AutoEllipsis = true };
    private readonly SettingsTextBox _agy1Label = new() { Width = 220 };
    private readonly SettingsTextBox _agy1Email = new() { Width = 240 };
    private readonly SettingsComboBox _agy1ChromeProfile = NewCombo(240);
    private readonly SettingsButton _agy1SwitchBtn = new() { AutoSize = true };
    private readonly SettingsTextBox _agy2Label = new() { Width = 220 };
    private readonly SettingsTextBox _agy2Email = new() { Width = 240 };
    private readonly SettingsComboBox _agy2ChromeProfile = NewCombo(240);
    private readonly SettingsButton _agy2SwitchBtn = new() { AutoSize = true };
    private readonly SettingsButton _detectChromeBtn = new() { AutoSize = true };
    private readonly SettingsTextBox _codexPath = new() { Width = 360 };
    private readonly SettingsTextBox _agyPath = new() { Width = 360 };
    private IReadOnlyList<ChromeProfileInfo> _chromeProfiles = [];

    // Display tab controls
    private readonly SettingsToggle _enableCodex = new() { AutoSize = true };
    private readonly SettingsToggle _showActivityPanel = new() { AutoSize = true };
    private readonly SettingsToggle _enableCodexAccount2 = new() { AutoSize = true };
    private readonly SettingsToggle _enableAntigravity = new() { AutoSize = true };
    private readonly SettingsToggle _showAgyGemini = new() { AutoSize = true };
    private readonly SettingsToggle _showAgyClaude = new() { AutoSize = true };
    private readonly SettingsToggle _enableAgyAccount2 = new() { AutoSize = true };
    private readonly SettingsToggle _showAgy2Gemini = new() { AutoSize = true };
    private readonly SettingsToggle _showAgy2Claude = new() { AutoSize = true };
    private readonly SettingsToggle _enableSystemMetrics = new() { AutoSize = true };
    private Control _activityRow = null!;
    private Control _codex2Row = null!;
    private Control _agy1GeminiRow = null!;
    private Control _agy1ClaudeRow = null!;
    private Control _agy2ToggleRow = null!;
    private Control _agy2GeminiRow = null!;
    private Control _agy2ClaudeRow = null!;
    private readonly SettingsComboBox _layoutMode = NewCombo(235);
    private readonly SettingsComboBox _percentageMode = NewCombo(235);
    private readonly SettingsComboBox _resetTimeDisplayMode = NewCombo(235);
    private readonly SettingsComboBox _globalPresentation = NewCombo(235);
    private DraggableOrderList _orderList = null!;
    private AppearancePreview _displayPreview = null!;
    private Label _orderHintLabel = null!;

    // Appearance tab controls
    private AppearancePreview _appearancePreview = null!;
    private readonly List<Button> _modeCards = [];
    private FlowLayoutPanel _modesPanel = null!;
    private readonly SettingsComboBox _codexPalette = NewCombo(235);
    private readonly SettingsComboBox _compactBarStyle = NewCombo(235);
    private readonly SettingsNumericUpDown _compactBarScale = new() { Minimum = 50, Maximum = 200, Increment = 10, Width = 76 };
    private readonly TrackBar _compactBarScaleSlider = new SettingsTrackBar { Minimum = 50, Maximum = 200, TickFrequency = 10, SmallChange = 10, LargeChange = 20, Width = 160 };
    private readonly SettingsToggle _transparentBg = new() { AutoSize = true };

    // About tab controls
    private readonly Label _aboutTitle = new() { Text = "AI Usage Monitor", AutoSize = true, Margin = Padding.Empty };
    private readonly Label _aboutDescription = new() { AutoSize = true, MaximumSize = new Size(560, 0) };
    private readonly Label _authorLabel = new() { AutoSize = true };
    private readonly Label _licenseLabel = new() { AutoSize = true };
    private readonly LinkLabel _repositoryLink = new() { AutoSize = true };
    private readonly LinkLabel _thanksLink = new() { AutoSize = true };
    private readonly Button _diagnosticsButton = new SettingsButton() { AutoSize = true };
    private readonly Label _managementStatus = new() { AutoSize = true, MaximumSize = new Size(460, 0) };
    private readonly Icon _windowIcon;
    private readonly Bitmap _aboutIconBitmap;
    private int _uiZoomPercent = 100;
    private bool _resizingTabs;

    private readonly System.Windows.Forms.Timer _previewTimer = new() { Interval = 33 };
    private readonly System.Windows.Forms.Timer _resizeTimer = new() { Interval = 25 };
    private readonly System.Windows.Forms.Timer _appearanceTimer = new() { Interval = 1000 };
    private readonly TabControl _tabs = new AppearanceTabs() { Dock = DockStyle.Fill, Padding = new Point(14, 5) };
    private TabPage _accountsTab = null!;
    private TabPage _displayTab = null!;
    private TabPage _appearanceTab = null!;
    private TabPage _generalTab = null!;
    private TabPage _aboutTab = null!;
    private AppSettings? _pendingPreview;
    private ThemeVariant? _lastSystemVariant;
    private (CodexPalette Palette, ThemeVariant Variant, int Background, int Foreground)? _appliedWindowTheme;

    public AppSettings Result => _draft;
    internal AppLanguage DisplayLanguage => _displayLanguage;
    public event Action<AppSettings>? PreviewChanged;
    public event EventHandler? DiagnosticsRequested;
    public event Action<int>? SwitchCodexAccountRequested;
    public event Action<int>? LogoutCodexAccountRequested;
    public event EventHandler? RefreshCodexStatusRequested;
    public event Action<int>? SwitchCodexDesktopRequested;
    public event Action<int>? CaptureCodexDesktopRequested;
    public event Action<int>? RebindCodexDesktopRequested;
    public event Action<int>? SwitchAntigravityAccountRequested;
    public event EventHandler? RefreshAntigravityStatusRequested;

    // Test/preview inspection helpers
    internal IReadOnlyList<string> TabTitles => _tabs.TabPages.Cast<TabPage>().Select(p => p.Text).ToList();
    internal int SelectedTabIndex => _tabs.SelectedIndex;
    internal int PaletteCount => _availablePalettes.Length;
    internal bool IsCliSectionCollapsed => _cliAdvancedSection.Collapsed;
    internal bool IsMetricColorsSectionCollapsed => _metricColorsSection.Collapsed;

    protected override CreateParams CreateParams
    {
        get
        {
            const int wsExComposited = 0x02000000;
            CreateParams cp = base.CreateParams;
            cp.ExStyle |= wsExComposited;
            return cp;
        }
    }

    public SettingsForm(AppSettings settings)
    {
        SuspendLayout();
        _draft = settings.Copy();
        _displayLanguage = settings.Language;
        _uiZoomPercent = Math.Clamp(_draft.SettingsUiZoomPercent is >= 75 and <= 150 ? _draft.SettingsUiZoomPercent : 100, 75, 150);
        _availablePalettes = CuratedPalettes.Contains(_draft.CodexPalette)
            ? CuratedPalettes
            : [.. CuratedPalettes, _draft.CodexPalette];

        _windowIcon = TrayIconFactory.LoadAppIcon(32);
        using (Icon aboutIcon = TrayIconFactory.LoadAppIcon(48))
            _aboutIconBitmap = aboutIcon.ToBitmap();
        Icon = _windowIcon;
        Text = L("AI Usage Monitor 设置", "AI Usage Monitor Settings");
        InitCachedFonts(_uiZoomPercent / 100f);
        Font = _uiFont;
        AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = true;
        MinimizeBox = true;
        SizeGripStyle = SizeGripStyle.Show;
        StartPosition = FormStartPosition.Manual;
        MinimumSize = new Size(640, 480);
        int initW = Math.Clamp(_draft.SettingsWindowWidth >= 700 ? _draft.SettingsWindowWidth : 960, 640, 1600);
        int initH = Math.Clamp(_draft.SettingsWindowHeight >= 520 ? _draft.SettingsWindowHeight : 780, 480, 1200);
        ClientSize = new Size(initW, initH);

        // Navigation ordered by frequency; opens directly to Accounts!
        _accountsTab = CreateTab();
        _displayTab = CreateTab();
        _appearanceTab = CreateTab();
        _generalTab = CreateTab();
        _aboutTab = CreateTab();
        _tabs.TabPages.AddRange([_accountsTab, _displayTab, _appearanceTab, _generalTab, _aboutTab]);

        var mainLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Padding = Padding.Empty,
            Margin = Padding.Empty
        };
        mainLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        mainLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        mainLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 1f));
        mainLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        mainLayout.Controls.Add(_tabs, 0, 0);

        _bottomBarDivider = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        mainLayout.Controls.Add(_bottomBarDivider, 0, 1);

        var bottomBar = new Panel
        {
            Dock = DockStyle.Fill,
            Height = 58,
            Padding = new Padding(20, 10, 20, 10),
            Margin = Padding.Empty
        };
        var buttons = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.RightToLeft,
            Dock = DockStyle.Right,
            AutoSize = true,
            WrapContents = false,
            Margin = Padding.Empty,
            Padding = new Padding(0, 2, 0, 0)
        };
        var save = new SettingsButton { AutoSize = true, IsPrimary = true, MinimumSize = new Size(88, 36), Padding = new Padding(18, 6, 18, 6), Margin = new Padding(10, 0, 0, 0) };
        var cancel = new SettingsButton { DialogResult = DialogResult.Cancel, AutoSize = true, MinimumSize = new Size(82, 36), Padding = new Padding(16, 6, 16, 6), Margin = Padding.Empty };
        SetLocalizationKey(save, "Save");
        SetLocalizationKey(cancel, "Cancel");
        buttons.Controls.Add(save);
        buttons.Controls.Add(cancel);
        bottomBar.Controls.Add(buttons);
        mainLayout.Controls.Add(bottomBar, 0, 2);
        Controls.Add(mainLayout);
        CancelButton = cancel;

        FlowLayoutPanel accountsContent = CreateTabContent(_accountsTab);
        FlowLayoutPanel displayContent = CreateTabContent(_displayTab);
        FlowLayoutPanel appearanceContent = CreateTabContent(_appearanceTab);
        FlowLayoutPanel generalContent = CreateTabContent(_generalTab);
        FlowLayoutPanel aboutContent = CreateTabContent(_aboutTab);

        _buildingTab = _accountsTab;
        BuildAccountsTab(accountsContent);
        _buildingTab = _displayTab;
        BuildDisplayTab(displayContent);
        _buildingTab = _appearanceTab;
        BuildAppearanceTab(appearanceContent);
        _buildingTab = _generalTab;
        BuildGeneralTab(generalContent);
        _buildingTab = _aboutTab;
        BuildAboutTab(aboutContent);
        _buildingTab = null;

        _tabs.SelectedIndex = 0; // Default directly to 账号!

        ConfigureSidebarTabs();
        LoadValuesFromDraft();
        WireEvents(save);

        _lastSystemVariant = AppearanceTheme.SystemVariant();
        _appearanceTimer.Tick += (_, _) => RefreshSystemThemeIfChanged();
        _appearanceTimer.Start();
        _resizeTimer.Tick += (_, _) =>
        {
            _resizeTimer.Stop();
            ResizeAllTabs(refreshPreview: false);
        };
        Shown += (_, _) =>
        {
            ApplyWindowTheme();
            RefreshAllPreviews(immediate: true);
            StartAsyncChromeProfileLoad();
        };
        Resize += (_, _) =>
        {
            _resizeTimer.Stop();
            _resizeTimer.Start();
        };
        ResizeEnd += (_, _) =>
        {
            _resizeTimer.Stop();
            if (WindowState == FormWindowState.Normal)
            {
                _draft.SettingsWindowWidth = ClientSize.Width;
                _draft.SettingsWindowHeight = ClientSize.Height;
            }
            ResizeAllTabs(refreshPreview: true);
        };
        _tabs.SizeChanged += (_, _) => ResizeAllTabs(refreshPreview: false);
        _tabs.SelectedIndexChanged += (_, _) => ResizeAllTabs(refreshPreview: true, force: true);
        FormClosed += (_, _) =>
        {
            _previewTimer.Stop();
            _previewTimer.Dispose();
            _resizeTimer.Stop();
            _resizeTimer.Dispose();
            _appearanceTimer.Stop();
        };
        Disposed += (_, _) =>
        {
            _appearanceTimer.Dispose();
            _windowIcon.Dispose();
            _aboutIconBitmap.Dispose();
            DisposeCachedFonts();
        };

        ApplyLanguage();
        ApplyUiZoom(_uiZoomPercent);
        ApplyWindowTheme();
        ResizeAllTabs(refreshPreview: true, force: true);
        ResumeLayout(performLayout: false);
    }

    private void InitCachedFonts(float z, bool force = false)
    {
        string fam = UiFontFamilyName();
        if (!force && _uiFont is not null && _cachedFontFamily == fam && Math.Abs(_cachedFontZoom - z) < 0.001f)
            return;

        if (_uiFont is not null) _retiredFonts.Add(_uiFont);
        if (_uiFontBold is not null) _retiredFonts.Add(_uiFontBold);
        if (_uiFontSmall is not null) _retiredFonts.Add(_uiFontSmall);
        if (_uiFontTitle is not null) _retiredFonts.Add(_uiFontTitle);
        if (_uiFontGroupHeader is not null) _retiredFonts.Add(_uiFontGroupHeader);

        _uiFont = new Font(fam, Math.Max(8f, 10.5f * z));
        _uiFontBold = new Font(fam, Math.Max(8f, 10.5f * z), FontStyle.Bold);
        _uiFontSmall = new Font(fam, Math.Max(7.2f, 8.8f * z));
        _uiFontTitle = new Font(fam, Math.Max(12f, 16f * z), FontStyle.Bold);
        _uiFontGroupHeader = new Font(fam, Math.Max(7.5f, 9.2f * z), FontStyle.Bold);
        _cachedFontFamily = fam;
        _cachedFontZoom = z;
    }

    private void DisposeCachedFonts()
    {
        _uiFont?.Dispose();
        _uiFontBold?.Dispose();
        _uiFontSmall?.Dispose();
        _uiFontTitle?.Dispose();
        _uiFontGroupHeader?.Dispose();
        foreach (Font f in _retiredFonts)
            f.Dispose();
        _retiredFonts.Clear();
    }

    private void BuildAccountsTab(FlowLayoutPanel content)
    {
        // Segmented platform switcher pill track: Codex (ChatGPT) | Antigravity
        _accountsSegmentTrack = new Panel
        {
            Height = 46,
            Margin = new Padding(0, 0, 0, 16),
            Padding = new Padding(5)
        };
        _accountsSegmentBar = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        _accountsSegmentBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        _accountsSegmentBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        _accountsCodexTabBtn.Dock = DockStyle.Fill;
        _accountsCodexTabBtn.Margin = new Padding(0, 0, 3, 0);
        _accountsCodexTabBtn.MinimumSize = Size.Empty;
        _accountsCodexTabBtn.Text = "Codex (ChatGPT)";
        _accountsAgyTabBtn.Dock = DockStyle.Fill;
        _accountsAgyTabBtn.Margin = new Padding(3, 0, 0, 0);
        _accountsAgyTabBtn.MinimumSize = Size.Empty;
        _accountsAgyTabBtn.Text = "Antigravity";
        _accountsCodexTabBtn.Click += (_, _) => SelectAccountsPlatform(0);
        _accountsAgyTabBtn.Click += (_, _) => SelectAccountsPlatform(1);
        _accountsSegmentBar.Controls.Add(_accountsCodexTabBtn, 0, 0);
        _accountsSegmentBar.Controls.Add(_accountsAgyTabBtn, 1, 0);
        _accountsSegmentTrack.Controls.Add(_accountsSegmentBar);
        content.Controls.Add(_accountsSegmentTrack);

        // Panel 0: Codex (ChatGPT)
        _codexAccountsPanel = new BufferedFlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        content.Controls.Add(_codexAccountsPanel);

        // Hero Card: Codex Desktop App shared-data switcher
        FlowLayoutPanel desktopRows = CreateSection(
            _codexAccountsPanel, "CodexDesktopSection",
            badgeText: L("桌面", "APP"), badgeColor: _currentAccent, accentStripe: _currentAccent,
            sectionOut: out _codexDesktopSection);
        _codexDesktopActiveLabel.Margin = Padding.Empty;
        _codexDesktopActiveLabel.Font = _uiFontBold;
        SetLocalizationKey(_refreshCodexDesktopBtn, "RefreshStatusAction");
        _refreshCodexDesktopBtn.Padding = new Padding(12, 5, 12, 5);
        desktopRows.Controls.Add(MakeRowControl(_codexDesktopActiveLabel, _refreshCodexDesktopBtn));

        var desk1Actions = CreateActionStrip(_codexDesktopSlot1PrimaryBtn, _codexDesktopSlot1SecondaryBtn);
        desktopRows.Controls.Add(MakeRowControl(_codexDesktopSlot1Label, desk1Actions));

        var desk2Actions = CreateActionStrip(_codexDesktopSlot2PrimaryBtn, _codexDesktopSlot2SecondaryBtn);
        desktopRows.Controls.Add(MakeRowControl(_codexDesktopSlot2Label, desk2Actions));

        _codexDesktopHintLabel.Font = _uiFontSmall;
        _codexDesktopHintLabel.Margin = new Padding(0, 8, 0, 2);
        SetLocalizationKey(_codexDesktopHintLabel, "CodexDesktopHint");
        desktopRows.Controls.Add(_codexDesktopHintLabel);

        // Clear zone separation header between Desktop Switcher and Monitor Accounts
        _codexMonitorGroupLabel.Font = _uiFontGroupHeader;
        _codexMonitorGroupLabel.Margin = new Padding(4, 14, 0, 8);
        SetLocalizationKey(_codexMonitorGroupLabel, "CodexMonitorGroupHeader");
        _codexAccountsPanel.Controls.Add(_codexMonitorGroupLabel);

        // Compact inline duplicate warning (shown ONLY when both monitor slots share one email)
        _codexDuplicateWarnLabel.Font = _uiFontBold;
        _codexDuplicateWarnLabel.Margin = new Padding(4, 0, 0, 10);
        _codexAccountsPanel.Controls.Add(_codexDuplicateWarnLabel);

        // Monitor Card 1 — Emerald badge ① (ultra-clean 2 rows, no redundant email input!)
        FlowLayoutPanel codex1Rows = CreateSection(
            _codexAccountsPanel, "CodexAccount1Section",
            badgeText: "1", badgeColor: Codex1Accent, accentStripe: Codex1Accent);
        _codex1StatusBadge.Font = _uiFontBold;
        SetLocalizationKey(_codex1SwitchBtn, "ReLoginAction");
        SetLocalizationKey(_codex1LogoutBtn, "LogoutAction");
        var codex1Actions = CreateActionStrip(_codex1SwitchBtn, _codex1LogoutBtn);
        codex1Rows.Controls.Add(MakeRowControl(_codex1StatusBadge, codex1Actions));
        codex1Rows.Controls.Add(MakeRow("DisplayNicknameRow", _codex1Label));

        // Monitor Card 2 — Sky-blue badge ② (ultra-clean 2 rows!)
        FlowLayoutPanel codex2Rows = CreateSection(
            _codexAccountsPanel, "CodexAccount2Section",
            badgeText: "2", badgeColor: Codex2Accent, accentStripe: Codex2Accent);
        _codex2StatusBadge.Font = _uiFontBold;
        SetLocalizationKey(_codex2SwitchBtn, "LoginAccount2Action");
        SetLocalizationKey(_codex2LogoutBtn, "LogoutAction");
        var codex2Actions = CreateActionStrip(_codex2SwitchBtn, _codex2LogoutBtn);
        codex2Rows.Controls.Add(MakeRowControl(_codex2StatusBadge, codex2Actions));
        codex2Rows.Controls.Add(MakeRow("DisplayNicknameRow", _codex2Label));

        // Panel 1: Antigravity
        _agyAccountsPanel = new BufferedFlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        content.Controls.Add(_agyAccountsPanel);

        FlowLayoutPanel statusRows = CreateSection(_agyAccountsPanel, "AgyStatusSection");
        _agyActiveStatusLabel.Margin = Padding.Empty;
        _agyActiveStatusLabel.Font = _uiFontBold;
        SetLocalizationKey(_refreshAgyStatusBtn, "RefreshStatusAction");
        SetLocalizationKey(_detectChromeBtn, "DetectChromeAction");
        var statusBtnStrip = CreateActionStrip(_refreshAgyStatusBtn, _detectChromeBtn);
        statusRows.Controls.Add(MakeRowControl(_agyActiveStatusLabel, statusBtnStrip));

        FlowLayoutPanel acct1Rows = CreateSection(
            _agyAccountsPanel, "AgyAccount1Section",
            badgeText: "1", badgeColor: Agy1Accent, accentStripe: Agy1Accent);
        _agy1StatusBadge.Font = _uiFontBold;
        _agy1SwitchBtn.Padding = new Padding(14, 5, 14, 5);
        SetLocalizationKey(_agy1SwitchBtn, "SwitchToAccountAction");
        acct1Rows.Controls.Add(MakeRowControl(_agy1StatusBadge, _agy1SwitchBtn));
        acct1Rows.Controls.Add(MakeRow("AccountLabelRow", _agy1Label));
        acct1Rows.Controls.Add(MakeRow("AccountEmailRow", _agy1Email));
        acct1Rows.Controls.Add(MakeRow("AccountChromeRow", _agy1ChromeProfile));

        FlowLayoutPanel acct2Rows = CreateSection(
            _agyAccountsPanel, "AgyAccount2Section",
            badgeText: "2", badgeColor: Agy2Accent, accentStripe: Agy2Accent);
        _agy2StatusBadge.Font = _uiFontBold;
        _agy2SwitchBtn.Padding = new Padding(14, 5, 14, 5);
        SetLocalizationKey(_agy2SwitchBtn, "SwitchToAccountAction");
        acct2Rows.Controls.Add(MakeRowControl(_agy2StatusBadge, _agy2SwitchBtn));
        acct2Rows.Controls.Add(MakeRow("AccountLabelRow", _agy2Label));
        acct2Rows.Controls.Add(MakeRow("AccountEmailRow", _agy2Email));
        acct2Rows.Controls.Add(MakeRow("AccountChromeRow", _agy2ChromeProfile));

        // Collapsible Advanced CLI Paths section (collapsed by default!)
        FlowLayoutPanel cliRows = CreateSection(
            content, "CliPathsSection",
            collapsible: true, collapsedByDefault: true, out _cliAdvancedSection);
        cliRows.Controls.Add(MakeRow("CodexExecutable", _codexPath));
        cliRows.Controls.Add(MakeRow("AgyExecutable", _agyPath));

        _codexAccountsPanel.Visible = _accountsPlatformIndex == 0;
        _agyAccountsPanel.Visible = _accountsPlatformIndex == 1;
        RefreshChromeProfileCombosUi();
        RefreshAccountStatusVisuals();
    }

    private static FlowLayoutPanel CreateActionStrip(SettingsButton primary, SettingsButton secondary)
    {
        primary.MinimumSize = new Size(76, 34);
        primary.Padding = new Padding(14, 5, 14, 5);
        secondary.MinimumSize = new Size(64, 34);
        secondary.Padding = new Padding(12, 5, 12, 5);
        secondary.Margin = new Padding(8, 0, 0, 0);
        var strip = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Margin = Padding.Empty
        };
        strip.Controls.AddRange([primary, secondary]);
        return strip;
    }

    private void StartAsyncChromeProfileLoad()
    {
        if (_chromeProfilesLoaded) return;
        _chromeProfilesLoaded = true;
        _ = Task.Run(() =>
        {
            IReadOnlyList<ChromeProfileInfo> detected = ChromeProfileDetector.DetectProfiles();
            if (IsDisposed) return;
            try
            {
                BeginInvoke(() =>
                {
                    if (IsDisposed) return;
                    _chromeProfiles = detected;
                    AutoFillChromeProfilesIfBlank();
                    RefreshChromeProfileCombosUi();
                    _loadingControls = true;
                    try
                    {
                        SelectChromeProfileCombo(_agy1ChromeProfile, _draft.AntigravityAccount1.ChromeProfileDir);
                        SelectChromeProfileCombo(_agy2ChromeProfile, _draft.AntigravityAccount2.ChromeProfileDir);
                    }
                    finally { _loadingControls = false; }
                });
            }
            catch { }
        });
    }

    private void RefreshChromeProfileCombosUi()
    {
        string defaultItem = L("默认浏览器（不指定 Profile）", "Default browser");
        string[] labels = [defaultItem, .. _chromeProfiles.Select(p => p.FriendlyLabel)];
        ReplaceItems(_agy1ChromeProfile, labels);
        ReplaceItems(_agy2ChromeProfile, labels);
    }

    internal void SelectAccountsPlatform(int index)
    {
        _accountsPlatformIndex = index == 1 ? 1 : 0;
        _codexAccountsPanel.Visible = _accountsPlatformIndex == 0;
        _agyAccountsPanel.Visible = _accountsPlatformIndex == 1;
        RefreshAccountStatusVisuals();
        _tabLayoutCache.Remove(_accountsTab);
        ResizeAllTabs(refreshPreview: false, force: true);
        if (_accountsTab.Controls.Count > 0 && _accountsTab.Controls[0] is SettingsScrollHost host)
        {
            host.RefreshLayout(force: true);
            host.ResetScroll();
        }
    }

    private void BuildDisplayTab(FlowLayoutPanel content)
    {
        FlowLayoutPanel previewSection = CreateSection(content, "PreviewTitle");
        _displayPreview = new AppearancePreview(_draft);
        previewSection.Controls.Add(_displayPreview);

        FlowLayoutPanel sourceRows = CreateSection(content, "DataSourcesSection");
        _sourceSectionRows = sourceRows;
        _enableCodex.Text = "";
        _showActivityPanel.Text = "";
        _enableCodexAccount2.Text = "";
        _enableAntigravity.Text = "";
        _showAgyGemini.Text = "";
        _showAgyClaude.Text = "";
        _enableAgyAccount2.Text = "";
        _showAgy2Gemini.Text = "";
        _showAgy2Claude.Text = "";
        _enableSystemMetrics.Text = "";

        sourceRows.Controls.Add(MakeRow("SourceCodex", _enableCodex));
        _activityRow = MakeRow("SourceCodexActivity", _showActivityPanel, indent: 18);
        _codex2Row = MakeRow("SourceCodexAccount2", _enableCodexAccount2, indent: 18);
        sourceRows.Controls.Add(_activityRow);
        sourceRows.Controls.Add(_codex2Row);

        sourceRows.Controls.Add(MakeRow("SourceAntigravity", _enableAntigravity));
        _agy1GeminiRow = MakeRow("SourceAgyGemini", _showAgyGemini, indent: 18);
        _agy1ClaudeRow = MakeRow("SourceAgyClaude", _showAgyClaude, indent: 18);
        _agy2ToggleRow = MakeRow("SourceAgyAccount2", _enableAgyAccount2, indent: 18);
        _agy2GeminiRow = MakeRow("SourceAgy2Gemini", _showAgy2Gemini, indent: 32);
        _agy2ClaudeRow = MakeRow("SourceAgy2Claude", _showAgy2Claude, indent: 32);
        sourceRows.Controls.Add(_agy1GeminiRow);
        sourceRows.Controls.Add(_agy1ClaudeRow);
        sourceRows.Controls.Add(_agy2ToggleRow);
        sourceRows.Controls.Add(_agy2GeminiRow);
        sourceRows.Controls.Add(_agy2ClaudeRow);

        // Claude Code UI toggle pruned (keeps model property intact for config compatibility)
        sourceRows.Controls.Add(MakeRow("SourceSystem", _enableSystemMetrics));

        FlowLayoutPanel layoutRows = CreateSection(content, "LayoutOptionsSection");
        _layoutMode.Items.AddRange(LayoutModeNames());
        _percentageMode.Items.AddRange([T("RemainingPercent"), T("UsedPercent")]);
        _resetTimeDisplayMode.Items.AddRange(ResetTimeDisplayModeNames());
        _globalPresentation.Items.AddRange([T("PercentAndBar"), T("PercentOnly"), T("BarOnly")]);

        layoutRows.Controls.Add(MakeRow("LayoutModeLabel", _layoutMode));
        layoutRows.Controls.Add(MakeRow("DisplayBasis", _percentageMode));
        layoutRows.Controls.Add(MakeRow("ResetTime", _resetTimeDisplayMode));
        layoutRows.Controls.Add(MakeRow("Presentation", _globalPresentation));

        FlowLayoutPanel orderRows = CreateSection(content, "OrderSection");
        _orderHintLabel = new Label { AutoSize = true, Margin = new Padding(0, 0, 0, 10) };
        SetLocalizationKey(_orderHintLabel, "OrderHint");
        orderRows.Controls.Add(_orderHintLabel);

        _orderList = new DraggableOrderList { Width = 580 };
        _orderList.OrderChanged += OnOrderListChanged;
        orderRows.Controls.Add(_orderList);
    }

    private void BuildGeneralTab(FlowLayoutPanel content)
    {
        FlowLayoutPanel sysRows = CreateSection(content, "SystemSection");
        _showCompactBar.Text = "";
        _startWithWindows.Text = "";
        _language.Items.AddRange(["English", "한국어", "简体中文", "日本語", "繁體中文"]);
        sysRows.Controls.Add(MakeRow("ShowCompactBar", _showCompactBar));
        sysRows.Controls.Add(MakeRow("StartWithWindows", _startWithWindows));
        sysRows.Controls.Add(MakeRow("Language", _language));
        sysRows.Controls.Add(MakeRow("RefreshSeconds", _refreshSeconds));

        FlowLayoutPanel notifRows = CreateSection(content, "NotificationsSection");
        _notifSectionRows = notifRows;
        _quotaNotifications.Text = "";
        _quietHours.Text = "";
        notifRows.Controls.Add(MakeRow("QuotaNotifications", _quotaNotifications));
        _notif5hRow = MakeRow("FiveHourNotificationThreshold", _fiveHourNotificationPercent, indent: 18);
        _notifWkRow = MakeRow("WeeklyNotificationThreshold", _weeklyNotificationPercent, indent: 18);
        _quietHoursRow = MakeRow("QuietHours", _quietHours, indent: 18);
        _quietStartRow = MakeRow("QuietHoursStart", _quietHoursStart, indent: 32);
        _quietEndRow = MakeRow("QuietHoursEnd", _quietHoursEnd, indent: 32);
        notifRows.Controls.AddRange([_notif5hRow, _notifWkRow, _quietHoursRow, _quietStartRow, _quietEndRow]);
    }

    private void BuildAboutTab(FlowLayoutPanel content)
    {
        FlowLayoutPanel aboutRows = CreateSection(content, "About");

        // Header strip: App Icon + Title + Version Pill
        var header = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Margin = new Padding(0, 4, 0, 14)
        };
        var iconBox = new PictureBox
        {
            Image = _aboutIconBitmap,
            SizeMode = PictureBoxSizeMode.Zoom,
            Size = new Size(46, 46),
            Margin = new Padding(0, 0, 14, 0)
        };
        var titleStack = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Margin = new Padding(0, 1, 0, 0)
        };
        _aboutTitle.Font = _uiFontTitle;
        _versionPill = new Label
        {
            AutoSize = true,
            Text = $"v{UpdateService.CurrentVersion.ToString(3)}",
            Font = _uiFontSmall,
            Padding = new Padding(8, 2, 8, 2),
            Margin = new Padding(0, 5, 0, 0)
        };
        titleStack.Controls.AddRange([_aboutTitle, _versionPill]);
        header.Controls.AddRange([iconBox, titleStack]);
        aboutRows.Controls.Add(header);

        _aboutDescription.Margin = new Padding(0, 0, 0, 14);
        _authorLabel.Margin = new Padding(0, 0, 0, 6);
        _licenseLabel.Margin = new Padding(0, 0, 0, 6);
        _repositoryLink.Margin = new Padding(0, 6, 0, 6);
        _thanksLink.Margin = new Padding(0, 2, 0, 14);

        aboutRows.Controls.AddRange([_aboutDescription, _authorLabel, _licenseLabel, _repositoryLink, _thanksLink]);

        var toolsRow = new FlowLayoutPanel
        {
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = true,
            Margin = new Padding(0, 4, 0, 0)
        };
        _diagnosticsButton.Padding = new Padding(14, 6, 14, 6);
        toolsRow.Controls.Add(_diagnosticsButton);
        aboutRows.Controls.Add(toolsRow);
        aboutRows.Controls.Add(_managementStatus);
    }

    private void LoadValuesFromDraft()
    {
        _loadingControls = true;
        try
        {
            _showCompactBar.Checked = _draft.ShowCompactBar;
            _startWithWindows.Checked = _draft.StartWithWindows;
            _language.SelectedIndex = Math.Clamp((int)_draft.Language, 0, 4);
            _refreshSeconds.Value = Math.Clamp(_draft.RefreshIntervalSeconds, 30, 1800);
            _quotaNotifications.Checked = _draft.EnableQuotaNotifications;
            _fiveHourNotificationPercent.Value = _draft.NotificationPercent(PanelId.FiveHour);
            _weeklyNotificationPercent.Value = _draft.NotificationPercent(PanelId.Weekly);
            _quietHours.Checked = _draft.QuietHoursEnabled;
            _quietHoursStart.Value = Math.Clamp(_draft.QuietHoursStart, 0, 23);
            _quietHoursEnd.Value = Math.Clamp(_draft.QuietHoursEnd, 0, 23);
            _codexPath.Text = _draft.CodexExecutable;
            _agyPath.Text = _draft.AgyExecutable;

            _enableCodex.Checked = _draft.EnableCodex;
            _showActivityPanel.Checked = _draft.ShowActivityPanel;
            _enableCodexAccount2.Checked = _draft.CodexAccount2.Enabled;
            _codex1Label.Text = _draft.CodexAccount1.Label;
            _codex2Label.Text = _draft.CodexAccount2.Label;
            _enableAntigravity.Checked = _draft.EnableAntigravity;
            _showAgyGemini.Checked = _draft.AntigravityAccount1.ShowGemini;
            _showAgyClaude.Checked = _draft.AntigravityAccount1.ShowClaude;
            _enableAgyAccount2.Checked = _draft.AntigravityAccount2.Enabled;
            _showAgy2Gemini.Checked = _draft.AntigravityAccount2.ShowGemini;
            _showAgy2Claude.Checked = _draft.AntigravityAccount2.ShowClaude;
            _agy1Label.Text = _draft.AntigravityAccount1.Label;
            _agy1Email.Text = _draft.AntigravityAccount1.Email;
            SelectChromeProfileCombo(_agy1ChromeProfile, _draft.AntigravityAccount1.ChromeProfileDir);
            _agy2Label.Text = _draft.AntigravityAccount2.Label;
            _agy2Email.Text = _draft.AntigravityAccount2.Email;
            SelectChromeProfileCombo(_agy2ChromeProfile, _draft.AntigravityAccount2.ChromeProfileDir);
            _enableSystemMetrics.Checked = _draft.EnableSystemMetrics;
            _layoutMode.SelectedIndex = Math.Clamp((int)_draft.LayoutMode, 0, 1);
            _percentageMode.SelectedIndex = _draft.PercentageMode == PercentageMode.Remaining ? 0 : 1;
            _resetTimeDisplayMode.SelectedIndex = Math.Clamp((int)_draft.ResetTimeDisplayMode, 0, 3);
            _globalPresentation.SelectedIndex = _draft.GlobalPresentation switch
            {
                MetricPresentation.PercentOnly => 1,
                MetricPresentation.BarOnly => 2,
                _ => 0
            };

            _codexPalette.SelectedIndex = PaletteIndex(_draft.CodexPalette);
            _compactBarStyle.SelectedIndex = StyleIndex(_draft.CompactBarStyle);
            int scale = Math.Clamp(_draft.CompactBarScalePercent, 50, 200);
            _compactBarScale.Value = scale;
            _compactBarScaleSlider.Value = scale;
            _transparentBg.Checked = _draft.TransparentBackground;

            UpdateDependentControls();
            RefreshOrderList();
            RefreshMetricColorVisibility();
            foreach (Action refresh in _refreshDraftEditors)
                refresh();
        }
        finally
        {
            _loadingControls = false;
        }
    }

    private void WireEvents(Button save)
    {
        save.Click += (_, _) => SaveAndClose();
        _previewTimer.Tick += (_, _) => FlushPreview();
        _language.SelectedIndexChanged += (_, _) => ChangeLanguage();

        _showCompactBar.CheckedChanged += (_, _) => { if (!_loadingControls) { _draft.ShowCompactBar = _showCompactBar.Checked; RaisePreview(); } };
        _quotaNotifications.CheckedChanged += (_, _) => { if (!_loadingControls) UpdateDependentControls(); };
        _quietHours.CheckedChanged += (_, _) => { if (!_loadingControls) UpdateDependentControls(); };

        _enableCodex.CheckedChanged += (_, _) => OnSourceChanged(() => _draft.EnableCodex = _enableCodex.Checked);
        _showActivityPanel.CheckedChanged += (_, _) => OnSourceChanged(() => _draft.ShowActivityPanel = _showActivityPanel.Checked);
        _enableCodexAccount2.CheckedChanged += (_, _) => OnSourceChanged(() => _draft.CodexAccount2.Enabled = _enableCodexAccount2.Checked);
        _codex1Label.TextChanged += (_, _) => { if (!_loadingControls) { _draft.CodexAccount1.Label = _codex1Label.Text.Trim(); RefreshOrderList(); RaisePreview(); } };
        _codex2Label.TextChanged += (_, _) => { if (!_loadingControls) { _draft.CodexAccount2.Label = _codex2Label.Text.Trim(); RefreshOrderList(); RaisePreview(); } };
        _refreshCodexDesktopBtn.Click += (_, _) => RefreshCodexStatusRequested?.Invoke(this, EventArgs.Empty);
        _codexDesktopSlot1PrimaryBtn.Click += (_, _) => OnDesktopSlotPrimaryClick(1);
        _codexDesktopSlot1SecondaryBtn.Click += (_, _) => OnDesktopSlotSecondaryClick(1);
        _codexDesktopSlot2PrimaryBtn.Click += (_, _) => OnDesktopSlotPrimaryClick(2);
        _codexDesktopSlot2SecondaryBtn.Click += (_, _) => OnDesktopSlotSecondaryClick(2);
        _codex1SwitchBtn.Click += (_, _) => { SyncAccountTextFieldsToDraft(); SwitchCodexAccountRequested?.Invoke(1); };
        _codex1LogoutBtn.Click += (_, _) => LogoutCodexAccountRequested?.Invoke(1);
        _codex2SwitchBtn.Click += (_, _) => { SyncAccountTextFieldsToDraft(); SwitchCodexAccountRequested?.Invoke(2); };
        _codex2LogoutBtn.Click += (_, _) => LogoutCodexAccountRequested?.Invoke(2);

        _enableAntigravity.CheckedChanged += (_, _) => OnSourceChanged(() => _draft.EnableAntigravity = _enableAntigravity.Checked);
        _showAgyGemini.CheckedChanged += (_, _) => OnSourceChanged(() =>
        {
            _draft.AntigravityAccount1.ShowGemini = _showAgyGemini.Checked;
            _draft.ShowAntigravityGemini = _showAgyGemini.Checked;
        });
        _showAgyClaude.CheckedChanged += (_, _) => OnSourceChanged(() =>
        {
            _draft.AntigravityAccount1.ShowClaude = _showAgyClaude.Checked;
            _draft.ShowAntigravityClaude = _showAgyClaude.Checked;
        });
        _enableAgyAccount2.CheckedChanged += (_, _) => OnSourceChanged(() => _draft.AntigravityAccount2.Enabled = _enableAgyAccount2.Checked);
        _showAgy2Gemini.CheckedChanged += (_, _) => OnSourceChanged(() => _draft.AntigravityAccount2.ShowGemini = _showAgy2Gemini.Checked);
        _showAgy2Claude.CheckedChanged += (_, _) => OnSourceChanged(() => _draft.AntigravityAccount2.ShowClaude = _showAgy2Claude.Checked);
        _agy1Label.TextChanged += (_, _) => { if (!_loadingControls) { _draft.AntigravityAccount1.Label = _agy1Label.Text.Trim(); RefreshOrderList(); RaisePreview(); } };
        _agy1Email.TextChanged += (_, _) => { if (!_loadingControls) { _draft.AntigravityAccount1.Email = _agy1Email.Text.Trim(); RefreshAccountStatusVisuals(); } };
        _agy2Label.TextChanged += (_, _) => { if (!_loadingControls) { _draft.AntigravityAccount2.Label = _agy2Label.Text.Trim(); RefreshOrderList(); RaisePreview(); } };
        _agy2Email.TextChanged += (_, _) => { if (!_loadingControls) { _draft.AntigravityAccount2.Email = _agy2Email.Text.Trim(); RefreshAccountStatusVisuals(); } };
        _agy1ChromeProfile.SelectedIndexChanged += (_, _) => OnChromeProfileComboChanged(_agy1ChromeProfile, _draft.AntigravityAccount1, _agy1Label, _agy1Email);
        _agy2ChromeProfile.SelectedIndexChanged += (_, _) => OnChromeProfileComboChanged(_agy2ChromeProfile, _draft.AntigravityAccount2, _agy2Label, _agy2Email);
        _refreshAgyStatusBtn.Click += (_, _) => RefreshAntigravityStatusRequested?.Invoke(this, EventArgs.Empty);
        _detectChromeBtn.Click += (_, _) =>
        {
            _chromeProfiles = ChromeProfileDetector.DetectProfiles();
            RefreshChromeProfileCombosUi();
            ApplyDetectedChromeProfiles(overwriteExisting: true);
            LoadValuesFromDraft();
            RaisePreview();
        };
        _agy1SwitchBtn.Click += (_, _) => { SyncAccountTextFieldsToDraft(); SwitchAntigravityAccountRequested?.Invoke(1); };
        _agy2SwitchBtn.Click += (_, _) => { SyncAccountTextFieldsToDraft(); SwitchAntigravityAccountRequested?.Invoke(2); };
        _enableSystemMetrics.CheckedChanged += (_, _) => OnSourceChanged(() => _draft.EnableSystemMetrics = _enableSystemMetrics.Checked);

        _layoutMode.SelectedIndexChanged += (_, _) =>
        {
            if (_loadingControls || _updatingLanguage || _layoutMode.SelectedIndex < 0) return;
            _draft.LayoutMode = (BarLayoutMode)Math.Clamp(_layoutMode.SelectedIndex, 0, 1);
            RefreshOrderList();
            RaisePreview();
        };
        _percentageMode.SelectedIndexChanged += (_, _) =>
        {
            if (_loadingControls || _updatingLanguage || _percentageMode.SelectedIndex < 0) return;
            _draft.PercentageMode = _percentageMode.SelectedIndex == 0 ? PercentageMode.Remaining : PercentageMode.Used;
            RaisePreview();
        };
        _resetTimeDisplayMode.SelectedIndexChanged += (_, _) =>
        {
            if (_loadingControls || _updatingLanguage || _resetTimeDisplayMode.SelectedIndex < 0) return;
            _draft.ResetTimeDisplayMode = (ResetTimeDisplayMode)Math.Clamp(_resetTimeDisplayMode.SelectedIndex, 0, 3);
            RaisePreview();
        };
        _globalPresentation.SelectedIndexChanged += (_, _) =>
        {
            if (_loadingControls || _updatingLanguage || _globalPresentation.SelectedIndex < 0) return;
            _draft.GlobalPresentation = _globalPresentation.SelectedIndex switch
            {
                1 => MetricPresentation.PercentOnly,
                2 => MetricPresentation.BarOnly,
                _ => MetricPresentation.PercentAndBar
            };
            RaisePreview();
        };

        _compactBarStyle.SelectedIndexChanged += (_, _) =>
        {
            if (_loadingControls || _updatingLanguage || _compactBarStyle.SelectedIndex < 0) return;
            _draft.CompactBarStyle = StyleValues[_compactBarStyle.SelectedIndex];
            RaisePreview();
        };
        _codexPalette.SelectedIndexChanged += (_, _) =>
        {
            if (_loadingControls || _updatingLanguage || _codexPalette.SelectedIndex < 0) return;
            CodexPalette palette = _availablePalettes[_codexPalette.SelectedIndex];
            ThemeVariant variant = CompactBarPaletteCatalog.Supports(palette, _draft.ThemeVariant)
                ? _draft.ThemeVariant
                : CompactBarPaletteCatalog.DefaultVariant(palette);
            ApplyColorThemeDefaults(_draft, palette, variant);
            LoadValuesFromDraft();
            RaisePreview();
        };
        _compactBarScale.ValueChanged += (_, _) => ChangeCompactBarScale((int)_compactBarScale.Value);
        _compactBarScaleSlider.ValueChanged += (_, _) => ChangeCompactBarScale(_compactBarScaleSlider.Value);
        _transparentBg.CheckedChanged += (_, _) =>
        {
            if (_loadingControls) return;
            _draft.TransparentBackground = _transparentBg.Checked;
            if (!_draft.TransparentBackground && HexColor.ParseOrDefault(_draft.BackgroundColor, Color.Transparent).A < 20)
                _draft.BackgroundColor = CompactBarTheme.DefaultBackground(_draft.CompactBarStyle, _draft.CodexPalette, _draft.ThemeVariant);
            foreach (Action refresh in _refreshDraftEditors) refresh();
            UpdateDependentControls();
            RaisePreview();
        };

        _repositoryLink.LinkClicked += (_, _) => OpenUrl("https://github.com/Yang-Jia-Lin/Codex-Antigrevity-usage-monitor");
        _thanksLink.LinkClicked += (_, _) => OpenUrl("https://github.com/RHPLUSSEUNG/codex-usage-monitor");
        _diagnosticsButton.Click += (_, _) => DiagnosticsRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnSourceChanged(Action mutate)
    {
        if (_loadingControls) return;
        mutate();
        UpdateDependentControls();
        RefreshOrderList();
        RefreshMetricColorVisibility();
        RaisePreview();
    }

    private void UpdateDependentControls()
    {
        // Progressive disclosure: Display tab
        bool codexOn = _enableCodex.Checked;
        bool agyOn = _enableAntigravity.Checked;
        bool agy2On = agyOn && _enableAgyAccount2.Checked;

        _activityRow.Visible = codexOn || agyOn;
        _codex2Row.Visible = codexOn;
        _agy1GeminiRow.Visible = agyOn;
        _agy1ClaudeRow.Visible = agyOn;
        _agy2ToggleRow.Visible = agyOn;
        _agy2GeminiRow.Visible = agy2On;
        _agy2ClaudeRow.Visible = agy2On;

        _codex1SwitchBtn.Enabled = codexOn;
        _codex2SwitchBtn.Enabled = codexOn;
        _agy1SwitchBtn.Enabled = agyOn;
        _agy2SwitchBtn.Enabled = agyOn;

        // Progressive disclosure: General notifications
        bool notifOn = _quotaNotifications.Checked;
        bool quietOn = notifOn && _quietHours.Checked;
        _notif5hRow.Visible = notifOn;
        _notifWkRow.Visible = notifOn;
        _quietHoursRow.Visible = notifOn;
        _quietStartRow.Visible = quietOn;
        _quietEndRow.Visible = quietOn;

        // Progressive disclosure: Appearance background color rows
        bool showBgControls = !_transparentBg.Checked;
        _bgColorRow.Visible = showBgControls;
        _resetBgRow.Visible = showBgControls;

        // Clean up trailing row dividers for all affected sections
        SettingsRow.UpdateSectionRowDividers(_sourceSectionRows);
        SettingsRow.UpdateSectionRowDividers(_notifSectionRows);
        SettingsRow.UpdateSectionRowDividers(_bgSectionRows);

        RefreshActiveScrollHost();
    }

    private void RefreshActiveScrollHost()
    {
        TabPage? activeTab = _tabs.SelectedTab;
        if (activeTab is not null && activeTab.Controls.Count > 0 && activeTab.Controls[0] is SettingsScrollHost host)
            host.RefreshLayout(force: true);
    }

    private void AutoFillChromeProfilesIfBlank()
    {
        if (string.IsNullOrWhiteSpace(_draft.AntigravityAccount1.Email)
            && string.IsNullOrWhiteSpace(_draft.AntigravityAccount1.ChromeProfileDir)
            && _chromeProfiles.Count > 0)
        {
            ApplyDetectedChromeProfiles(overwriteExisting: false);
        }
    }

    private void ApplyDetectedChromeProfiles(bool overwriteExisting)
    {
        if (_chromeProfiles.Count >= 1 && (overwriteExisting || string.IsNullOrWhiteSpace(_draft.AntigravityAccount1.ChromeProfileDir)))
        {
            ChromeProfileInfo p1 = _chromeProfiles[0];
            _draft.AntigravityAccount1.ChromeProfileDir = p1.Directory;
            if (overwriteExisting || string.IsNullOrWhiteSpace(_draft.AntigravityAccount1.Email))
                _draft.AntigravityAccount1.Email = p1.Email;
            if (overwriteExisting || string.IsNullOrWhiteSpace(_draft.AntigravityAccount1.Label) || _draft.AntigravityAccount1.Label == "账号 1")
                _draft.AntigravityAccount1.Label = p1.DisplayName;
        }
        if (_chromeProfiles.Count >= 2 && (overwriteExisting || string.IsNullOrWhiteSpace(_draft.AntigravityAccount2.ChromeProfileDir)))
        {
            ChromeProfileInfo p2 = _chromeProfiles[1];
            _draft.AntigravityAccount2.ChromeProfileDir = p2.Directory;
            if (overwriteExisting || string.IsNullOrWhiteSpace(_draft.AntigravityAccount2.Email))
                _draft.AntigravityAccount2.Email = p2.Email;
            if (overwriteExisting || string.IsNullOrWhiteSpace(_draft.AntigravityAccount2.Label) || _draft.AntigravityAccount2.Label == "账号 2")
                _draft.AntigravityAccount2.Label = p2.DisplayName;
        }
    }

    private void SelectChromeProfileCombo(SettingsComboBox combo, string profileDir)
    {
        if (string.IsNullOrWhiteSpace(profileDir)) { combo.SelectedIndex = 0; return; }
        for (int i = 0; i < _chromeProfiles.Count; i++)
        {
            if (string.Equals(_chromeProfiles[i].Directory, profileDir, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedIndex = i + 1;
                return;
            }
        }
        combo.SelectedIndex = 0;
    }

    private void OnChromeProfileComboChanged(SettingsComboBox combo, AntigravityAccountConfig target, SettingsTextBox labelBox, SettingsTextBox emailBox)
    {
        if (_loadingControls || _updatingLanguage || combo.SelectedIndex < 0) return;
        if (combo.SelectedIndex == 0) { target.ChromeProfileDir = ""; return; }
        int idx = combo.SelectedIndex - 1;
        if (idx >= 0 && idx < _chromeProfiles.Count)
        {
            ChromeProfileInfo p = _chromeProfiles[idx];
            target.ChromeProfileDir = p.Directory;
            if (string.IsNullOrWhiteSpace(emailBox.Text) && !string.IsNullOrWhiteSpace(p.Email))
            {
                emailBox.Text = p.Email;
                target.Email = p.Email;
            }
            if ((string.IsNullOrWhiteSpace(labelBox.Text) || labelBox.Text is "账号 1" or "账号 2") && !string.IsNullOrWhiteSpace(p.DisplayName))
            {
                labelBox.Text = p.DisplayName;
                target.Label = p.DisplayName;
            }
        }
    }

    private void SyncAccountTextFieldsToDraft()
    {
        _draft.CodexAccount1.Label = _codex1Label.Text.Trim();
        _draft.CodexAccount2.Label = _codex2Label.Text.Trim();
        _draft.AntigravityAccount1.Label = _agy1Label.Text.Trim();
        _draft.AntigravityAccount1.Email = _agy1Email.Text.Trim();
        _draft.AntigravityAccount2.Label = _agy2Label.Text.Trim();
        _draft.AntigravityAccount2.Email = _agy2Email.Text.Trim();
        _draft.ShowAntigravityGemini = _draft.AntigravityAccount1.ShowGemini;
        _draft.ShowAntigravityClaude = _draft.AntigravityAccount1.ShowClaude;
    }

    private void RefreshOrderList()
    {
        bool zh = _displayLanguage is AppLanguage.ChineseSimplified or AppLanguage.ChineseTraditional;
        bool dualCodex = _draft.HasTwoCodexAccountsEnabled();
        string c1 = _draft.CodexAccount1.DisplayName(1);
        string c2 = _draft.CodexAccount2.DisplayName(2);
        bool dual = _draft.HasTwoAntigravityAccountsEnabled();
        string a1 = _draft.AntigravityAccount1.DisplayName(1);
        string a2 = _draft.AntigravityAccount2.DisplayName(2);

        if (_draft.LayoutMode == BarLayoutMode.TwoRowGrouped)
        {
            var entries = new List<OrderEntry>();
            foreach (DisplayGroupId group in AppSettings.NormalizeGroupOrder(_draft.GroupOrder))
            {
                if (!_draft.IsGroupEnabled(group)) continue;
                entries.Add(group switch
                {
                    DisplayGroupId.Codex => new(group, dualCodex ? $"ChatGPT ① ({c1})" : "ChatGPT (Codex CLI)", CompactBarRenderer.ProviderKind.ChatGpt, HexColor.ParseOrDefault(_draft.FiveHour.FillColor, Color.MediumAquamarine)),
                    DisplayGroupId.Codex2 => new(group, $"ChatGPT ② ({c2})", CompactBarRenderer.ProviderKind.ChatGpt2, HexColor.ParseOrDefault(_draft.Codex2FiveHour.FillColor, Color.Turquoise)),
                    DisplayGroupId.Gemini => new(group, dual ? $"Gemini ① ({a1})" : "Gemini (Antigravity)", CompactBarRenderer.ProviderKind.Gemini, HexColor.ParseOrDefault(_draft.GeminiFiveHour.FillColor, Color.CornflowerBlue)),
                    DisplayGroupId.Claude => new(group, dual ? $"Claude ① ({a1})" : "Claude (Antigravity)", CompactBarRenderer.ProviderKind.Claude, HexColor.ParseOrDefault(_draft.ClaudeFiveHour.FillColor, Color.Coral)),
                    DisplayGroupId.Gemini2 => new(group, $"Gemini ② ({a2})", CompactBarRenderer.ProviderKind.Gemini2, HexColor.ParseOrDefault(_draft.Gemini2FiveHour.FillColor, Color.DeepSkyBlue)),
                    DisplayGroupId.Claude2 => new(group, $"Claude ② ({a2})", CompactBarRenderer.ProviderKind.Claude2, HexColor.ParseOrDefault(_draft.Claude2FiveHour.FillColor, Color.HotPink)),
                    DisplayGroupId.ClaudeCode => new(group, "Claude Code", CompactBarRenderer.ProviderKind.ClaudeCode, HexColor.ParseOrDefault(_draft.ClaudeCodeFiveHour.FillColor, Color.MediumOrchid)),
                    _ => new(group, zh ? "系统资源 (CPU / RAM)" : "System (CPU / RAM)", CompactBarRenderer.ProviderKind.System, HexColor.ParseOrDefault(_draft.Cpu.FillColor, Color.MediumSeaGreen))
                });
            }
            _orderList.SetItems(entries);
        }
        else
        {
            var entries = new List<OrderEntry>();
            foreach (DisplayItemId item in AppSettings.NormalizeItemOrder(_draft.ItemOrder))
            {
                if (!_draft.IsItemEnabled(item)) continue;
                entries.Add(new(item, ItemDisplayName(item), ItemProvider(item),
                    HexColor.ParseOrDefault(_draft.MetricFor(item).FillColor, Color.CornflowerBlue)));
            }
            _orderList.SetItems(entries);
        }
    }

    private void OnOrderListChanged(IReadOnlyList<object> orderedVisibleKeys)
    {
        if (_draft.LayoutMode == BarLayoutMode.TwoRowGrouped)
        {
            var visible = orderedVisibleKeys.OfType<DisplayGroupId>().ToList();
            var hidden = AppSettings.NormalizeGroupOrder(_draft.GroupOrder).Where(g => !visible.Contains(g));
            _draft.GroupOrder = visible.Concat(hidden).ToArray();
        }
        else
        {
            var visible = orderedVisibleKeys.OfType<DisplayItemId>().ToList();
            var hidden = AppSettings.NormalizeItemOrder(_draft.ItemOrder).Where(i => !visible.Contains(i));
            _draft.ItemOrder = visible.Concat(hidden).ToArray();
        }
        RaisePreview();
    }

    private void RefreshMetricColorVisibility()
    {
        foreach (var (item, row) in _metricColorRows)
            row.Visible = _draft.IsItemEnabled(item);
        SettingsRow.UpdateSectionRowDividers(_metricColorSectionRows);
    }

    private void SaveAndClose()
    {
        foreach (SettingsNumericUpDown numeric in new[]
        {
            _fiveHourNotificationPercent, _weeklyNotificationPercent, _compactBarScale,
            _refreshSeconds, _quietHoursStart, _quietHoursEnd
        })
            numeric.CommitPendingEdit();

        _draft.ShowCompactBar = _showCompactBar.Checked;
        _draft.StartWithWindows = _startWithWindows.Checked;
        _draft.Language = (AppLanguage)Math.Max(0, _language.SelectedIndex);
        _draft.RefreshIntervalSeconds = (int)_refreshSeconds.Value;
        _draft.EnableQuotaNotifications = _quotaNotifications.Checked;
        _draft.FiveHourNotificationPercent = (int)_fiveHourNotificationPercent.Value;
        _draft.WeeklyNotificationPercent = (int)_weeklyNotificationPercent.Value;
        _draft.QuotaNotificationPercent = _draft.FiveHourNotificationPercent;
        _draft.QuietHoursEnabled = _quietHours.Checked;
        _draft.QuietHoursStart = (int)_quietHoursStart.Value;
        _draft.QuietHoursEnd = (int)_quietHoursEnd.Value;
        _draft.CodexExecutable = string.IsNullOrWhiteSpace(_codexPath.Text) ? "codex" : _codexPath.Text.Trim();
        _draft.AgyExecutable = string.IsNullOrWhiteSpace(_agyPath.Text) ? "agy" : _agyPath.Text.Trim();
        SyncAccountTextFieldsToDraft();
        _draft.CompactBarScalePercent = (int)_compactBarScale.Value;
        _draft.SettingsUiZoomPercent = _uiZoomPercent;
        if (WindowState == FormWindowState.Normal)
        {
            _draft.SettingsWindowWidth = ClientSize.Width;
            _draft.SettingsWindowHeight = ClientSize.Height;
        }
        DialogResult = DialogResult.OK;
        Close();
    }

    private void ChangeLanguage()
    {
        if (_updatingLanguage || _loadingControls || _language.SelectedIndex < 0) return;
        _draft.Language = (AppLanguage)_language.SelectedIndex;
        _displayLanguage = _draft.Language;
        ApplyLanguage();
    }

    private void ApplyLanguage()
    {
        _updatingLanguage = true;
        try
        {
            Text = L("AI Usage Monitor 设置", "AI Usage Monitor Settings");
            _accountsTab.Text = L("账号", "Accounts");
            _displayTab.Text = L("显示", "Display");
            _appearanceTab.Text = T("AppearanceTab");
            _generalTab.Text = T("GeneralTab");
            _aboutTab.Text = T("AboutTab");
            ApplyLocalizedText(this);

            if (_codexDesktopSection is not null)
                _codexDesktopSection.BadgeText = L("桌面", "APP");

            ReplaceItems(_layoutMode, LayoutModeNames());
            ReplaceItems(_percentageMode, T("RemainingPercent"), T("UsedPercent"));
            ReplaceItems(_resetTimeDisplayMode, ResetTimeDisplayModeNames());
            ReplaceItems(_globalPresentation, T("PercentAndBar"), T("PercentOnly"), T("BarOnly"));
            ReplaceItems(_compactBarStyle, StyleNames());
            ReplaceItems(_codexPalette, PaletteNames());
            RefreshChromeProfileCombosUi();

            foreach (Action update in _colorButtonUpdates) update();
            UpdateAboutText();
            RefreshAccountStatusVisuals();
            RefreshOrderList();
            foreach (var card in _modeCards) card.Invalidate();
            _tabs.Invalidate();
            _tabLayoutCache.Clear();
            ResizeAllTabs(refreshPreview: true, force: true);
        }
        finally
        {
            _updatingLanguage = false;
        }
    }

    private void UpdateAboutText()
    {
        _aboutDescription.Text = L(
            "轻量级 Windows 多平台 AI 额度与系统监控悬浮条，支持 Codex (ChatGPT)、Antigravity (Gemini / Claude) 与系统 CPU / 内存监控，以及共享 ~/.codex 桌面端一键切号。",
            "A lightweight Windows floating monitor for Codex (ChatGPT), Antigravity (Gemini / Claude), CPU/RAM usage, and shared-data Codex Desktop account switching.");
        _versionPill.Text = $"v{UpdateService.CurrentVersion.ToString(3)}";
        _authorLabel.Text = Localization.Format(_displayLanguage, "AuthorLabel", "jialin");
        _repositoryLink.Text = "GitHub: https://github.com/Yang-Jia-Lin/Codex-Antigrevity-usage-monitor";
        _thanksLink.Text = L(
            "致谢：基于 RHPLUSSEUNG/codex-usage-monitor 开源项目改造",
            "Credits: Based on RHPLUSSEUNG/codex-usage-monitor");
        _licenseLabel.Text = Localization.Format(_displayLanguage, "LicenseLabel", "MIT");
        _diagnosticsButton.Text = T("CopyDiagnostics");
    }

    public void SetManagementState(bool checkingUpdate, bool installingUpdate, Version? availableUpdateVersion, bool canUninstall) { }
    public void ShowManagementMessage(string localizationKey) => _managementStatus.Text = T(localizationKey);

    internal void UpdatePreviewData(UsageSnapshot snapshot, SystemUsageSnapshot systemUsage)
    {
        _displayPreview.Snapshot = snapshot;
        _displayPreview.SystemUsage = systemUsage;
        _appearancePreview.Snapshot = snapshot;
        _appearancePreview.SystemUsage = systemUsage;
        if (Visible) RefreshAllPreviews(immediate: false);
    }

    public void UpdateActiveAntigravityEmail(string? email, bool checking = false)
    {
        if (IsDisposed) return;
        void Apply()
        {
            _activeAntigravityEmail = string.IsNullOrWhiteSpace(email) ? null : email.Trim();
            _checkingAntigravityStatus = checking;
            _refreshAgyStatusBtn.Enabled = !checking;
            RefreshAccountStatusVisuals();
        }
        if (IsHandleCreated && InvokeRequired) { try { BeginInvoke(Apply); } catch { } return; }
        Apply();
    }

    internal string GetChromeProfileFriendlyLabel(string profileDir)
    {
        if (string.IsNullOrWhiteSpace(profileDir)) return L("默认浏览器", "Default browser");
        ChromeProfileInfo? match = _chromeProfiles.FirstOrDefault(p =>
            string.Equals(p.Directory, profileDir, StringComparison.OrdinalIgnoreCase));
        return match?.FriendlyLabel ?? profileDir;
    }

    public void UpdateCodexDesktopStatus(string? activeEmail, string? activePlan, CodexDesktopVaultStatus vault, bool busy = false)
    {
        if (IsDisposed) return;
        void Apply()
        {
            _desktopCodexEmail = string.IsNullOrWhiteSpace(activeEmail) ? null : activeEmail.Trim();
            _desktopCodexPlanType = string.IsNullOrWhiteSpace(activePlan) ? null : activePlan.Trim();
            _desktopVaultStatus = vault;
            _desktopCodexBusy = busy;
            _refreshCodexDesktopBtn.Enabled = !busy;
            RefreshAccountStatusVisuals();
        }
        if (IsHandleCreated && InvokeRequired) { try { BeginInvoke(Apply); } catch { } return; }
        Apply();
    }

    private void OnDesktopSlotPrimaryClick(int slot)
    {
        CodexDesktopSlotInfo info = slot == 2 ? _desktopVaultStatus.Slot2 : _desktopVaultStatus.Slot1;
        bool isCurrent = info.HasSnapshot
            && !string.IsNullOrWhiteSpace(_desktopCodexEmail)
            && !string.IsNullOrWhiteSpace(info.Email)
            && string.Equals(_desktopCodexEmail.Trim(), info.Email.Trim(), StringComparison.OrdinalIgnoreCase);

        if (isCurrent) CaptureCodexDesktopRequested?.Invoke(slot);
        else SwitchCodexDesktopRequested?.Invoke(slot);
    }

    private void OnDesktopSlotSecondaryClick(int slot)
    {
        CodexDesktopSlotInfo info = slot == 2 ? _desktopVaultStatus.Slot2 : _desktopVaultStatus.Slot1;
        if (info.HasSnapshot) RebindCodexDesktopRequested?.Invoke(slot);
        else CaptureCodexDesktopRequested?.Invoke(slot);
    }

    public void UpdateCodexAccountsStatus(
        string? email1, string? plan1, bool signedIn1,
        string? email2, string? plan2, bool signedIn2,
        bool checking = false)
    {
        if (IsDisposed) return;
        void Apply()
        {
            _activeCodexEmail = string.IsNullOrWhiteSpace(email1) ? null : email1.Trim();
            _activeCodexPlanType = string.IsNullOrWhiteSpace(plan1) ? null : plan1.Trim();
            _codex1SignedIn = signedIn1;
            _secondaryCodexEmail = string.IsNullOrWhiteSpace(email2) ? null : email2.Trim();
            _secondaryCodexPlanType = string.IsNullOrWhiteSpace(plan2) ? null : plan2.Trim();
            _codex2SignedIn = signedIn2;
            _refreshCodexDesktopBtn.Enabled = !checking && !_desktopCodexBusy;
            RefreshAccountStatusVisuals();
        }
        if (IsHandleCreated && InvokeRequired) { try { BeginInvoke(Apply); } catch { } return; }
        Apply();
    }

    private void RefreshAccountStatusVisuals()
    {
        bool isLight = CompactBarTheme.IsLight(AppearanceTheme.Resolve(_draft).ThemeVariant);
        Color activeGreen = isLight ? Color.FromArgb(22, 163, 74) : Color.FromArgb(74, 222, 128);
        Color warnAmber = isLight ? Color.FromArgb(217, 119, 6) : Color.FromArgb(251, 191, 36);
        Color muted = SettingsPaint.Blend(BackColor, ForeColor, 0.56f);
        Color accentText = (0.299 * _currentAccent.R + 0.587 * _currentAccent.G + 0.114 * _currentAccent.B) >= 150
            ? Color.FromArgb(18, 22, 28)
            : Color.White;

        // Segmented platform tab buttons styling (zero Font allocations!)
        void StyleSegment(SettingsButton btn, bool selected)
        {
            btn.IsPrimary = selected;
            btn.BackColor = selected ? _currentAccent : _accountsSegmentTrack.BackColor;
            btn.ForeColor = selected ? accentText : SettingsPaint.Blend(BackColor, ForeColor, .75f);
            btn.Accent = selected ? _currentForeground : _currentAccent;
            btn.Font = selected ? _uiFontBold : _uiFont;
            btn.Invalidate();
        }
        StyleSegment(_accountsCodexTabBtn, _accountsPlatformIndex == 0);
        StyleSegment(_accountsAgyTabBtn, _accountsPlatformIndex == 1);

        // Codex Desktop shared-data switcher card
        _codexDesktopHintLabel.ForeColor = muted;
        _codexMonitorGroupLabel.ForeColor = muted;
        if (_desktopCodexBusy)
        {
            _codexDesktopActiveLabel.Text = L("○ 正在处理 Codex 桌面端账号…", "○ Updating Codex Desktop account…");
            _codexDesktopActiveLabel.ForeColor = muted;
        }
        else if (!string.IsNullOrWhiteSpace(_desktopCodexEmail))
        {
            string planPart = string.IsNullOrWhiteSpace(_desktopCodexPlanType)
                ? ""
                : $" ({char.ToUpperInvariant(_desktopCodexPlanType[0])}{_desktopCodexPlanType[1..]})";
            _codexDesktopActiveLabel.Text = L($"● 当前桌面端：{_desktopCodexEmail}{planPart}", $"● Desktop active: {_desktopCodexEmail}{planPart}");
            _codexDesktopActiveLabel.ForeColor = activeGreen;
        }
        else
        {
            _codexDesktopActiveLabel.Text = L("○ 桌面端未登录（~/.codex）", "○ Desktop signed out (~/.codex)");
            _codexDesktopActiveLabel.ForeColor = muted;
        }

        void ApplyDesktopSlot(int slot, Label label, SettingsButton primaryBtn, SettingsButton secondaryBtn, CodexDesktopSlotInfo info)
        {
            bool isCurrent = info.HasSnapshot
                && !string.IsNullOrWhiteSpace(_desktopCodexEmail)
                && !string.IsNullOrWhiteSpace(info.Email)
                && string.Equals(_desktopCodexEmail.Trim(), info.Email.Trim(), StringComparison.OrdinalIgnoreCase);

            bool desktopMatchesOtherSlot = false;
            if (!info.HasSnapshot && !string.IsNullOrWhiteSpace(_desktopCodexEmail))
            {
                CodexDesktopSlotInfo other = slot == 2 ? _desktopVaultStatus.Slot1 : _desktopVaultStatus.Slot2;
                desktopMatchesOtherSlot = other.HasSnapshot
                    && !string.IsNullOrWhiteSpace(other.Email)
                    && string.Equals(_desktopCodexEmail.Trim(), other.Email.Trim(), StringComparison.OrdinalIgnoreCase);
            }

            if (isCurrent)
            {
                label.Text = L($"● 槽位 {slot} · {info.Email}", $"● Slot {slot} · {info.Email}");
                label.ForeColor = activeGreen;
                primaryBtn.IsPrimary = false;
                primaryBtn.Text = L("更新快照", "Refresh");
                primaryBtn.BackColor = _currentEditorBg;
                primaryBtn.ForeColor = _currentForeground;
                primaryBtn.Accent = _currentAccent;
                secondaryBtn.IsPrimary = false;
                secondaryBtn.Text = L("重绑", "Rebind");
                secondaryBtn.Visible = true;
            }
            else if (info.HasSnapshot)
            {
                string who = !string.IsNullOrWhiteSpace(info.Email) ? info.Email! : L("已保存快照", "Saved");
                label.Text = L($"○ 槽位 {slot} · {who}", $"○ Slot {slot} · {who}");
                label.ForeColor = _currentForeground;
                primaryBtn.IsPrimary = true;
                primaryBtn.Text = L("切换并重启", "Switch");
                primaryBtn.BackColor = _currentAccent;
                primaryBtn.ForeColor = accentText;
                primaryBtn.Accent = _currentForeground;
                secondaryBtn.IsPrimary = false;
                secondaryBtn.Text = L("重绑", "Rebind");
                secondaryBtn.Visible = true;
            }
            else
            {
                label.Text = L($"○ 槽位 {slot} · 未绑定快照", $"○ Slot {slot} · Not bound");
                label.ForeColor = muted;
                primaryBtn.IsPrimary = false;
                primaryBtn.Text = L("登录并绑定", "Bind");
                primaryBtn.BackColor = _currentEditorBg;
                primaryBtn.ForeColor = _currentForeground;
                primaryBtn.Accent = _currentAccent;
                bool canCaptureCurrent = !string.IsNullOrWhiteSpace(_desktopCodexEmail) && !desktopMatchesOtherSlot;
                secondaryBtn.IsPrimary = canCaptureCurrent;
                secondaryBtn.Text = L("保存当前登录", "Save current");
                secondaryBtn.BackColor = _currentAccent;
                secondaryBtn.ForeColor = accentText;
                secondaryBtn.Accent = _currentForeground;
                secondaryBtn.Visible = canCaptureCurrent;
            }
            if (secondaryBtn.Visible && info.HasSnapshot)
            {
                secondaryBtn.BackColor = _currentEditorBg;
                secondaryBtn.ForeColor = _currentForeground;
                secondaryBtn.Accent = _currentAccent;
            }
            primaryBtn.Enabled = !_desktopCodexBusy;
            secondaryBtn.Enabled = !_desktopCodexBusy;
            primaryBtn.Invalidate();
            secondaryBtn.Invalidate();
        }
        ApplyDesktopSlot(1, _codexDesktopSlot1Label, _codexDesktopSlot1PrimaryBtn, _codexDesktopSlot1SecondaryBtn, _desktopVaultStatus.Slot1);
        ApplyDesktopSlot(2, _codexDesktopSlot2Label, _codexDesktopSlot2PrimaryBtn, _codexDesktopSlot2SecondaryBtn, _desktopVaultStatus.Slot2);

        // Duplicate monitor email banner (only visible when needed!)
        bool duplicateCodexEmail = _codex1SignedIn
            && _codex2SignedIn
            && !string.IsNullOrWhiteSpace(_activeCodexEmail)
            && !string.IsNullOrWhiteSpace(_secondaryCodexEmail)
            && string.Equals(_activeCodexEmail.Trim(), _secondaryCodexEmail.Trim(), StringComparison.OrdinalIgnoreCase);

        _codexDuplicateWarnLabel.Visible = duplicateCodexEmail;
        if (duplicateCodexEmail)
        {
            _codexDuplicateWarnLabel.Text = L(
                "⚠ 两个监控槽位登录了同一账号，请重登其中一个",
                "⚠ Both monitor slots share one account — re-login one");
            _codexDuplicateWarnLabel.ForeColor = warnAmber;
        }

        void ApplyCodexSlot(int slot, Label badge, SettingsButton loginBtn, SettingsButton logoutBtn, bool signedIn, string? email, string? planType)
        {
            string homeHint = slot == 2 ? "~/.codex-2" : "~/.codex-1";
            string planPart = string.IsNullOrWhiteSpace(planType)
                ? ""
                : $" ({char.ToUpperInvariant(planType[0])}{planType[1..]})";
            if (signedIn)
            {
                string dupPart = duplicateCodexEmail ? L(" · ⚠ 重号", " · ⚠ Dup") : "";
                badge.Text = !string.IsNullOrWhiteSpace(email)
                    ? $"● {email}{planPart}{dupPart}"
                    : L($"● 在线（{homeHint}）", $"● Live ({homeHint})");
                badge.ForeColor = duplicateCodexEmail ? warnAmber : activeGreen;
                loginBtn.IsPrimary = false;
                loginBtn.Text = L("重新登录", "Re-login");
                loginBtn.BackColor = _currentEditorBg;
                loginBtn.ForeColor = _currentForeground;
                loginBtn.Accent = _currentAccent;
                logoutBtn.Enabled = true;
            }
            else
            {
                badge.Text = L($"○ 未登录（{homeHint}）", $"○ Signed out ({homeHint})");
                badge.ForeColor = muted;
                loginBtn.IsPrimary = true;
                loginBtn.Text = L($"登录账号 {slot}", $"Sign in #{slot}");
                loginBtn.BackColor = _currentAccent;
                loginBtn.ForeColor = accentText;
                loginBtn.Accent = _currentForeground;
                logoutBtn.Enabled = false;
            }
            loginBtn.Invalidate();
            logoutBtn.Invalidate();
        }
        ApplyCodexSlot(1, _codex1StatusBadge, _codex1SwitchBtn, _codex1LogoutBtn, _codex1SignedIn, _activeCodexEmail, _activeCodexPlanType);
        ApplyCodexSlot(2, _codex2StatusBadge, _codex2SwitchBtn, _codex2LogoutBtn, _codex2SignedIn, _secondaryCodexEmail, _secondaryCodexPlanType);

        // Antigravity active status bar
        if (_checkingAntigravityStatus)
        {
            _agyActiveStatusLabel.Text = L("○ 正在检测当前登录状态…", "○ Checking sign-in status…");
            _agyActiveStatusLabel.ForeColor = muted;
        }
        else if (!string.IsNullOrWhiteSpace(_activeAntigravityEmail))
        {
            _agyActiveStatusLabel.Text = L($"● 当前活跃：{_activeAntigravityEmail}", $"● Active: {_activeAntigravityEmail}");
            _agyActiveStatusLabel.ForeColor = activeGreen;
        }
        else
        {
            _agyActiveStatusLabel.Text = L("○ 未检测到登录邮箱", "○ Not signed in");
            _agyActiveStatusLabel.ForeColor = muted;
        }

        void ApplySlot(Label badge, SettingsButton switchBtn, string slotEmail, string? activeEmail)
        {
            bool isActive = !string.IsNullOrWhiteSpace(activeEmail)
                && !string.IsNullOrWhiteSpace(slotEmail)
                && string.Equals(activeEmail.Trim(), slotEmail.Trim(), StringComparison.OrdinalIgnoreCase);

            if (isActive)
            {
                badge.Text = L("● 当前活跃", "● Active");
                badge.ForeColor = activeGreen;
                switchBtn.IsPrimary = false;
                switchBtn.Text = L("重新授权", "Re-auth");
                switchBtn.BackColor = _currentEditorBg;
                switchBtn.ForeColor = _currentForeground;
                switchBtn.Accent = _currentAccent;
            }
            else
            {
                badge.Text = L("○ 备用（缓存推演）", "○ Standby (cached)");
                badge.ForeColor = muted;
                switchBtn.IsPrimary = true;
                switchBtn.Text = L("切换到此账号", "Switch account");
                switchBtn.BackColor = _currentAccent;
                switchBtn.ForeColor = accentText;
                switchBtn.Accent = _currentForeground;
            }
            switchBtn.Invalidate();
        }
        ApplySlot(_agy1StatusBadge, _agy1SwitchBtn, _draft.AntigravityAccount1.Email, _activeAntigravityEmail);
        ApplySlot(_agy2StatusBadge, _agy2SwitchBtn, _draft.AntigravityAccount2.Email, _activeAntigravityEmail);
    }

    private string UiFontFamilyName() =>
        _displayLanguage is AppLanguage.ChineseSimplified or AppLanguage.ChineseTraditional
            ? "Microsoft YaHei UI"
            : "Segoe UI";

    internal void PrepareForFirstShow() { }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        Screen screen = Screen.FromPoint(Cursor.Position);
        Rectangle area = screen.WorkingArea;
        Size = new Size(Math.Min(Width, area.Width - 24), Math.Min(Height, area.Height - 24));
        Location = new Point(
            area.Left + Math.Max(0, (area.Width - Width) / 2),
            area.Top + Math.Max(0, (area.Height - Height) / 2));
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Enter)
        {
            SettingsNumericUpDown? numeric = new[]
            {
                _fiveHourNotificationPercent, _weeklyNotificationPercent, _compactBarScale,
                _refreshSeconds, _quietHoursStart, _quietHoursEnd
            }.FirstOrDefault(control => control.ContainsFocus);
            if (numeric is not null) { numeric.CommitPendingEdit(); return true; }
        }
        if (keyData is (Keys.Control | Keys.Oemplus) or (Keys.Control | Keys.Add)) { StepUiZoom(10); return true; }
        if (keyData is (Keys.Control | Keys.OemMinus) or (Keys.Control | Keys.Subtract)) { StepUiZoom(-10); return true; }
        if (keyData is (Keys.Control | Keys.D0) or (Keys.Control | Keys.NumPad0)) { ApplyUiZoom(100); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if ((ModifierKeys & Keys.Control) != 0)
        {
            StepUiZoom(Math.Sign(e.Delta) * 10);
            return;
        }
        base.OnMouseWheel(e);
    }

    private void StepUiZoom(int delta)
    {
        int next = ((_uiZoomPercent + delta + 5) / 10) * 10;
        ApplyUiZoom(Math.Clamp(next, 75, 150));
    }

    private void ApplyUiZoom(int percent)
    {
        int clamped = Math.Clamp(percent, 75, 150);
        _uiZoomPercent = clamped;
        _draft.SettingsUiZoomPercent = clamped;
        float z = clamped / 100f;

        SuspendLayout();
        try
        {
            InitCachedFonts(z);
            Font = _uiFont;
            foreach (TabPage tab in _tabs.TabPages)
                tab.Font = _uiFont;

            _aboutTitle.Font = _uiFontTitle;
            _versionPill.Font = _uiFontSmall;
            _codexDesktopActiveLabel.Font = _uiFontBold;
            _codexDesktopSlot1Label.Font = _uiFont;
            _codexDesktopSlot2Label.Font = _uiFont;
            _codexDesktopHintLabel.Font = _uiFontSmall;
            _codexMonitorGroupLabel.Font = _uiFontGroupHeader;
            _codexDuplicateWarnLabel.Font = _uiFontBold;
            _codex1StatusBadge.Font = _uiFontBold;
            _codex2StatusBadge.Font = _uiFontBold;
            _agyActiveStatusLabel.Font = _uiFontBold;
            _agy1StatusBadge.Font = _uiFontBold;
            _agy2StatusBadge.Font = _uiFontBold;
            _accountsCodexTabBtn.Font = _accountsPlatformIndex == 0 ? _uiFontBold : _uiFont;
            _accountsAgyTabBtn.Font = _accountsPlatformIndex == 1 ? _uiFontBold : _uiFont;

            if (_accountsSegmentTrack is not null)
                _accountsSegmentTrack.Height = Math.Max(38, (int)Math.Round(46 * z));
            _tabs.ItemSize = new Size(Math.Max(38, (int)Math.Round(46 * z)), Math.Max(124, (int)Math.Round(152 * z)));

            int rowH = Math.Max(44, (int)Math.Round(54 * z));
            foreach (SettingsRow row in _responsiveRows)
                row.Height = rowH;

            int comboW = Math.Max(160, (int)Math.Round(235 * z));
            _language.Width = comboW;
            _layoutMode.Width = comboW;
            _percentageMode.Width = comboW;
            _resetTimeDisplayMode.Width = comboW;
            _globalPresentation.Width = comboW;
            _codexPalette.Width = comboW;
            _compactBarStyle.Width = comboW;
            _codexPalette.ItemHeight = Math.Max(28, (int)Math.Round(34 * z));

            int tbH = Math.Max(30, (int)Math.Round(36 * z));
            foreach (SettingsTextBox tb in new[] { _codex1Label, _codex2Label, _agy1Label, _agy1Email, _agy2Label, _agy2Email, _codexPath, _agyPath })
                tb.Height = tbH;

            if (_modesPanel is not null)
            {
                _modesPanel.Height = Math.Max(92, (int)Math.Round(116 * z));
                foreach (Button card in _modeCards)
                    card.Height = Math.Max(84, (int)Math.Round(108 * z));
            }
            _orderList?.SetZoom(z);
            RefreshAccountStatusVisuals();
        }
        finally
        {
            ResumeLayout(performLayout: true);
        }

        _tabLayoutCache.Clear();
        ResizeAllTabs(refreshPreview: true, force: true);
    }

    private TabPage CreateTab()
    {
        var tab = new TabPage { Padding = Padding.Empty, AutoScroll = false };
        var scrollHost = new SettingsScrollHost { Dock = DockStyle.Fill };
        scrollHost.ZoomWheelRequested += dir => StepUiZoom(dir * 10);
        tab.Controls.Add(scrollHost);
        tab.SizeChanged += (_, _) => ResizeAllTabs(refreshPreview: false);
        _tabRows[tab] = [];
        _tabSections[tab] = [];
        return tab;
    }

    private FlowLayoutPanel CreateTabContent(TabPage tab)
    {
        var content = new BufferedFlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Padding = new Padding(22, 18, 22, 22),
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false
        };
        ((SettingsScrollHost)tab.Controls[0]).SetContent(content);
        _tabContents.Add(content);
        return content;
    }

    private FlowLayoutPanel CreateSection(FlowLayoutPanel parent, string titleKey) =>
        CreateSection(parent, titleKey, badgeText: null, badgeColor: Color.Empty, accentStripe: Color.Empty,
            collapsible: false, collapsedByDefault: false, out _);

    private FlowLayoutPanel CreateSection(FlowLayoutPanel parent, string titleKey,
        string? badgeText, Color badgeColor, Color accentStripe) =>
        CreateSection(parent, titleKey, badgeText, badgeColor, accentStripe,
            collapsible: false, collapsedByDefault: false, out _);

    private FlowLayoutPanel CreateSection(FlowLayoutPanel parent, string titleKey,
        string? badgeText, Color badgeColor, Color accentStripe, out SettingsSection sectionOut) =>
        CreateSection(parent, titleKey, badgeText, badgeColor, accentStripe,
            collapsible: false, collapsedByDefault: false, out sectionOut);

    private FlowLayoutPanel CreateSection(FlowLayoutPanel parent, string titleKey,
        bool collapsible, bool collapsedByDefault, out SettingsSection sectionOut) =>
        CreateSection(parent, titleKey, badgeText: null, badgeColor: Color.Empty, accentStripe: Color.Empty,
            collapsible, collapsedByDefault, out sectionOut);

    private FlowLayoutPanel CreateSection(
        FlowLayoutPanel parent,
        string titleKey,
        string? badgeText,
        Color badgeColor,
        Color accentStripe,
        bool collapsible,
        bool collapsedByDefault,
        out SettingsSection sectionOut)
    {
        var section = new SettingsSection
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BadgeText = badgeText,
            BadgeBackColor = badgeColor,
            AccentStripeColor = accentStripe,
            Collapsible = collapsible,
            Padding = new Padding(20, 20, 20, 12),
            Margin = new Padding(0, 0, 0, 14)
        };
        SetLocalizationKey(section, titleKey);
        var rows = new BufferedFlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Dock = DockStyle.Top
        };
        section.Controls.Add(rows);
        if (collapsedByDefault)
            section.Collapsed = true;
        section.CollapsedChanged += (_, _) =>
        {
            if (_buildingTab is not null) return;
            _tabLayoutCache.Remove(_tabs.SelectedTab!);
            ResizeAllTabs(refreshPreview: false, force: true);
        };
        parent.Controls.Add(section);
        _responsiveSections.Add(section);
        if (_buildingTab is not null && _tabSections.TryGetValue(_buildingTab, out var list))
            list.Add(section);
        sectionOut = section;
        return rows;
    }

    private Control MakeRow(string labelKey, Control editor, int indent = 0)
    {
        var label = new Label { AutoSize = true, Anchor = AnchorStyles.Left };
        SetLocalizationKey(label, labelKey);
        return MakeRowControl(label, editor, indent);
    }

    private Control MakeRowControl(Control label, Control editor, int indent = 0)
    {
        var row = new SettingsRow { Width = 600 };
        row.Controls.Add(label);
        row.Controls.Add(editor);
        editor.Margin = Padding.Empty;
        void Arrange()
        {
            int editorX = Math.Max(indent, row.Width - editor.Width);
            if (label is Label lbl && lbl.AutoEllipsis)
                lbl.MaximumSize = new Size(Math.Max(80, editorX - indent - 16), 0);
            label.Location = new Point(indent, (row.Height - label.Height) / 2);
            editor.Location = new Point(editorX, (row.Height - editor.Height) / 2);
        }
        row.SizeChanged += (_, _) => Arrange();
        editor.SizeChanged += (_, _) => Arrange();
        label.SizeChanged += (_, _) => Arrange();
        Arrange();
        _responsiveRows.Add(row);
        if (_buildingTab is not null && _tabRows.TryGetValue(_buildingTab, out var list))
            list.Add(row);
        return row;
    }

    private void ResizeAllTabs(bool refreshPreview = true, bool force = false)
    {
        TabPage? activeTab = _tabs.SelectedTab;
        if (_resizingTabs || activeTab is null) return;
        int hostWidth = activeTab.ClientSize.Width;
        if (hostWidth < 180) return;

        bool sizeUnchanged = !force
            && _tabLayoutCache.TryGetValue(activeTab, out var cached)
            && cached.Width == hostWidth
            && cached.Zoom == _uiZoomPercent;
        if (sizeUnchanged)
        {
            if (refreshPreview)
                RefreshAllPreviews(immediate: false);
            return;
        }

        _resizingTabs = true;
        activeTab.SuspendLayout();
        try
        {
            float z = _uiZoomPercent / 100f;
            int maxCard = (int)Math.Round(1040 * z);
            int available = Math.Min(maxCard, Math.Max(320, hostWidth - 62));
            int inner = Math.Max(260, available - 42);

            if (_tabRows.TryGetValue(activeTab, out var tabRows))
                foreach (SettingsRow row in tabRows) row.Width = inner;
            if (_tabSections.TryGetValue(activeTab, out var tabSections))
            {
                foreach (GroupBox section in tabSections)
                {
                    section.MinimumSize = new Size(available, 0);
                    section.MaximumSize = new Size(available, 0);
                    section.Width = available;
                    if (section.Controls.Count > 0)
                    {
                        section.Controls[0].MaximumSize = new Size(inner, 0);
                        section.Controls[0].Width = inner;
                        SettingsRow.UpdateSectionRowDividers(section.Controls[0]);
                    }
                    if (section is SettingsSection ss && ss.Collapsed)
                        ss.Height = ss.HeaderHitHeight;
                }
            }

            if (activeTab == _appearanceTab && _modesPanel is not null)
            {
                _modesPanel.Width = inner;
                foreach (Button card in _modeCards) card.Width = Math.Max(76, inner / 3 - card.Margin.Horizontal);
            }
            if (activeTab == _displayTab)
            {
                if (_displayPreview is not null) _displayPreview.Width = inner;
                if (_orderList is not null) _orderList.Width = inner;
            }
            if (activeTab == _appearanceTab && _appearancePreview is not null)
                _appearancePreview.Width = inner;
            if (activeTab == _aboutTab)
                _aboutDescription.MaximumSize = new Size(inner, 0);
            if (activeTab == _accountsTab)
            {
                if (_accountsSegmentTrack is not null) _accountsSegmentTrack.Width = available;
                if (_codexAccountsPanel is not null)
                {
                    _codexAccountsPanel.MaximumSize = new Size(available, 0);
                    _codexAccountsPanel.Width = available;
                }
                if (_agyAccountsPanel is not null)
                {
                    _agyAccountsPanel.MaximumSize = new Size(available, 0);
                    _agyAccountsPanel.Width = available;
                }
                int fieldW = Math.Clamp(inner - 170, 160, 420);
                _codexPath.Width = fieldW;
                _agyPath.Width = fieldW;
                _codex1Label.Width = fieldW;
                _codex2Label.Width = fieldW;
                _agy1Label.Width = fieldW;
                _agy1Email.Width = fieldW;
                _agy2Label.Width = fieldW;
                _agy2Email.Width = fieldW;
                _agy1ChromeProfile.Width = fieldW;
                _agy2ChromeProfile.Width = fieldW;
            }

            _tabLayoutCache[activeTab] = (hostWidth, _uiZoomPercent);
            if (refreshPreview)
                RefreshAllPreviews(immediate: force);
            if (activeTab.Controls.Count > 0 && activeTab.Controls[0] is SettingsScrollHost scrollHost)
                scrollHost.RefreshLayout(force: true);
        }
        finally
        {
            activeTab.ResumeLayout(performLayout: true);
            _resizingTabs = false;
        }
    }

    private void RefreshAllPreviews(bool immediate = false)
    {
        if (_tabs.SelectedTab == _displayTab)
            _displayPreview?.RefreshPreview(immediate);
        else if (_tabs.SelectedTab == _appearanceTab)
            _appearancePreview?.RefreshPreview(immediate);
    }

    private void RaisePreview()
    {
        RefreshAppearance();
        _pendingPreview = _draft.Copy();
        if (!_previewTimer.Enabled) _previewTimer.Start();
    }

    private void FlushPreview()
    {
        _previewTimer.Stop();
        AppSettings? preview = _pendingPreview;
        _pendingPreview = null;
        if (preview is not null) PreviewChanged?.Invoke(preview);
    }

    private void ChangeCompactBarScale(int value)
    {
        if (_loadingControls) return;
        int scale = Math.Clamp(value, 50, 200);
        _loadingControls = true;
        try { _compactBarScale.Value = scale; _compactBarScaleSlider.Value = scale; }
        finally { _loadingControls = false; }
        _draft.CompactBarScalePercent = scale;
        RaisePreview();
    }

    internal static void ApplyColorThemeDefaults(AppSettings settings, CodexPalette palette, ThemeVariant theme, bool preserveMetricFillColors = false)
    {
        settings.CodexPalette = palette;
        settings.ThemeVariant = theme;
        if (!settings.TransparentBackground)
            settings.BackgroundColor = CompactBarTheme.DefaultBackground(settings.CompactBarStyle, palette, theme);
        string fill = CompactBarTheme.DefaultFill(palette, theme);
        string track = CompactBarTheme.DefaultTrack(palette, theme);
        if (!preserveMetricFillColors && palette == CodexPalette.Codex)
        {
            AppSettings.ApplyDefaultMetricColors(settings);
            foreach (MetricSettings metric in settings.AllMetrics())
                metric.TrackColor = track;
            return;
        }
        foreach (MetricSettings metric in settings.AllMetrics())
        {
            metric.LabelColor = "";
            metric.PercentColor = "";
            metric.ResetTimeColor = "";
            if (!preserveMetricFillColors)
                metric.FillColor = fill;
            metric.TrackColor = track;
        }
    }

    internal static bool IsThemeDefaultBackground(string background, string themeDefault) =>
        HexColor.TryParse(background, out Color backgroundColor)
        && HexColor.TryParse(themeDefault, out Color defaultColor)
        && backgroundColor.ToArgb() == defaultColor.ToArgb();

    internal static void ScrollParent(Control control, MouseEventArgs e)
    {
        if (e is HandledMouseEventArgs handled) handled.Handled = true;
        if ((ModifierKeys & Keys.Control) != 0 && control.FindForm() is SettingsForm form)
        {
            form.StepUiZoom(Math.Sign(e.Delta) * 10);
            return;
        }
        Control? current = control.Parent;
        while (current is not null && current is not SettingsScrollHost) current = current.Parent;
        if (current is SettingsScrollHost scrollHost)
            scrollHost.ScrollBy(-Math.Sign(e.Delta) * Math.Max(1, SystemInformation.MouseWheelScrollLines) * 20);
    }

    private string L(string zhText, string enText) =>
        _displayLanguage is AppLanguage.ChineseSimplified or AppLanguage.ChineseTraditional ? zhText : enText;

    private string T(string key) => key switch
    {
        "SystemSection" => L("系统", "System"),
        "CliPathsSection" => L("高级设置 · CLI 路径", "Advanced · CLI Paths"),
        "AgyExecutable" => L("Antigravity CLI (agy)", "Antigravity CLI (agy)"),
        "DataSourcesSection" => L("数据源与监控项", "Sources & Metrics"),
        "SourceCodex" => L("Codex CLI（ChatGPT 5H / WK）", "Codex CLI (ChatGPT 5H / WK)"),
        "SourceCodexActivity" => L("显示实时运行状态圆点（Codex / Gemini）", "Show live activity dots (Codex / Gemini)"),
        "SourceCodexAccount2" => L("启用 Codex 账号 2（双号同屏）", "Enable Codex Account 2 (dual bar)"),
        "SourceAntigravity" => L("Antigravity CLI（agy）", "Antigravity CLI (agy)"),
        "SourceAgyGemini" => L("账号 1 · 显示 Gemini（5H / WK）", "Account 1 · Show Gemini (5H / WK)"),
        "SourceAgyClaude" => L("账号 1 · 显示 Claude（5H / WK）", "Account 1 · Show Claude (5H / WK)"),
        "SourceAgyAccount2" => L("启用 Antigravity 账号 2（双号同屏）", "Enable Antigravity Account 2 (dual bar)"),
        "SourceAgy2Gemini" => L("账号 2 · 显示 Gemini（5H / WK）", "Account 2 · Show Gemini (5H / WK)"),
        "SourceAgy2Claude" => L("账号 2 · 显示 Claude（5H / WK）", "Account 2 · Show Claude (5H / WK)"),
        "CodexDesktopSection" => L("Codex 桌面端切号（共享 ~/.codex）", "Codex Desktop Switcher (Shared ~/.codex)"),
        "CodexDesktopHint" => L("唯一 ~/.codex：对话、记忆、技能与配置全共享，与下方监控凭证独立不冲突。", "Single ~/.codex: history, memory, skills & config shared; isolated from monitor tokens."),
        "CodexMonitorGroupHeader" => L("监控后台账号（双独立实时刷新 · 不受桌面切号影响）", "Monitor Accounts (Dual Live Daemons · Independent of Desktop)"),
        "CodexAccount1Section" => L("Codex 账号 1 · ~/.codex-1", "Codex Account 1 · ~/.codex-1"),
        "CodexAccount2Section" => L("Codex 账号 2 · ~/.codex-2", "Codex Account 2 · ~/.codex-2"),
        "DisplayNicknameRow" => L("显示昵称", "Display name"),
        "ReLoginAction" => L("重新登录", "Re-login"),
        "LoginAccount2Action" => L("登录账号 2", "Sign in #2"),
        "LogoutAction" => L("退出登录", "Sign out"),
        "AgyStatusSection" => L("当前 Antigravity 登录状态", "Antigravity Sign-in Status"),
        "AgyAccount1Section" => L("Antigravity 账号 1", "Antigravity Account 1"),
        "AgyAccount2Section" => L("Antigravity 账号 2", "Antigravity Account 2"),
        "RefreshStatusAction" => L("刷新状态", "Refresh"),
        "DetectChromeAction" => L("扫描 Chrome", "Scan Chrome"),
        "AccountLabelRow" => L("显示昵称", "Nickname"),
        "AccountEmailRow" => L("Google 邮箱", "Google Email"),
        "AccountChromeRow" => L("绑定 Chrome 配置", "Chrome Profile"),
        "SwitchToAccountAction" => L("切换到此账号", "Switch account"),
        "SourceSystem" => L("系统资源（CPU / RAM）", "System resources (CPU / RAM)"),
        "LayoutOptionsSection" => L("布局与展示", "Layout & Format"),
        "LayoutModeLabel" => L("排列方式", "Layout mode"),
        "OrderSection" => L("显示顺序", "Display order"),
        "OrderHint" => L("按住条目上下拖动即可调整悬浮条从左到右的显示顺序：", "Drag rows to reorder items from left to right on the bar:"),
        "ThemeAndScaleSection" => L("主题与缩放", "Theme & Scale"),
        "BackgroundAndStyleSection" => L("背景与样式", "Background & Style"),
        "MetricColorsSection" => L("自定义各项目进度条颜色", "Custom Bar Colors"),
        "DefaultColorfulPalette" => L("默认彩色配色", "Default colorful palette"),
        "ResetColorfulAction" => L("恢复彩色", "Restore colorful"),
        "Color_CodexFiveHour" => _draft.HasTwoCodexAccountsEnabled() ? "ChatGPT ① · 5H" : "ChatGPT · 5H",
        "Color_CodexWeekly" => _draft.HasTwoCodexAccountsEnabled() ? "ChatGPT ① · WK" : "ChatGPT · WK",
        "Color_Codex2FiveHour" => "ChatGPT ② · 5H",
        "Color_Codex2Weekly" => "ChatGPT ② · WK",
        "Color_GeminiFiveHour" => "Gemini ① · 5H",
        "Color_GeminiWeekly" => "Gemini ① · WK",
        "Color_ClaudeFiveHour" => "Claude ① · 5H",
        "Color_ClaudeWeekly" => "Claude ① · WK",
        "Color_Gemini2FiveHour" => "Gemini ② · 5H",
        "Color_Gemini2Weekly" => "Gemini ② · WK",
        "Color_Claude2FiveHour" => "Claude ② · 5H",
        "Color_Claude2Weekly" => "Claude ② · WK",
        "Color_Cpu" => "CPU",
        "Color_Ram" => "RAM",
        _ => Localization.Text(_displayLanguage, key)
    };

    private string ItemDisplayName(DisplayItemId item) => item switch
    {
        DisplayItemId.CodexFiveHour => _draft.HasTwoCodexAccountsEnabled() ? "ChatGPT ① · 5H" : "ChatGPT · 5H",
        DisplayItemId.CodexWeekly => _draft.HasTwoCodexAccountsEnabled() ? "ChatGPT ① · WK" : "ChatGPT · WK",
        DisplayItemId.Codex2FiveHour => "ChatGPT ② · 5H",
        DisplayItemId.Codex2Weekly => "ChatGPT ② · WK",
        DisplayItemId.GeminiFiveHour => "Gemini ① · 5H",
        DisplayItemId.GeminiWeekly => "Gemini ① · WK",
        DisplayItemId.ClaudeFiveHour => "Claude ① · 5H",
        DisplayItemId.ClaudeWeekly => "Claude ① · WK",
        DisplayItemId.Gemini2FiveHour => "Gemini ② · 5H",
        DisplayItemId.Gemini2Weekly => "Gemini ② · WK",
        DisplayItemId.Claude2FiveHour => "Claude ② · 5H",
        DisplayItemId.Claude2Weekly => "Claude ② · WK",
        DisplayItemId.ClaudeCodeFiveHour => "Claude Code · 5H",
        DisplayItemId.ClaudeCodeWeekly => "Claude Code · WK",
        DisplayItemId.Cpu => "CPU",
        _ => "RAM"
    };

    private static CompactBarRenderer.ProviderKind ItemProvider(DisplayItemId item) => item switch
    {
        DisplayItemId.CodexFiveHour or DisplayItemId.CodexWeekly => CompactBarRenderer.ProviderKind.ChatGpt,
        DisplayItemId.Codex2FiveHour or DisplayItemId.Codex2Weekly => CompactBarRenderer.ProviderKind.ChatGpt2,
        DisplayItemId.GeminiFiveHour or DisplayItemId.GeminiWeekly => CompactBarRenderer.ProviderKind.Gemini,
        DisplayItemId.ClaudeFiveHour or DisplayItemId.ClaudeWeekly => CompactBarRenderer.ProviderKind.Claude,
        DisplayItemId.Gemini2FiveHour or DisplayItemId.Gemini2Weekly => CompactBarRenderer.ProviderKind.Gemini2,
        DisplayItemId.Claude2FiveHour or DisplayItemId.Claude2Weekly => CompactBarRenderer.ProviderKind.Claude2,
        DisplayItemId.ClaudeCodeFiveHour or DisplayItemId.ClaudeCodeWeekly => CompactBarRenderer.ProviderKind.ClaudeCode,
        _ => CompactBarRenderer.ProviderKind.System
    };

    private string[] LayoutModeNames() =>
        [L("双行分组（两两一列）", "Two-row grouped"), L("单行展开（逐个排开）", "Single-row flat")];

    private string[] ResetTimeDisplayModeNames() =>
        [L("全部显示", "Show all"), L("仅显示 ChatGPT", "ChatGPT only"), L("仅显示 Antigravity", "Antigravity only"), L("不显示（显示 5H/WK）", "Hide (show 5H/WK)")];

    private string[] StyleNames() =>
        [L("经典极简", "Classic"), T("LabelBoxStyle"), T("NeonGlowStyle"), T("GradientStyle")];

    private string[] PaletteNames() =>
        _availablePalettes.Select(CompactBarPaletteCatalog.DisplayName).ToArray();

    private void SetLocalizationKey(Control control, string key)
    {
        control.Tag = key;
        control.Text = T(key);
        control.AccessibleName = control.Text;
    }

    private void ApplyLocalizedText(Control parent)
    {
        foreach (Control control in parent.Controls)
        {
            if (control.Tag is string key && key != "color-swatch")
            {
                control.Text = T(key);
                control.AccessibleName = control.Text;
            }
            if (control is not SettingsTextBox)
                ApplyLocalizedText(control);
        }
    }

    private static void ReplaceItems(SettingsComboBox combo, params string[] items)
    {
        int selectedIndex = combo.SelectedIndex;
        combo.BeginUpdate();
        combo.Items.Clear();
        combo.Items.AddRange(items);
        combo.SelectedIndex = Math.Clamp(selectedIndex, 0, items.Length - 1);
        combo.EndUpdate();
    }

    private static int StyleIndex(CompactBarStyle style)
    {
        int index = Array.IndexOf(StyleValues, AppSettings.NormalizeStyle(style));
        return index < 0 ? 0 : index;
    }

    private int PaletteIndex(CodexPalette palette)
    {
        int index = Array.IndexOf(_availablePalettes, palette);
        return index < 0 ? 0 : index;
    }

    private static SettingsComboBox NewCombo(int width = 180) => new() { Width = width };

    private static void OpenUrl(string url)
    {
        try { _ = Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch { }
    }
}
