using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using CodexUsageMonitor.Models;
using CodexUsageMonitor.Services;
using Microsoft.Win32;

namespace CodexUsageMonitor.UI;

public sealed class UsageMonitorContext : ApplicationContext
{
    private readonly ToolStripMenuItem _statusMenu = new();
    private readonly ToolStripMenuItem _refreshMenu = new();
    private readonly ToolStripMenuItem _showBarMenu = new();
    private readonly ToolStripMenuItem _settingsMenu = new();
    private readonly ToolStripMenuItem _resetPositionMenu = new();
    private readonly ToolStripMenuItem _exitMenu = new();
    private readonly NotifyIcon _trayIcon;
    private readonly CompactBarHost _compactBar;
    private readonly Control _uiDispatcher = new();
    private readonly System.Windows.Forms.Timer _usageTimer;
    private readonly System.Windows.Forms.Timer _systemTimer;
    private readonly System.Windows.Forms.Timer _updateTimer;
    private readonly SystemUsageMonitor _systemMonitor = new();
    private readonly UpdateService _updateService = new();
    private readonly QuotaNotificationTracker _quotaNotifications = new();
    private readonly CodexActivityMonitor _activityMonitor;
    private CodexActivityMonitor _activityMonitorSecondary;
    private readonly CodexActivityMonitor _activityMonitorDesktop;
    private readonly AntigravityActivityMonitor _agyActivityMonitor = new();
    private readonly ResetRefreshGate _resetRefreshGate = new();
    private readonly CancellationTokenSource _lifetimeCancellation = new();
    private CancellationTokenSource? _activeUpdateCancellation;
    private readonly Action? _startupReady;
    private AppSettings _settings;
    private UsageSnapshot _snapshot = UsageSnapshot.Waiting;
    private CodexAccountUsageSnapshot _codexPrimarySnapshot = CodexAccountUsageSnapshot.Empty;
    private CodexAccountUsageSnapshot _codexSecondarySnapshot = CodexAccountUsageSnapshot.Empty;
    private string? _activeCodexEmail;
    private string? _activeCodexPlanType;
    private string? _secondaryCodexEmail;
    private string? _secondaryCodexPlanType;
    private string? _desktopCodexEmail;
    private string? _desktopCodexPlanType;
    private DateTime _desktopAuthWriteTimeUtc = DateTime.MinValue;
    private int _desktopEmailProbeInFlight;
    private bool _switchingDesktopCodex;
    private AntigravityUsageSnapshot _antigravitySnapshot = AntigravityUsageSnapshot.Empty;
    private AntigravityUsageSnapshot _antigravitySecondarySnapshot = AntigravityUsageSnapshot.Empty;
    private string? _activeAntigravityEmail;
    private int _activeAntigravitySlot = 1;
    private ClaudeCodeUsageSnapshot _claudeCodeSnapshot = ClaudeCodeUsageSnapshot.Empty;
    private SystemUsageSnapshot _systemSnapshot = SystemUsageSnapshot.Empty;
    private CodexAppServerClient _client;
    private CodexAppServerClient _clientSecondary;
    private CodexAccountSwitcher _codexSwitcher;
    private readonly CodexDesktopAccountManager _codexDesktopManager = new();
    private readonly CodexCacheStore _codexCacheStore = new();
    private AntigravityUsageClient _agyClient;
    private AntigravityAccountSwitcher _agySwitcher;
    private readonly AntigravityCacheStore _agyCacheStore = new();
    private readonly ClaudeCodeUsageClient _claudeCodeClient = new();
    private UpdateRelease? _availableUpdate;
    private Version? _notifiedUpdateVersion;
    private SettingsForm? _settingsForm;
    private SettingsForm? _preparedSettingsForm;
    private bool _refreshing;
    private bool _switchingAccount;
    private bool _switchingCodexAccount;
    private bool _checkingUpdate;
    private bool _installingUpdate;
    private bool _exiting;
    private bool _startupReadySignaled;
    private bool _sessionLocked;
    private bool _powerSuspended;
    private bool _skippedRefreshWhileAway;
    private bool _agyAuthCircuitOpen;
    private int _agyConsecutiveFailures;
    private long _agyNextAllowedTick;
    private long _agyLastAttemptTick = long.MinValue;
    private long _lastStandbyProjectionTick = long.MinValue;
    private readonly System.Windows.Forms.Timer _resumeTimer = new();
    private DateTimeOffset? _lastSuccessfulRefresh;
    private long _lastActivitySampleTick = long.MinValue;
    private const long IdleAfkThresholdMs = 5 * 60 * 1000;
    private const long AgyMinAutoPollIntervalMs = 120 * 1000;

    public UsageMonitorContext(Action? startupReady = null)
    {
        _startupReady = startupReady;
        SettingsLoadResult settingsLoad = SettingsStore.LoadWithResult();
        _settings = settingsLoad.Settings;
        Localization.CurrentLanguage = _settings.Language;
        _ = Task.Run(Localization.WarmCache);
        _client = new CodexAppServerClient(_settings.CodexExecutable, _settings.CodexAccount1.ResolveCodexHomeDir(1));
        _clientSecondary = new CodexAppServerClient(_settings.CodexExecutable, _settings.CodexAccount2.ResolveCodexHomeDir(2));
        _activityMonitor = new CodexActivityMonitor(Path.Combine(_client.EffectiveCodexHome, "sessions"));
        _activityMonitorSecondary = new CodexActivityMonitor(Path.Combine(_clientSecondary.EffectiveCodexHome, "sessions"));
        _activityMonitorDesktop = new CodexActivityMonitor(Path.Combine(CodexAccountConfig.DefaultSystemCodexHome(), "sessions"));
        _codexSwitcher = new CodexAccountSwitcher(_settings.CodexExecutable);
        _agyClient = new AntigravityUsageClient(_settings.AgyExecutable);
        _agySwitcher = new AntigravityAccountSwitcher(_settings.AgyExecutable);
        HydrateCodexCaches();
        HydrateAntigravityCaches();
        _uiDispatcher.CreateControl();
        _compactBar = new CompactBarHost(PostToUi);
        _compactBar.SettingsRequested += (_, _) => ShowSettings();
        _compactBar.RefreshRequested += async (_, _) => await RefreshAsync(manual: true);
        _compactBar.HideRequested += (_, _) => SetCompactBarVisible(false);
        _compactBar.PositionChanged += position =>
        {
            _settings.WindowPositionX = position.X;
            _settings.WindowPositionY = position.Y;
            SettingsStore.Save(_settings);
        };

        var menu = new ContextMenuStrip();
        _statusMenu.Click += (_, _) => ShowStatus();
        _refreshMenu.Click += async (_, _) => await RefreshAsync(manual: true);
        _showBarMenu.Click += (_, _) => ToggleCompactBar();
        _settingsMenu.Click += (_, _) => ShowSettings();
        _resetPositionMenu.Click += (_, _) => _compactBar.ResetPosition();
        _exitMenu.Click += (_, _) => Exit();
        menu.Items.Add(_statusMenu);
        menu.Items.Add(_refreshMenu);
        menu.Items.Add(_showBarMenu);
        menu.Items.Add(_settingsMenu);
        menu.Items.Add(_resetPositionMenu);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_exitMenu);
        ApplyLanguage();

        _trayIcon = new NotifyIcon
        {
            Visible = true,
            Text = "AI Usage Monitor",
            ContextMenuStrip = menu,
            Icon = TrayIconFactory.LoadAppIcon(32)
        };
        _trayIcon.MouseClick += (_, args) =>
        {
            if (args.Button == MouseButtons.Left)
                ShowStatus();
        };
        _trayIcon.DoubleClick += (_, _) => ShowSettings();
        _trayIcon.BalloonTipClicked += async (_, _) =>
        {
            if (_availableUpdate is not null)
                await InstallUpdateAsync();
        };

        _usageTimer = new System.Windows.Forms.Timer();
        _usageTimer.Tick += async (_, _) => await RefreshAsync(manual: false);
        _systemTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        _systemTimer.Tick += (_, _) => OnSystemTimerTick();
        _resumeTimer.Tick += async (_, _) =>
        {
            _resumeTimer.Stop();
            if (!_exiting && !_sessionLocked && !_powerSuspended)
                await RefreshAsync(manual: false);
        };
        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        _updateTimer = new System.Windows.Forms.Timer
        {
            Interval = (int)TimeSpan.FromHours(6).TotalMilliseconds
        };
        _updateTimer.Tick += async (_, _) => await CheckForUpdatesAsync(showResult: false);
        _systemSnapshot = SystemUsageSnapshot.Empty;
        _systemTimer.Start();
        ApplySettings(startTimer: true);
        ShowSettingsRecovery(settingsLoad);

        _ = RefreshAsync(manual: true);
        _uiDispatcher.BeginInvoke(PrepareSettingsForm);
    }

    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        PostToUi(() =>
        {
            if (_exiting) return;
            switch (e.Reason)
            {
                case SessionSwitchReason.SessionLock:
                case SessionSwitchReason.SessionLogoff:
                case SessionSwitchReason.ConsoleDisconnect:
                case SessionSwitchReason.RemoteDisconnect:
                    _sessionLocked = true;
                    _resumeTimer.Stop();
                    AppLog.Info($"Session paused ({e.Reason}); background polling suspended.");
                    break;
                case SessionSwitchReason.SessionUnlock:
                case SessionSwitchReason.ConsoleConnect:
                case SessionSwitchReason.RemoteConnect:
                    _sessionLocked = false;
                    _skippedRefreshWhileAway = false;
                    AppLog.Info($"Session resumed ({e.Reason}); scheduling refresh after settle delay.");
                    ScheduleResumeRefresh(5000);
                    break;
            }
        });
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        PostToUi(() =>
        {
            if (_exiting) return;
            if (e.Mode == PowerModes.Suspend)
            {
                _powerSuspended = true;
                _resumeTimer.Stop();
                AppLog.Info("System suspending; background polling suspended.");
            }
            else if (e.Mode == PowerModes.Resume)
            {
                _powerSuspended = false;
                _skippedRefreshWhileAway = false;
                AppLog.Info("System resumed; scheduling refresh after network settle delay.");
                ScheduleResumeRefresh(8000);
            }
        });
    }

    private void ScheduleResumeRefresh(int delayMs)
    {
        _resumeTimer.Stop();
        _resumeTimer.Interval = delayMs;
        _resumeTimer.Start();
    }

    private async Task RefreshAsync(bool manual = false)
    {
        if (_refreshing || _switchingAccount || _switchingCodexAccount)
            return;
        if (!manual && (_sessionLocked || _powerSuspended))
        {
            _skippedRefreshWhileAway = true;
            return;
        }
        if (!manual && GetUserIdleMilliseconds() >= IdleAfkThresholdMs)
        {
            _skippedRefreshWhileAway = true;
            return;
        }

        _refreshing = true;
        long nowTick = Environment.TickCount64;
        _resetRefreshGate.RecordRefreshAttempt(nowTick);
        try
        {
            using var codexTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            using var agyTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(18));
            using var ccTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));

            bool wantCodex = _settings.EnableCodex && _settings.CodexAccount1.Enabled;
            bool wantCodex2 = _settings.HasTwoCodexAccountsEnabled();
            bool pollCodex1 = wantCodex && _client.HasStoredCredentials();
            bool pollCodex2 = wantCodex2 && _clientSecondary.HasStoredCredentials();
            bool wantAgy = _settings.HasAnyAntigravityEnabled();
            bool wantCc = _settings.EnableClaudeCode;

            if (manual)
            {
                _agyAuthCircuitOpen = false;
                _agyConsecutiveFailures = 0;
                _agyNextAllowedTick = 0;
            }

            bool runAgy = wantAgy && (manual || (
                !_agyAuthCircuitOpen
                && nowTick >= _agyNextAllowedTick
                && (_agyLastAttemptTick == long.MinValue || nowTick - _agyLastAttemptTick >= AgyMinAutoPollIntervalMs)));

            bool detectEmail = runAgy && (manual || string.IsNullOrWhiteSpace(_activeAntigravityEmail) || _settings.HasTwoAntigravityAccountsEnabled());
            if (runAgy)
                _agyLastAttemptTick = nowTick;

            Task<string?>? agyStatusEmailTask = runAgy && (manual || string.IsNullOrWhiteSpace(_activeAntigravityEmail))
                ? _agySwitcher.TryGetActiveEmailViaStatusAsync(agyTimeout.Token)
                : null;
            Task<UsageSnapshot>? codexTask = pollCodex1
                ? _client.GetUsageAsync(codexTimeout.Token)
                : null;
            Task<UsageSnapshot>? codex2Task = pollCodex2
                ? _clientSecondary.GetUsageAsync(codexTimeout.Token)
                : null;
            Task<AntigravityQueryResult>? agyTask = runAgy
                ? _agyClient.QueryUsageAsync(agyTimeout.Token, detectEmail: detectEmail && agyStatusEmailTask is null)
                : null;
            Task<ClaudeCodeUsageSnapshot> ccTask = wantCc
                ? _claudeCodeClient.GetUsageAsync(ccTimeout.Token)
                : Task.FromResult(ClaudeCodeUsageSnapshot.Empty);

            var pending = new List<Task> { ccTask };
            if (codexTask is not null) pending.Add(codexTask);
            if (codex2Task is not null) pending.Add(codex2Task);
            if (agyTask is not null) pending.Add(agyTask);
            if (agyStatusEmailTask is not null) pending.Add(agyStatusEmailTask);
            await Task.WhenAll(pending);

            UsageSnapshot codexSnapshot = codexTask is not null
                ? await codexTask
                : new UsageSnapshot(null, null, null, null, DateTimeOffset.Now);
            UsageSnapshot? codex2Snapshot = codex2Task is not null ? await codex2Task : null;
            ClaudeCodeUsageSnapshot ccSnapshot = await ccTask;

            // --- Slot 1 (isolated ~/.codex-1) ---
            if (!wantCodex)
            {
                _client.StopForIdleOrLogout();
                _codexPrimarySnapshot = CodexAccountUsageSnapshot.Empty;
                _activeCodexEmail = null;
                _activeCodexPlanType = null;
            }
            else if (!pollCodex1)
            {
                _client.StopForIdleOrLogout();
                _activeCodexEmail = null;
                _activeCodexPlanType = null;
                _codexPrimarySnapshot = new CodexAccountUsageSnapshot(null, null, DateTimeOffset.MinValue,
                    Error: "尚未登录（请在「设置 → 账号」登录账号 1）", AccountEmail: null, PlanType: null, IsCached: false);
            }
            else
            {
                if (!string.IsNullOrWhiteSpace(codexSnapshot.ActiveCodexEmail))
                    _activeCodexEmail = codexSnapshot.ActiveCodexEmail.Trim();
                if (!string.IsNullOrWhiteSpace(codexSnapshot.ActiveCodexPlanType))
                    _activeCodexPlanType = codexSnapshot.ActiveCodexPlanType.Trim();

                bool hasQuota1 = codexSnapshot.FiveHour is not null || codexSnapshot.Weekly is not null;
                if (hasQuota1)
                {
                    var live1 = new CodexAccountUsageSnapshot(
                        codexSnapshot.FiveHour,
                        codexSnapshot.Weekly,
                        codexSnapshot.UpdatedAt,
                        Error: null,
                        AccountEmail: _activeCodexEmail,
                        PlanType: _activeCodexPlanType,
                        IsCached: false);
                    _codexPrimarySnapshot = live1;
                    _codexCacheStore.SaveSnapshot(_activeCodexEmail, "slot1", live1);
                }
                else
                {
                    _codexPrimarySnapshot = _codexPrimarySnapshot.HasAnyQuota
                        ? _codexPrimarySnapshot with { Error = codexSnapshot.Error }
                        : new CodexAccountUsageSnapshot(null, null, codexSnapshot.UpdatedAt, codexSnapshot.Error, _activeCodexEmail, _activeCodexPlanType, false);
                }
            }

            // --- Slot 2 (independent ~/.codex-2) ---
            if (!wantCodex2)
            {
                _clientSecondary.StopForIdleOrLogout();
                _codexSecondarySnapshot = CodexAccountUsageSnapshot.Empty;
            }
            else if (!pollCodex2)
            {
                _clientSecondary.StopForIdleOrLogout();
                _secondaryCodexEmail = null;
                _secondaryCodexPlanType = null;
                _codexSecondarySnapshot = new CodexAccountUsageSnapshot(null, null, DateTimeOffset.MinValue,
                    Error: "尚未登录（请在「设置 → 账号」登录账号 2）", AccountEmail: null, PlanType: null, IsCached: false);
            }
            else if (codex2Snapshot is not null)
            {
                if (!string.IsNullOrWhiteSpace(codex2Snapshot.ActiveCodexEmail))
                    _secondaryCodexEmail = codex2Snapshot.ActiveCodexEmail.Trim();
                if (!string.IsNullOrWhiteSpace(codex2Snapshot.ActiveCodexPlanType))
                    _secondaryCodexPlanType = codex2Snapshot.ActiveCodexPlanType.Trim();

                bool hasQuota2 = codex2Snapshot.FiveHour is not null || codex2Snapshot.Weekly is not null;
                if (hasQuota2)
                {
                    var live2 = new CodexAccountUsageSnapshot(
                        codex2Snapshot.FiveHour,
                        codex2Snapshot.Weekly,
                        codex2Snapshot.UpdatedAt,
                        Error: null,
                        AccountEmail: _secondaryCodexEmail,
                        PlanType: _secondaryCodexPlanType,
                        IsCached: false);
                    _codexSecondarySnapshot = live2;
                    _codexCacheStore.SaveSnapshot(_secondaryCodexEmail, "slot2", live2);
                }
                else
                {
                    _codexSecondarySnapshot = _codexSecondarySnapshot.HasAnyQuota
                        ? _codexSecondarySnapshot with { Error = codex2Snapshot.Error }
                        : new CodexAccountUsageSnapshot(null, null, codex2Snapshot.UpdatedAt, codex2Snapshot.Error, _secondaryCodexEmail, _secondaryCodexPlanType, false);
                }
            }

            _settingsForm?.UpdateCodexAccountsStatus(
                _activeCodexEmail, _activeCodexPlanType, _client.HasStoredCredentials(),
                _secondaryCodexEmail, _secondaryCodexPlanType, _clientSecondary.HasStoredCredentials());

            if (!wantAgy)
            {
                _antigravitySnapshot = AntigravityUsageSnapshot.Empty;
                _antigravitySecondarySnapshot = AntigravityUsageSnapshot.Empty;
            }
            else if (agyTask is not null)
            {
                string? statusEmail = agyStatusEmailTask is not null ? await agyStatusEmailTask : null;
                AntigravityQueryResult agyResult = await agyTask;
                AntigravityUsageSnapshot agySnapshot = agyResult.Snapshot;
                if (!string.IsNullOrWhiteSpace(statusEmail))
                    _activeAntigravityEmail = statusEmail.Trim();
                else if (!string.IsNullOrWhiteSpace(agySnapshot.AccountEmail))
                    _activeAntigravityEmail = agySnapshot.AccountEmail;
                _settingsForm?.UpdateActiveAntigravityEmail(_activeAntigravityEmail);

                int activeSlot = ResolveActiveAntigravitySlot(_activeAntigravityEmail);
                _activeAntigravitySlot = activeSlot;

                if (agySnapshot.HasAnyQuota)
                {
                    AntigravityUsageSnapshot liveSnap = agySnapshot with
                    {
                        AccountEmail = _activeAntigravityEmail ?? agySnapshot.AccountEmail,
                        IsCached = false
                    };
                    string slotKey = activeSlot == 2 ? "slot2" : "slot1";
                    _agyCacheStore.SaveSnapshot(_activeAntigravityEmail, slotKey, liveSnap);

                    DateTimeOffset now = DateTimeOffset.Now;
                    if (activeSlot == 2)
                    {
                        _antigravitySecondarySnapshot = liveSnap;
                        _antigravitySnapshot = _agyCacheStore.GetCached(_settings.AntigravityAccount1.Email, "slot1", now)
                            ?? (_antigravitySnapshot.HasAnyQuota ? _antigravitySnapshot with { IsCached = true } : AntigravityUsageSnapshot.Empty);
                    }
                    else
                    {
                        _antigravitySnapshot = liveSnap;
                        _antigravitySecondarySnapshot = _agyCacheStore.GetCached(_settings.AntigravityAccount2.Email, "slot2", now)
                            ?? (_antigravitySecondarySnapshot.HasAnyQuota ? _antigravitySecondarySnapshot with { IsCached = true } : AntigravityUsageSnapshot.Empty);
                    }

                    _agyAuthCircuitOpen = false;
                    _agyConsecutiveFailures = 0;
                    _agyNextAllowedTick = 0;
                }
                else
                {
                    if (activeSlot == 2)
                    {
                        if (_antigravitySecondarySnapshot.HasAnyQuota)
                            _antigravitySecondarySnapshot = _antigravitySecondarySnapshot with { Error = agySnapshot.Error };
                        else
                            _antigravitySecondarySnapshot = agySnapshot;
                    }
                    else
                    {
                        if (_antigravitySnapshot.HasAnyQuota)
                            _antigravitySnapshot = _antigravitySnapshot with { Error = agySnapshot.Error };
                        else
                            _antigravitySnapshot = agySnapshot;
                    }

                    if (agyResult.FailureKind == AntigravityFailureKind.AuthOrTimeout)
                    {
                        _agyAuthCircuitOpen = true;
                        AppLog.Warning("Antigravity auto-polling paused (auth/timeout circuit breaker open). Right-click Refresh to retry.");
                    }
                    else if (agyResult.FailureKind != AntigravityFailureKind.None)
                    {
                        _agyConsecutiveFailures = Math.Min(_agyConsecutiveFailures + 1, 4);
                        int backoffMinutes = _agyConsecutiveFailures switch { 1 => 2, 2 => 5, 3 => 10, _ => 15 };
                        _agyNextAllowedTick = Environment.TickCount64 + backoffMinutes * 60_000L;
                        AppLog.Info($"Antigravity transient failure #{_agyConsecutiveFailures}; backing off for {backoffMinutes} min.");
                    }
                }
            }
            else
            {
                RefreshProjectedStandbySnapshot();
            }

            if (wantCc)
            {
                if (ccSnapshot.HasAnyQuota) _claudeCodeSnapshot = ccSnapshot;
                else if (_claudeCodeSnapshot.HasAnyQuota) _claudeCodeSnapshot = _claudeCodeSnapshot with { Error = ccSnapshot.Error };
                else _claudeCodeSnapshot = ccSnapshot;
            }
            else
            {
                _claudeCodeSnapshot = ClaudeCodeUsageSnapshot.Empty;
            }

            _snapshot = codexSnapshot with
            {
                CodexPrimary = _codexPrimarySnapshot,
                CodexSecondary = _codexSecondarySnapshot,
                ActiveCodexEmail = _activeCodexEmail,
                ActiveCodexPlanType = _activeCodexPlanType,
                SecondaryCodexEmail = _secondaryCodexEmail,
                SecondaryCodexPlanType = _secondaryCodexPlanType,
                Antigravity = _antigravitySnapshot,
                AntigravitySecondary = _antigravitySecondarySnapshot,
                ActiveAntigravityEmail = _activeAntigravityEmail,
                ClaudeCode = _claudeCodeSnapshot
            };
            if (wantCodex && string.IsNullOrWhiteSpace(_snapshot.Error))
            {
                _lastSuccessfulRefresh = _snapshot.UpdatedAt;
                ShowQuotaAlerts();
            }
            UpdateDisplay();
        }
        finally
        {
            _refreshing = false;
            SignalStartupReady();
        }
    }

    private void HydrateCodexCaches()
    {
        DateTimeOffset now = DateTimeOffset.Now;
        if (_client.HasStoredCredentials())
        {
            CodexAccountUsageSnapshot? cached1 = _codexCacheStore.GetCached(_settings.CodexAccount1.Email, "slot1", now);
            if (cached1 is not null) _codexPrimarySnapshot = cached1;
        }
        if (_settings.HasTwoCodexAccountsEnabled() && _clientSecondary.HasStoredCredentials())
        {
            CodexAccountUsageSnapshot? cached2 = _codexCacheStore.GetCached(_settings.CodexAccount2.Email, "slot2", now);
            if (cached2 is not null) _codexSecondarySnapshot = cached2;
        }
    }

    private void HydrateAntigravityCaches()
    {
        DateTimeOffset now = DateTimeOffset.Now;
        AntigravityUsageSnapshot? cached1 = _agyCacheStore.GetCached(_settings.AntigravityAccount1.Email, "slot1", now);
        AntigravityUsageSnapshot? cached2 = _agyCacheStore.GetCached(_settings.AntigravityAccount2.Email, "slot2", now);
        if (cached1 is not null) _antigravitySnapshot = cached1;
        if (cached2 is not null) _antigravitySecondarySnapshot = cached2;
    }

    private void RefreshProjectedStandbySnapshot()
    {
        DateTimeOffset now = DateTimeOffset.Now;
        if (_antigravitySnapshot.IsCached && _antigravitySnapshot.HasAnyQuota)
            _antigravitySnapshot = _antigravitySnapshot.ProjectCachedAt(now);
        if (_antigravitySecondarySnapshot.IsCached && _antigravitySecondarySnapshot.HasAnyQuota)
            _antigravitySecondarySnapshot = _antigravitySecondarySnapshot.ProjectCachedAt(now);
    }

    private async Task SwitchCodexAccountAsync(int slot, SettingsForm? ownerForm = null)
    {
        if (_switchingCodexAccount || _switchingAccount || _exiting)
            return;

        CodexAccountConfig target = slot == 2 ? _settings.CodexAccount2 : _settings.CodexAccount1;
        string? codexHome = target.ResolveCodexHomeDir(slot);
        _switchingCodexAccount = true;
        CodexSwitchResult? result = null;
        try
        {
            using var dialog = new CodexSwitchDialog(_settings, target, slot, codexHome);
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(
                _lifetimeCancellation.Token,
                dialog.UserCancellationToken);

            Task<CodexSwitchResult> switchTask = Task.Run(async () =>
                await _codexSwitcher.SwitchToAccountAsync(
                    target,
                    slot,
                    codexHome,
                    onStatus: dialog.SetStatus,
                    onAuthUrl: dialog.SetAuthUrl,
                    linkedCts.Token), CancellationToken.None);

            dialog.Shown += (_, _) =>
            {
                _ = switchTask.ContinueWith(_ => dialog.CompleteAndClose(), TaskScheduler.Default);
            };

            dialog.Show();

            try
            {
                result = await switchTask;
            }
            catch (OperationCanceledException)
            {
                result = new CodexSwitchResult(false, "已取消登录。", slot == 1 && CodexAccountSwitcher.IsDesktopAppRunning());
            }
            finally
            {
                dialog.CompleteAndClose();
            }

            if (result.Success)
            {
                if (slot == 2)
                {
                    _secondaryCodexEmail = null;
                    _secondaryCodexPlanType = null;
                    _clientSecondary.ForceRestartForAccountSwitch();
                }
                else
                {
                    _activeCodexEmail = null;
                    _activeCodexPlanType = null;
                    _client.ForceRestartForAccountSwitch();
                }

                _trayIcon.BalloonTipTitle = "Codex 登录成功";
                _trayIcon.BalloonTipText = result.Message;
                _trayIcon.ShowBalloonTip(8000);
            }
            else if (!dialog.UserCancellationToken.IsCancellationRequested)
            {
                IWin32Window? msgOwner = ownerForm is { IsDisposed: false, Visible: true } ? ownerForm : null;
                MessageBox.Show(msgOwner, result.Message, $"Codex 账号 {slot} 登录", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
        finally
        {
            _switchingCodexAccount = false;
        }

        if (result is { Success: true })
            await RefreshAsync(manual: true);
    }

    private async Task LogoutCodexAccountAsync(int slot, SettingsForm? ownerForm = null)
    {
        if (_switchingCodexAccount || _switchingAccount || _exiting)
            return;

        CodexAccountConfig target = slot == 2 ? _settings.CodexAccount2 : _settings.CodexAccount1;
        string codexHome = target.ResolveCodexHomeDir(slot);
        string homeDesc = "~/" + Path.GetFileName(codexHome.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        DialogResult confirm = MessageBox.Show(
            ownerForm,
            $"确定要退出 Codex 账号 {slot}（{target.DisplayName(slot)} · {homeDesc}）的登录吗？\n另一个 Codex 账号与桌面端均不受影响。",
            "退出 Codex 登录",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question);
        if (confirm != DialogResult.Yes)
            return;

        _switchingCodexAccount = true;
        try
        {
            CodexSwitchResult result = await _codexSwitcher.LogoutAccountAsync(target, slot, codexHome, _lifetimeCancellation.Token);
            if (slot == 2)
            {
                _clientSecondary.StopForIdleOrLogout();
                _secondaryCodexEmail = null;
                _secondaryCodexPlanType = null;
                _codexSecondarySnapshot = new CodexAccountUsageSnapshot(null, null, DateTimeOffset.MinValue,
                    Error: "尚未登录（请在「设置 → 账号」登录账号 2）");
            }
            else
            {
                _client.StopForIdleOrLogout();
                _activeCodexEmail = null;
                _activeCodexPlanType = null;
                _codexPrimarySnapshot = new CodexAccountUsageSnapshot(null, null, DateTimeOffset.MinValue,
                    Error: "尚未登录（请在「设置 → 账号」登录账号 1）");
            }

            ownerForm?.UpdateCodexAccountsStatus(
                _activeCodexEmail, _activeCodexPlanType, _client.HasStoredCredentials(),
                _secondaryCodexEmail, _secondaryCodexPlanType, _clientSecondary.HasStoredCredentials());

            _snapshot = _snapshot with
            {
                CodexPrimary = _codexPrimarySnapshot,
                CodexSecondary = _codexSecondarySnapshot,
                ActiveCodexEmail = _activeCodexEmail,
                ActiveCodexPlanType = _activeCodexPlanType,
                SecondaryCodexEmail = _secondaryCodexEmail,
                SecondaryCodexPlanType = _secondaryCodexPlanType
            };
            UpdateDisplay();

            _trayIcon.BalloonTipTitle = result.Success ? "已退出 Codex 登录" : "退出登录提示";
            _trayIcon.BalloonTipText = result.Message;
            _trayIcon.ShowBalloonTip(5000);
        }
        finally
        {
            _switchingCodexAccount = false;
        }
    }

    private int ResolveActiveAntigravitySlot(string? detectedEmail)
    {
        if (!string.IsNullOrWhiteSpace(detectedEmail))
        {
            string e = detectedEmail.Trim();
            if (!string.IsNullOrWhiteSpace(_settings.AntigravityAccount2.Email)
                && string.Equals(e, _settings.AntigravityAccount2.Email.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return 2;
            }
            if (!string.IsNullOrWhiteSpace(_settings.AntigravityAccount1.Email)
                && string.Equals(e, _settings.AntigravityAccount1.Email.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return 1;
            }
        }
        return _activeAntigravitySlot == 2 && _settings.AntigravityAccount2.Enabled ? 2 : 1;
    }

    private async Task SwitchAntigravityAccountAsync(int slot, SettingsForm? ownerForm = null)
    {
        if (_switchingAccount || _exiting)
            return;

        AntigravityAccountConfig target = slot == 2 ? _settings.AntigravityAccount2 : _settings.AntigravityAccount1;
        string chromeLabel = ownerForm is not null
            ? ownerForm.GetChromeProfileFriendlyLabel(target.ChromeProfileDir)
            : (ChromeProfileDetector.DetectProfiles()
                .FirstOrDefault(p => string.Equals(p.Directory, target.ChromeProfileDir, StringComparison.OrdinalIgnoreCase))?.FriendlyLabel
                ?? target.ChromeProfileDir);

        _switchingAccount = true;
        AccountSwitchResult? result = null;
        try
        {
            using var dialog = new AccountSwitchDialog(_settings, target, slot, chromeLabel);
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(
                _lifetimeCancellation.Token,
                dialog.UserCancellationToken);

            Task<AccountSwitchResult> switchTask = Task.Run(async () =>
                await _agySwitcher.SwitchToAccountAsync(
                    target,
                    onStatus: dialog.SetStatus,
                    onAuthUrl: url => dialog.SetAuthUrl(url, target.ChromeProfileDir),
                    waitForAuthCode: (_, ct) => dialog.WaitForSubmittedCodeAsync(ct),
                    linkedCts.Token), CancellationToken.None);

            dialog.Shown += (_, _) =>
            {
                _ = switchTask.ContinueWith(_ =>
                {
                    dialog.CompleteAndClose();
                }, TaskScheduler.Default);
            };

            dialog.Show();

            try
            {
                result = await switchTask;
            }
            catch (OperationCanceledException)
            {
                result = new AccountSwitchResult(false, "已取消切换账号。", AntigravityAccountSwitcher.IsDesktopAppRunning());
            }
            finally
            {
                dialog.CompleteAndClose();
            }

            if (result.NeedsCliUpdate)
            {
                DialogResult answer = MessageBox.Show(
                    result.Message + Environment.NewLine + Environment.NewLine + "是否现在打开终端执行 `agy update`？",
                    "需要升级 agy CLI",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Information);
                if (answer == DialogResult.Yes)
                {
                    try
                    {
                        string exe = AntigravityUsageClient.ResolveExecutable(_settings.AgyExecutable);
                        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                        {
                            FileName = "powershell.exe",
                            Arguments = $"-NoExit -Command \"& '{exe}' update\"",
                            UseShellExecute = true
                        });
                    }
                    catch { }
                }
                return;
            }

            if (result.Success)
            {
                _activeAntigravitySlot = slot;
                _activeAntigravityEmail = !string.IsNullOrWhiteSpace(result.SignedInEmail)
                    ? result.SignedInEmail.Trim()
                    : (!string.IsNullOrWhiteSpace(target.Email) ? target.Email.Trim() : _activeAntigravityEmail);
                _agyAuthCircuitOpen = false;
                _agyConsecutiveFailures = 0;
                _agyNextAllowedTick = 0;
                ownerForm?.UpdateActiveAntigravityEmail(_activeAntigravityEmail);

                _trayIcon.BalloonTipTitle = "Antigravity 账号切换成功";
                _trayIcon.BalloonTipText = result.Message;
                _trayIcon.ShowBalloonTip(8000);
            }
            else if (!dialog.UserCancellationToken.IsCancellationRequested)
            {
                IWin32Window? msgOwner = ownerForm is { IsDisposed: false, Visible: true } ? ownerForm : null;
                MessageBox.Show(msgOwner, result.Message, "Antigravity 切换账号", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
        finally
        {
            _switchingAccount = false;
        }

        if (result is { Success: true })
            await RefreshAsync(manual: true);
    }

    private void SignalStartupReady()
    {
        if (_startupReadySignaled)
            return;
        _startupReadySignaled = true;
        try
        {
            _startupReady?.Invoke();
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not write the post-update health signal.", exception);
        }
    }

    private void UpdateDisplay()
    {
        _compactBar.UpdateData(_snapshot, _systemSnapshot);
        _settingsForm?.UpdatePreviewData(_snapshot, _systemSnapshot);

        var tooltipParts = new List<string>();
        if (_settings.EnableCodex)
        {
            if (_settings.HasTwoCodexAccountsEnabled())
            {
                tooltipParts.Add($"GPT1 {FormatShort(_codexPrimarySnapshot.FiveHour)}/{FormatShort(_codexPrimarySnapshot.Weekly)}");
                tooltipParts.Add($"GPT2 {FormatShort(_codexSecondarySnapshot.FiveHour)}/{FormatShort(_codexSecondarySnapshot.Weekly)}");
            }
            else
            {
                tooltipParts.Add($"Codex {FormatShort(_snapshot.FiveHour)}/{FormatShort(_snapshot.Weekly)}");
            }
        }
        if (_settings.EnableAntigravity && _settings.AntigravityAccount1.Enabled && _settings.AntigravityAccount1.ShowGemini)
            tooltipParts.Add($"Gem1 {FormatShort(_antigravitySnapshot.GeminiFiveHour)}/{FormatShort(_antigravitySnapshot.GeminiWeekly)}");
        if (_settings.EnableAntigravity && _settings.AntigravityAccount1.Enabled && _settings.AntigravityAccount1.ShowClaude)
            tooltipParts.Add($"Cld1 {FormatShort(_antigravitySnapshot.ClaudeFiveHour)}/{FormatShort(_antigravitySnapshot.ClaudeWeekly)}");
        if (_settings.EnableAntigravity && _settings.AntigravityAccount2.Enabled && _settings.AntigravityAccount2.ShowGemini)
            tooltipParts.Add($"Gem2 {FormatShort(_antigravitySecondarySnapshot.GeminiFiveHour)}/{FormatShort(_antigravitySecondarySnapshot.GeminiWeekly)}");
        if (_settings.EnableAntigravity && _settings.AntigravityAccount2.Enabled && _settings.AntigravityAccount2.ShowClaude)
            tooltipParts.Add($"Cld2 {FormatShort(_antigravitySecondarySnapshot.ClaudeFiveHour)}/{FormatShort(_antigravitySecondarySnapshot.ClaudeWeekly)}");
        if (_settings.EnableClaudeCode)
            tooltipParts.Add($"CC {FormatShort(_claudeCodeSnapshot.FiveHour)}/{FormatShort(_claudeCodeSnapshot.Weekly)}");
        if (_settings.EnableSystemMetrics)
            tooltipParts.Add($"CPU {FormatSystemPercent(_systemSnapshot.CpuPercent)} · RAM {FormatSystemPercent(_systemSnapshot.MemoryPercent)}");
        string tooltip = tooltipParts.Count > 0 ? string.Join(" · ", tooltipParts) : "AI Usage Monitor";
        _trayIcon.Text = tooltip.Length <= 127 ? tooltip : tooltip[..127];
    }

    private void RefreshSystemUsage()
    {
        SystemUsageSnapshot next = _systemMonitor.Sample();
        _systemSnapshot = next;
        _compactBar.UpdateData(_snapshot, _systemSnapshot);
        _settingsForm?.UpdatePreviewData(_snapshot, _systemSnapshot);
    }

    private void OnSystemTimerTick()
    {
        if (_sessionLocked || _powerSuspended)
            return;

        if (_settings.EnableSystemMetrics)
            RefreshSystemUsage();

        long tick = Environment.TickCount64;
        if (_settings.HasTwoAntigravityAccountsEnabled()
            && (_lastStandbyProjectionTick == long.MinValue || tick - _lastStandbyProjectionTick >= 30_000))
        {
            _lastStandbyProjectionTick = tick;
            RefreshProjectedStandbySnapshot();
            _snapshot = _snapshot with
            {
                Antigravity = _antigravitySnapshot,
                AntigravitySecondary = _antigravitySecondarySnapshot
            };
            UpdateDisplay();
        }
        if (_skippedRefreshWhileAway && !_refreshing && GetUserIdleMilliseconds() < 15_000)
        {
            _skippedRefreshWhileAway = false;
            _ = RefreshAsync(manual: false);
        }

        if (_settings.ShowActivityPanel
            && (_settings.EnableCodex || _settings.HasAnyAntigravityEnabled())
            && (tick - _lastActivitySampleTick >= 3000 || _lastActivitySampleTick == long.MinValue))
        {
            _lastActivitySampleTick = tick;
            _ = RefreshActivityAsync();
        }
        if (_resetRefreshGate.ShouldRefresh(_snapshot, DateTimeOffset.Now, tick, _refreshing))
            _ = RefreshAsync(manual: false);
    }

    internal static CodexActivityState MergeActivity(CodexActivityState a, CodexActivityState b)
    {
        static int Priority(CodexActivityState s) => s switch
        {
            CodexActivityState.Working => 3,
            CodexActivityState.Interrupted => 2,
            CodexActivityState.Completed => 1,
            _ => 0
        };
        return Priority(a) >= Priority(b) ? a : b;
    }

    internal static (CodexActivityState Codex1, CodexActivityState Codex2) RouteDesktopActivity(
        CodexActivityState slot1,
        CodexActivityState slot2,
        CodexActivityState desktop,
        string? desktopEmail,
        string? slot1Email,
        string? slot2Email,
        bool dualEnabled)
    {
        if (desktop == CodexActivityState.Unknown)
            return (slot1, slot2);

        if (!string.IsNullOrWhiteSpace(desktopEmail))
        {
            string d = desktopEmail.Trim();
            bool m1 = !string.IsNullOrWhiteSpace(slot1Email) && string.Equals(d, slot1Email.Trim(), StringComparison.OrdinalIgnoreCase);
            bool m2 = dualEnabled && !string.IsNullOrWhiteSpace(slot2Email) && string.Equals(d, slot2Email.Trim(), StringComparison.OrdinalIgnoreCase);
            if (m1 && !m2)
                return (MergeActivity(slot1, desktop), slot2);
            if (m2 && !m1)
                return (slot1, MergeActivity(slot2, desktop));
            if (m1 && m2)
                return (MergeActivity(slot1, desktop), MergeActivity(slot2, desktop));
        }

        if (!dualEnabled)
            return (MergeActivity(slot1, desktop), slot2);

        return (slot1, slot2);
    }

    private void TriggerDesktopEmailProbeIfNeeded(CancellationToken ct)
    {
        string authPath = Path.Combine(CodexAccountConfig.DefaultSystemCodexHome(), "auth.json");
        DateTime writeUtc;
        try
        {
            if (!File.Exists(authPath))
            {
                _desktopCodexEmail = null;
                _desktopAuthWriteTimeUtc = DateTime.MinValue;
                return;
            }
            writeUtc = File.GetLastWriteTimeUtc(authPath);
        }
        catch
        {
            return;
        }

        if (writeUtc == _desktopAuthWriteTimeUtc && !string.IsNullOrWhiteSpace(_desktopCodexEmail))
            return;
        if (writeUtc == _desktopAuthWriteTimeUtc && _desktopAuthWriteTimeUtc != DateTime.MinValue)
            return;
        if (Interlocked.CompareExchange(ref _desktopEmailProbeInFlight, 1, 0) != 0)
            return;

        _ = Task.Run(async () =>
        {
            try
            {
                using var probeCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                probeCts.CancelAfter(TimeSpan.FromSeconds(10));
                await using var probe = new CodexAppServerClient(_settings.CodexExecutable, codexHome: null);
                var (email, plan) = await probe.RefreshAccountInfoAsync(probeCts.Token);
                _desktopCodexEmail = string.IsNullOrWhiteSpace(email) ? null : email.Trim();
                _desktopCodexPlanType = string.IsNullOrWhiteSpace(plan) ? null : plan.Trim();
                _desktopAuthWriteTimeUtc = writeUtc;
                PostToUi(() => _settingsForm?.UpdateCodexDesktopStatus(
                    _desktopCodexEmail, _desktopCodexPlanType, _codexDesktopManager.GetVaultStatus()));
            }
            catch (Exception ex)
            {
                _desktopAuthWriteTimeUtc = writeUtc;
                AppLog.Warning($"Desktop Codex email probe failed: {ex.Message}");
            }
            finally
            {
                Interlocked.Exchange(ref _desktopEmailProbeInFlight, 0);
            }
        });
    }

    private async Task RefreshDesktopAccountInfoNowAsync(CancellationToken ct)
    {
        if (!_codexDesktopManager.HasDesktopCredentials())
        {
            _desktopCodexEmail = null;
            _desktopCodexPlanType = null;
            _desktopAuthWriteTimeUtc = DateTime.MinValue;
            return;
        }
        try
        {
            using var probeCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            probeCts.CancelAfter(TimeSpan.FromSeconds(10));
            await using var probe = new CodexAppServerClient(_settings.CodexExecutable, codexHome: null);
            var (email, plan) = await probe.RefreshAccountInfoAsync(probeCts.Token);
            _desktopCodexEmail = string.IsNullOrWhiteSpace(email) ? null : email.Trim();
            _desktopCodexPlanType = string.IsNullOrWhiteSpace(plan) ? null : plan.Trim();
            try
            {
                _desktopAuthWriteTimeUtc = File.GetLastWriteTimeUtc(_codexDesktopManager.DesktopAuthPath);
            }
            catch { }
        }
        catch (Exception ex)
        {
            AppLog.Warning($"Immediate Desktop Codex email probe failed: {ex.Message}");
        }
    }

    private async Task CaptureCurrentDesktopToSlotAsync(int slot, SettingsForm? ownerForm)
    {
        if (_switchingDesktopCodex || _switchingCodexAccount || _switchingAccount || _exiting)
            return;

        _switchingDesktopCodex = true;
        try
        {
            ownerForm?.UpdateCodexDesktopStatus(_desktopCodexEmail, _desktopCodexPlanType, _codexDesktopManager.GetVaultStatus(), busy: true);
            if (_codexDesktopManager.HasDesktopCredentials() && string.IsNullOrWhiteSpace(_desktopCodexEmail))
                await RefreshDesktopAccountInfoNowAsync(_lifetimeCancellation.Token);

            CodexDesktopSwitchResult result = _codexDesktopManager.CaptureCurrentDesktopToSlot(
                slot, _desktopCodexEmail, _desktopCodexPlanType);
            ownerForm?.UpdateCodexDesktopStatus(_desktopCodexEmail, _desktopCodexPlanType, _codexDesktopManager.GetVaultStatus(), busy: false);

            _trayIcon.BalloonTipTitle = result.Success ? "桌面端快照已保存" : "保存快照失败";
            _trayIcon.BalloonTipText = result.Message;
            _trayIcon.ShowBalloonTip(6000);
            if (!result.Success)
            {
                IWin32Window? msgOwner = ownerForm is { IsDisposed: false, Visible: true } ? ownerForm : null;
                MessageBox.Show(msgOwner, result.Message, "Codex 桌面端快照", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
        finally
        {
            _switchingDesktopCodex = false;
        }
    }

    private async Task SwitchCodexDesktopAsync(int targetSlot, bool forceRebind, SettingsForm? ownerForm)
    {
        if (_switchingDesktopCodex || _switchingCodexAccount || _switchingAccount || _exiting)
            return;

        IWin32Window? msgOwner = ownerForm is { IsDisposed: false, Visible: true } ? ownerForm : null;

        // Safety guard: check if Codex Desktop App currently has an active task
        try
        {
            CodexActivityState desktopState = await _activityMonitorDesktop.SampleAsync(DateTimeOffset.UtcNow, _lifetimeCancellation.Token);
            if (desktopState == CodexActivityState.Working)
            {
                DialogResult confirm = MessageBox.Show(
                    msgOwner,
                    "检测到 Codex 桌面端当前正在执行任务。\n现在切换将关闭桌面端并中断当前回复，是否仍要强制切换？",
                    "Codex 桌面端正在运行",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2);
                if (confirm != DialogResult.Yes)
                    return;
            }
        }
        catch { }

        _switchingDesktopCodex = true;
        try
        {
            CodexDesktopVaultStatus vault = _codexDesktopManager.GetVaultStatus();
            CodexDesktopSlotInfo slotInfo = targetSlot == 2 ? vault.Slot2 : vault.Slot1;
            ownerForm?.UpdateCodexDesktopStatus(_desktopCodexEmail, _desktopCodexPlanType, vault, busy: true);

            if (slotInfo.HasSnapshot && !forceRebind)
            {
                CodexDesktopSwitchResult res = await _codexDesktopManager.SwitchDesktopToSlotAsync(
                    targetSlot, _desktopCodexEmail, _desktopCodexPlanType, onStatus: null, _lifetimeCancellation.Token);
                _desktopAuthWriteTimeUtc = DateTime.MinValue;
                if (res.Success)
                    await RefreshDesktopAccountInfoNowAsync(_lifetimeCancellation.Token);
                ownerForm?.UpdateCodexDesktopStatus(_desktopCodexEmail, _desktopCodexPlanType, _codexDesktopManager.GetVaultStatus(), busy: false);

                _trayIcon.BalloonTipTitle = res.Success ? "Codex 桌面端已切换" : "桌面端切换失败";
                _trayIcon.BalloonTipText = res.Message;
                _trayIcon.ShowBalloonTip(7000);
                if (!res.Success)
                    MessageBox.Show(msgOwner, res.Message, "Codex 桌面端切号", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            // One-time bind via official browser login scoped to shared ~/.codex
            CodexAccountConfig targetConfig = targetSlot == 2 ? _settings.CodexAccount2 : _settings.CodexAccount1;
            if (_codexDesktopManager.HasDesktopCredentials() && string.IsNullOrWhiteSpace(_desktopCodexEmail))
                await RefreshDesktopAccountInfoNowAsync(_lifetimeCancellation.Token);
            _codexDesktopManager.SaveBackCurrentDesktopIfKnown(_desktopCodexEmail, _desktopCodexPlanType);
            await _codexDesktopManager.CloseDesktopAppCleanlyAsync(_lifetimeCancellation.Token);

            CodexSwitchResult? loginResult = null;
            using var dialog = new CodexSwitchDialog(_settings, targetConfig, targetSlot, codexHome: null);
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(
                _lifetimeCancellation.Token, dialog.UserCancellationToken);

            Task<CodexSwitchResult> loginTask = Task.Run(async () =>
                await _codexSwitcher.SwitchToAccountAsync(
                    targetConfig,
                    targetSlot,
                    codexHome: null,
                    onStatus: dialog.SetStatus,
                    onAuthUrl: dialog.SetAuthUrl,
                    linkedCts.Token), CancellationToken.None);

            dialog.Shown += (_, _) =>
            {
                _ = loginTask.ContinueWith(_ => dialog.CompleteAndClose(), TaskScheduler.Default);
            };
            dialog.Show();

            try
            {
                loginResult = await loginTask;
            }
            catch (OperationCanceledException)
            {
                loginResult = new CodexSwitchResult(false, "已取消绑定。", false);
            }
            finally
            {
                dialog.CompleteAndClose();
            }

            if (loginResult is { Success: true })
            {
                _desktopAuthWriteTimeUtc = DateTime.MinValue;
                await RefreshDesktopAccountInfoNowAsync(_lifetimeCancellation.Token);
                _codexDesktopManager.CaptureCurrentDesktopToSlot(targetSlot, _desktopCodexEmail, _desktopCodexPlanType);
                bool relaunched = _codexDesktopManager.LaunchDesktopApp();
                ownerForm?.UpdateCodexDesktopStatus(_desktopCodexEmail, _desktopCodexPlanType, _codexDesktopManager.GetVaultStatus(), busy: false);

                string who = !string.IsNullOrWhiteSpace(_desktopCodexEmail) ? _desktopCodexEmail! : $"槽位 {targetSlot}";
                string msg = relaunched
                    ? $"已绑定 {who} 到桌面槽位 {targetSlot}，共享 ~/.codex 桌面端已重新启动。"
                    : $"已绑定 {who} 到桌面槽位 {targetSlot}（请手动打开 Codex 桌面端）。";
                _trayIcon.BalloonTipTitle = "Codex 桌面端绑定成功";
                _trayIcon.BalloonTipText = msg;
                _trayIcon.ShowBalloonTip(8000);
            }
            else
            {
                ownerForm?.UpdateCodexDesktopStatus(_desktopCodexEmail, _desktopCodexPlanType, _codexDesktopManager.GetVaultStatus(), busy: false);
                if (loginResult is not null && !dialog.UserCancellationToken.IsCancellationRequested)
                    MessageBox.Show(msgOwner, loginResult.Message, $"绑定 Codex 桌面槽位 {targetSlot}", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
        finally
        {
            _switchingDesktopCodex = false;
        }
    }

    private async Task RefreshActivityAsync()
    {
        try
        {
            DateTimeOffset now = DateTimeOffset.UtcNow;
            CancellationToken ct = _lifetimeCancellation.Token;

            bool slot1SignedIn = _settings.EnableCodex && _client.HasStoredCredentials();
            bool slot2SignedIn = _settings.HasTwoCodexAccountsEnabled() && _clientSecondary.HasStoredCredentials();

            Task<CodexActivityState> codex1Task = slot1SignedIn
                ? _activityMonitor.SampleAsync(now, ct)
                : Task.FromResult(CodexActivityState.Unknown);
            Task<CodexActivityState> codex2Task = slot2SignedIn
                ? _activityMonitorSecondary.SampleAsync(now, ct)
                : Task.FromResult(CodexActivityState.Unknown);
            Task<CodexActivityState> desktopTask = _settings.EnableCodex
                ? _activityMonitorDesktop.SampleAsync(now, ct)
                : Task.FromResult(CodexActivityState.Unknown);
            Task<CodexActivityState> agyTask = _settings.HasAnyAntigravityEnabled()
                ? _agyActivityMonitor.SampleAsync(now, ct)
                : Task.FromResult(CodexActivityState.Unknown);

            if (_settings.EnableCodex)
                TriggerDesktopEmailProbeIfNeeded(ct);

            await Task.WhenAll(codex1Task, codex2Task, desktopTask, agyTask);
            (CodexActivityState finalC1, CodexActivityState finalC2) = RouteDesktopActivity(
                await codex1Task,
                await codex2Task,
                await desktopTask,
                _desktopCodexEmail,
                _activeCodexEmail ?? _settings.CodexAccount1.Email,
                _secondaryCodexEmail ?? _settings.CodexAccount2.Email,
                _settings.HasTwoCodexAccountsEnabled());

            finalC1 = slot1SignedIn ? finalC1 : CodexActivityState.Unknown;
            finalC2 = slot2SignedIn ? finalC2 : CodexActivityState.Unknown;

            if (!_exiting)
                _compactBar.UpdateActivities(new ProviderActivityStates(
                    finalC1,
                    finalC2,
                    await agyTask));
        }
        catch (OperationCanceledException) when (_lifetimeCancellation.IsCancellationRequested)
        {
        }
    }

    private string FormatShort(QuotaWindow? window)
    {
        if (window is null)
            return "--%";
        double percent = _settings.PercentageMode == PercentageMode.Remaining
            ? window.RemainingPercent
            : window.UsedPercent;
        return $"{Math.Round(percent):0}%";
    }

    private void ShowStatus()
    {
        var lines = new List<string>();
        if (_settings.EnableCodex)
        {
            if (_settings.HasTwoCodexAccountsEnabled())
            {
                AppendCodexStatus(lines, _settings.CodexAccount1, _codexPrimarySnapshot, slotIndex: 1, showIndex: true);
                AppendCodexStatus(lines, _settings.CodexAccount2, _codexSecondarySnapshot, slotIndex: 2, showIndex: true);
            }
            else if (!string.IsNullOrWhiteSpace(_snapshot.Error))
            {
                lines.Add($"ChatGPT (Codex): {_snapshot.Error}");
            }
            else
            {
                lines.Add(FormatStatusLine($"ChatGPT · {Localization.Text("FiveHour")}", _snapshot.FiveHour));
                lines.Add(FormatStatusLine($"ChatGPT · {Localization.Text("Weekly")}", _snapshot.Weekly));
            }
        }

        if (_settings.EnableAntigravity)
        {
            AppendAntigravityStatus(lines, _settings.AntigravityAccount1, _antigravitySnapshot, slotIndex: 1, showIndex: _settings.HasTwoAntigravityAccountsEnabled());
            if (_settings.AntigravityAccount2.Enabled)
                AppendAntigravityStatus(lines, _settings.AntigravityAccount2, _antigravitySecondarySnapshot, slotIndex: 2, showIndex: true);
        }

        if (_settings.EnableClaudeCode)
        {
            if (lines.Count > 0) lines.Add("");
            if (!_claudeCodeSnapshot.IsSignedIn && !_claudeCodeSnapshot.HasAnyQuota)
            {
                lines.Add("Claude Code: 未检测到本地登录凭据 (~/.claude/.credentials.json)");
            }
            else if (!string.IsNullOrWhiteSpace(_claudeCodeSnapshot.Error) && !_claudeCodeSnapshot.HasAnyQuota)
            {
                lines.Add($"Claude Code: {_claudeCodeSnapshot.Error}");
            }
            else
            {
                lines.Add(FormatStatusLine($"Claude Code · {Localization.Text("FiveHour")}", _claudeCodeSnapshot.FiveHour));
                lines.Add(FormatStatusLine($"Claude Code · {Localization.Text("Weekly")}", _claudeCodeSnapshot.Weekly));
            }
        }

        if (_settings.EnableSystemMetrics)
        {
            if (lines.Count > 0) lines.Add("");
            lines.Add($"CPU: {FormatSystemPercent(_systemSnapshot.CpuPercent)} · RAM: {FormatSystemPercent(_systemSnapshot.MemoryPercent)}");
        }

        if (_settings.EnableCodex && string.IsNullOrWhiteSpace(_snapshot.Error))
        {
            if (lines.Count > 0) lines.Add("");
            lines.Add($"{Localization.Text("TodayTokens")}: {(_snapshot.TodayTokens?.ToString("N0") ?? Localization.Text(_snapshot.TokenUsageStatus ?? "Unavailable"))}");
            lines.Add($"{Localization.Text("LastTokenAggregation")}: {_snapshot.LastTokenUsageDate?.ToString("yyyy-MM-dd") ?? Localization.Text("Unavailable")}");
            lines.Add($"{Localization.Text("LifetimeTokens")}: {(_snapshot.LifetimeTokens?.ToString("N0") ?? Localization.Text("Unavailable"))}");
        }

        DateTimeOffset updated = _snapshot.UpdatedAt;
        if (_antigravitySnapshot.UpdatedAt > updated) updated = _antigravitySnapshot.UpdatedAt;
        if (_antigravitySecondarySnapshot.UpdatedAt > updated) updated = _antigravitySecondarySnapshot.UpdatedAt;
        if (_claudeCodeSnapshot.UpdatedAt > updated) updated = _claudeCodeSnapshot.UpdatedAt;
        if (updated > DateTimeOffset.MinValue)
            lines.Add($"{Localization.Text("LastUpdated")}: {updated:yyyy-MM-dd HH:mm:ss}");

        MessageBox.Show(string.Join(Environment.NewLine, lines), Localization.Text("UsageTitle"), MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void AppendCodexStatus(List<string> lines, CodexAccountConfig account, CodexAccountUsageSnapshot snap, int slotIndex, bool showIndex)
    {
        if (!account.Enabled)
            return;
        if (lines.Count > 0) lines.Add("");
        string title = account.DisplayName(slotIndex);
        string badge = snap.IsCached ? "缓存" : "实时";
        string emailPart = !string.IsNullOrWhiteSpace(snap.AccountEmail)
            ? $" · {snap.AccountEmail}"
            : (!string.IsNullOrWhiteSpace(account.Email) ? $" · {account.Email}" : "");
        string header = showIndex ? $"ChatGPT #{slotIndex} ({title}{emailPart} · {badge})" : $"ChatGPT ({title}{emailPart} · {badge})";
        lines.Add(header);
        if (!string.IsNullOrWhiteSpace(snap.Error) && !snap.HasAnyQuota)
        {
            lines.Add($"  {snap.Error}");
            return;
        }
        lines.Add("  " + FormatStatusLine(Localization.Text("FiveHour"), snap.FiveHour));
        lines.Add("  " + FormatStatusLine(Localization.Text("Weekly"), snap.Weekly));
    }

    private void AppendAntigravityStatus(List<string> lines, AntigravityAccountConfig account, AntigravityUsageSnapshot snap, int slotIndex, bool showIndex)
    {
        if (!account.Enabled || (!account.ShowGemini && !account.ShowClaude))
            return;

        if (lines.Count > 0) lines.Add("");
        string title = string.IsNullOrWhiteSpace(account.Label) ? $"账号 {slotIndex}" : account.Label.Trim();
        string badge = snap.IsCached ? "缓存" : "实时";
        string emailPart = !string.IsNullOrWhiteSpace(snap.AccountEmail)
            ? $" · {snap.AccountEmail}"
            : (!string.IsNullOrWhiteSpace(account.Email) ? $" · {account.Email}" : "");
        string headerPrefix = showIndex ? $"Antigravity #{slotIndex} ({title}{emailPart} · {badge})" : $"Antigravity ({title}{emailPart} · {badge})";
        lines.Add(headerPrefix);

        if (!string.IsNullOrWhiteSpace(snap.Error) && !snap.HasAnyQuota)
        {
            lines.Add($"  {snap.Error}");
            return;
        }
        if (account.ShowGemini)
        {
            lines.Add("  " + FormatStatusLine($"Gemini · {Localization.Text("FiveHour")}", snap.GeminiFiveHour));
            lines.Add("  " + FormatStatusLine($"Gemini · {Localization.Text("Weekly")}", snap.GeminiWeekly));
        }
        if (account.ShowClaude)
        {
            lines.Add("  " + FormatStatusLine($"Claude · {Localization.Text("FiveHour")}", snap.ClaudeFiveHour));
            lines.Add("  " + FormatStatusLine($"Claude · {Localization.Text("Weekly")}", snap.ClaudeWeekly));
        }
        if (!string.IsNullOrWhiteSpace(snap.Error))
            lines.Add($"  {snap.Error}");
    }

    private void ShowQuotaAlerts()
    {
        IReadOnlyList<QuotaThresholdAlert> alerts = _quotaNotifications.Evaluate(
            _snapshot,
            _settings,
            DateTimeOffset.Now);
        if (alerts.Count == 0)
            return;

        try { SettingsStore.Save(_settings); }
        catch (Exception exception) { AppLog.Error("Could not save quota notification state.", exception); }
        _trayIcon.BalloonTipTitle = Localization.Text("QuotaAlertTitle");
        _trayIcon.BalloonTipText = string.Join(
            Environment.NewLine,
            alerts.Select(alert => Localization.Format(
                "QuotaAlertMessage",
                Localization.Text(alert.MetricKey),
                alert.RemainingPercent,
                alert.Threshold)));
        _trayIcon.ShowBalloonTip(10000);
    }

    private static string FormatSystemPercent(double? value) =>
        value is null ? Localization.Text("Unavailable") : $"{value:0}%";

    private string FormatStatusLine(string title, QuotaWindow? window)
    {
        if (window is null)
            return $"{title}: {Localization.Text("Unavailable")}";
        double value = _settings.PercentageMode == PercentageMode.Remaining
            ? window.RemainingPercent
            : window.UsedPercent;
        string basis = Localization.Text(_settings.PercentageMode == PercentageMode.Remaining ? "Remaining" : "Used");
        string reset = window.ResetsAt is null
            ? Localization.Text("ResetUnknown")
            : Localization.Format("ResetAt", $"{window.ResetsAt:MM-dd HH:mm}");
        return $"{title}: {value:0}% {basis} · {reset}";
    }

    private void ToggleCompactBar()
    {
        SetCompactBarVisible(!_settings.ShowCompactBar);
    }

    private void SetCompactBarVisible(bool visible)
    {
        _settings.ShowCompactBar = visible;
        _showBarMenu.Checked = _settings.ShowCompactBar;
        SettingsStore.Save(_settings);
        _compactBar.Apply(_settings, _snapshot, _systemSnapshot);
        UpdateDisplay();
        DiscardPreparedSettingsForm();
    }

    private void ShowSettings()
    {
        if (_settingsForm is { IsDisposed: false } existingForm)
        {
            ActivateExistingWindow(existingForm);
            return;
        }

        using var form = TakePreparedSettingsForm();
        _settingsForm = form;
        form.UpdatePreviewData(_snapshot, _systemSnapshot);
        form.UpdateCodexAccountsStatus(
            _activeCodexEmail, _activeCodexPlanType, _client.HasStoredCredentials(),
            _secondaryCodexEmail, _secondaryCodexPlanType, _clientSecondary.HasStoredCredentials());
        form.UpdateCodexDesktopStatus(_desktopCodexEmail, _desktopCodexPlanType, _codexDesktopManager.GetVaultStatus());
        form.UpdateActiveAntigravityEmail(_activeAntigravityEmail);
        form.WindowState = FormWindowState.Normal;
        UpdateSettingsManagementState(form);
        _compactBar.BeginPreview();
        DialogResult result = DialogResult.Cancel;
        try
        {
            result = form.ShowDialog();
        }
        finally
        {
            _compactBar.EndPreview(result == DialogResult.OK ? form.Result : _settings);
            _settingsForm = null;
        }

        if (result != DialogResult.OK)
        {
            QueuePrepareSettingsForm();
            return;
        }

        bool executableChanged = !string.Equals(
            _settings.CodexExecutable,
            form.Result.CodexExecutable,
            StringComparison.OrdinalIgnoreCase);
        bool agyExecutableChanged = !string.Equals(
            _settings.AgyExecutable,
            form.Result.AgyExecutable,
            StringComparison.OrdinalIgnoreCase);

        form.Result.WindowPositionX = _settings.WindowPositionX;
        form.Result.WindowPositionY = _settings.WindowPositionY;
        form.Result.FiveHourAlert = _settings.FiveHourAlert.Copy();
        form.Result.WeeklyAlert = _settings.WeeklyAlert.Copy();
        _settings = form.Result;
        Localization.CurrentLanguage = _settings.Language;
        _compactBar.ApplyLanguage();
        ApplyLanguage();
        try
        {
            SettingsStore.Save(_settings);
            StartupService.Apply(_settings.StartWithWindows);
        }
        catch (Exception exception)
        {
            MessageBox.Show(exception.Message, Localization.Text("SettingsSaveError"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        if (executableChanged)
        {
            _client.DisposeAsync().AsTask().GetAwaiter().GetResult();
            _clientSecondary.DisposeAsync().AsTask().GetAwaiter().GetResult();
            _client = new CodexAppServerClient(_settings.CodexExecutable, _settings.CodexAccount1.ResolveCodexHomeDir(1));
            _clientSecondary = new CodexAppServerClient(_settings.CodexExecutable, _settings.CodexAccount2.ResolveCodexHomeDir(2));
            _codexSwitcher = new CodexAccountSwitcher(_settings.CodexExecutable);
        }
        if (agyExecutableChanged)
        {
            _agyClient.Dispose();
            _agyClient = new AntigravityUsageClient(_settings.AgyExecutable);
            _agySwitcher = new AntigravityAccountSwitcher(_settings.AgyExecutable);
        }

        HydrateCodexCaches();
        HydrateAntigravityCaches();
        ApplySettings(startTimer: true);
        UpdateDisplay();
        _ = RefreshAsync(manual: true);
        QueuePrepareSettingsForm();
    }

    private SettingsForm TakePreparedSettingsForm()
    {
        SettingsForm? form = _preparedSettingsForm;
        _preparedSettingsForm = null;
        return form is { IsDisposed: false } ? form : CreateSettingsForm();
    }

    private void SyncCodexPathFromSettingsForm(SettingsForm form)
    {
        _settings.CodexAccount1 = form.Result.CodexAccount1.Copy();
        _settings.CodexAccount2 = form.Result.CodexAccount2.Copy();
        string newCodexExe = string.IsNullOrWhiteSpace(form.Result.CodexExecutable) ? "codex" : form.Result.CodexExecutable.Trim();
        if (!string.Equals(_settings.CodexExecutable, newCodexExe, StringComparison.OrdinalIgnoreCase))
        {
            _settings.CodexExecutable = newCodexExe;
            _client.DisposeAsync().AsTask().GetAwaiter().GetResult();
            _clientSecondary.DisposeAsync().AsTask().GetAwaiter().GetResult();
            _client = new CodexAppServerClient(_settings.CodexExecutable, _settings.CodexAccount1.ResolveCodexHomeDir(1));
            _clientSecondary = new CodexAppServerClient(_settings.CodexExecutable, _settings.CodexAccount2.ResolveCodexHomeDir(2));
            _codexSwitcher = new CodexAccountSwitcher(_settings.CodexExecutable);
        }
        try { SettingsStore.Save(_settings); } catch { }
    }

    private SettingsForm CreateSettingsForm()
    {
        var form = new SettingsForm(_settings);
        form.VisibleChanged += (_, _) =>
        {
            if (!form.Visible || form.Opacity <= 0d || form.IsDisposed)
                return;
            form.BeginInvoke(() => ActivateExistingWindow(form));
        };
        form.PreviewChanged += preview => _compactBar.Preview(preview);
        form.DiagnosticsRequested += (_, _) => CopyDiagnostics();
        form.RefreshCodexStatusRequested += async (_, _) =>
        {
            form.UpdateCodexAccountsStatus(
                _activeCodexEmail, _activeCodexPlanType, _client.HasStoredCredentials(),
                _secondaryCodexEmail, _secondaryCodexPlanType, _clientSecondary.HasStoredCredentials(),
                checking: true);
            form.UpdateCodexDesktopStatus(_desktopCodexEmail, _desktopCodexPlanType, _codexDesktopManager.GetVaultStatus(), busy: true);

            Task<(string? Email, string? PlanType)> t1 = _client.HasStoredCredentials()
                ? _client.RefreshAccountInfoAsync(_lifetimeCancellation.Token)
                : Task.FromResult<(string?, string?)>((null, null));
            Task<(string? Email, string? PlanType)> t2 = _clientSecondary.HasStoredCredentials()
                ? _clientSecondary.RefreshAccountInfoAsync(_lifetimeCancellation.Token)
                : Task.FromResult<(string?, string?)>((null, null));
            Task td = RefreshDesktopAccountInfoNowAsync(_lifetimeCancellation.Token);
            await Task.WhenAll(t1, t2, td);

            var r1 = await t1;
            var r2 = await t2;
            _activeCodexEmail = string.IsNullOrWhiteSpace(r1.Email) ? (_client.HasStoredCredentials() ? _activeCodexEmail : null) : r1.Email.Trim();
            _activeCodexPlanType = string.IsNullOrWhiteSpace(r1.PlanType) ? (_client.HasStoredCredentials() ? _activeCodexPlanType : null) : r1.PlanType.Trim();
            _secondaryCodexEmail = string.IsNullOrWhiteSpace(r2.Email) ? (_clientSecondary.HasStoredCredentials() ? _secondaryCodexEmail : null) : r2.Email.Trim();
            _secondaryCodexPlanType = string.IsNullOrWhiteSpace(r2.PlanType) ? (_clientSecondary.HasStoredCredentials() ? _secondaryCodexPlanType : null) : r2.PlanType.Trim();

            form.UpdateCodexAccountsStatus(
                _activeCodexEmail, _activeCodexPlanType, _client.HasStoredCredentials(),
                _secondaryCodexEmail, _secondaryCodexPlanType, _clientSecondary.HasStoredCredentials(),
                checking: false);
            form.UpdateCodexDesktopStatus(_desktopCodexEmail, _desktopCodexPlanType, _codexDesktopManager.GetVaultStatus(), busy: false);
            await RefreshAsync(manual: true);
        };
        form.SwitchCodexDesktopRequested += slot =>
        {
            SyncCodexPathFromSettingsForm(form);
            _ = SwitchCodexDesktopAsync(slot, forceRebind: false, ownerForm: form);
        };
        form.RebindCodexDesktopRequested += slot =>
        {
            SyncCodexPathFromSettingsForm(form);
            _ = SwitchCodexDesktopAsync(slot, forceRebind: true, ownerForm: form);
        };
        form.CaptureCodexDesktopRequested += slot =>
        {
            SyncCodexPathFromSettingsForm(form);
            _ = CaptureCurrentDesktopToSlotAsync(slot, ownerForm: form);
        };
        form.SwitchCodexAccountRequested += slot =>
        {
            SyncCodexPathFromSettingsForm(form);
            _ = SwitchCodexAccountAsync(slot, ownerForm: form);
        };
        form.LogoutCodexAccountRequested += slot =>
        {
            _ = LogoutCodexAccountAsync(slot, ownerForm: form);
        };
        form.RefreshAntigravityStatusRequested += async (_, _) =>
        {
            form.UpdateActiveAntigravityEmail(_activeAntigravityEmail, checking: true);
            string? previous = _activeAntigravityEmail;
            string? detected = await _agySwitcher.TryGetActiveEmailViaStatusAsync(_lifetimeCancellation.Token);
            if (!string.IsNullOrWhiteSpace(detected))
                _activeAntigravityEmail = detected.Trim();
            form.UpdateActiveAntigravityEmail(_activeAntigravityEmail, checking: false);
            if (!string.Equals(previous, _activeAntigravityEmail, StringComparison.OrdinalIgnoreCase))
                await RefreshAsync(manual: true);
        };
        form.SwitchAntigravityAccountRequested += slot =>
        {
            // Persist any edited account labels/emails/Chrome profiles/CLI paths before switching
            _settings.AntigravityAccount1 = form.Result.AntigravityAccount1.Copy();
            _settings.AntigravityAccount2 = form.Result.AntigravityAccount2.Copy();
            _settings.ShowAntigravityGemini = _settings.AntigravityAccount1.ShowGemini;
            _settings.ShowAntigravityClaude = _settings.AntigravityAccount1.ShowClaude;
            string newAgyExe = string.IsNullOrWhiteSpace(form.Result.AgyExecutable) ? "agy" : form.Result.AgyExecutable.Trim();
            if (!string.Equals(_settings.AgyExecutable, newAgyExe, StringComparison.OrdinalIgnoreCase))
            {
                _settings.AgyExecutable = newAgyExe;
                _agyClient.Dispose();
                _agyClient = new AntigravityUsageClient(_settings.AgyExecutable);
                _agySwitcher = new AntigravityAccountSwitcher(_settings.AgyExecutable);
            }
            _settings.CodexExecutable = string.IsNullOrWhiteSpace(form.Result.CodexExecutable) ? "codex" : form.Result.CodexExecutable.Trim();
            try { SettingsStore.Save(_settings); } catch { }
            _ = SwitchAntigravityAccountAsync(slot, ownerForm: form);
        };
        return form;
    }

    private void PrepareSettingsForm()
    {
        if (_exiting
            || _settingsForm is { IsDisposed: false }
            || _preparedSettingsForm is { IsDisposed: false })
            return;

        SettingsForm form = CreateSettingsForm();
        form.PrepareForFirstShow();
        _preparedSettingsForm = form;
    }

    private void QueuePrepareSettingsForm()
    {
        if (_exiting || _uiDispatcher.IsDisposed || !_uiDispatcher.IsHandleCreated)
            return;
        _uiDispatcher.BeginInvoke(PrepareSettingsForm);
    }

    private void DiscardPreparedSettingsForm()
    {
        _preparedSettingsForm?.Dispose();
        _preparedSettingsForm = null;
        QueuePrepareSettingsForm();
    }

    private void ApplySettings(bool startTimer)
    {
        _usageTimer.Interval = Math.Clamp(_settings.RefreshIntervalSeconds, 30, 1800) * 1000;
        if (startTimer)
            _usageTimer.Start();
        _compactBar.Apply(_settings, _snapshot, _systemSnapshot);
        _settingsForm?.UpdatePreviewData(_snapshot, _systemSnapshot);
    }

    private void ApplyLanguage()
    {
        _statusMenu.Text = Localization.Text("Status");
        _refreshMenu.Text = Localization.Text("Refresh");
        _showBarMenu.Text = Localization.Text("ShowCompactBar");
        _showBarMenu.Checked = _settings.ShowCompactBar;
        _settingsMenu.Text = Localization.Text("Settings");
        _resetPositionMenu.Text = Localization.Text("ResetPosition");
        _exitMenu.Text = Localization.Text("Exit");
    }

    private void ShowSettingsRecovery(SettingsLoadResult result)
    {
        string? title = null;
        string? message = null;
        if (result.Status == SettingsLoadStatus.RecoveredFromBackup)
        {
            title = Localization.Text("SettingsRecoveredTitle");
            message = Localization.Text("SettingsRecoveredMessage");
        }
        else if (result.Status == SettingsLoadStatus.DefaultsAfterCorruption)
        {
            title = Localization.Text("SettingsDefaultsTitle");
            message = Localization.Text("SettingsDefaultsMessage");
        }

        if (title is null || message is null)
            return;
        if (!string.IsNullOrWhiteSpace(result.Detail))
            AppLog.Warning(message + Environment.NewLine + result.Detail);
        _trayIcon.BalloonTipTitle = title;
        _trayIcon.BalloonTipText = message;
        _trayIcon.ShowBalloonTip(10000);
    }

    private void CopyDiagnostics()
    {
        try
        {
            AppServerDiagnosticInfo server = _client.GetDiagnosticInfo();
            string displays = string.Join(
                "; ",
                Screen.AllScreens.Select(
                    (screen, index) =>
                        $"{index + 1}: bounds={screen.Bounds}, working={screen.WorkingArea}, primary={screen.Primary}"));
            string diagnostics = string.Join(Environment.NewLine, new[]
            {
                $"App version: {UpdateService.CurrentVersion}",
                $"Executable: {Environment.ProcessPath}",
                $"Codex executable: {_settings.CodexExecutable}",
                $"App-server status: {(server.IsRunning ? "Running" : "Stopped")}",
                $"App-server failures: {server.ConsecutiveFailures}",
                $"App-server next retry: {server.NextStartAttempt?.ToString("O") ?? "None"}",
                $"Last successful refresh: {_lastSuccessfulRefresh?.ToString("O") ?? "None"}",
                $"Last error: {_snapshot.Error ?? server.LastError ?? "None"}",
                $"Windows: {Environment.OSVersion}",
                $"Process architecture: {RuntimeInformation.ProcessArchitecture}",
                $"UI DPI: {_uiDispatcher.DeviceDpi}",
                $"Displays: {displays}",
                $"Settings: {SettingsStore.SettingsPath}",
                $"Log: {AppLog.LogPath}"
            });
            Clipboard.SetText(diagnostics);
            _settingsForm?.ShowManagementMessage("DiagnosticsCopiedMessage");
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not copy diagnostics.", exception);
            MessageBox.Show(
                $"{ManagementText("DiagnosticsCopyFailed")}{Environment.NewLine}{exception.Message}",
                ManagementText("DiagnosticsCopyFailed"),
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        }
    }

    private async Task HandleSettingsUpdateAsync()
    {
        if (_availableUpdate is null)
            await CheckForUpdatesAsync(showResult: true);
        else
            await InstallUpdateAsync();
    }

    private async Task CheckForUpdatesAsync(bool showResult)
    {
        if (_checkingUpdate || _installingUpdate || _exiting)
            return;

        using var userCancellation = new CancellationTokenSource();
        _activeUpdateCancellation = userCancellation;
        _checkingUpdate = true;
        UpdateSettingsManagementState();
        bool cancelled = false;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(
                _lifetimeCancellation.Token,
                userCancellation.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            UpdateRelease? release = await _updateService.CheckAsync(timeout.Token);
            if (_exiting)
                return;

            _availableUpdate = release;
            if (release is null)
            {
                if (showResult)
                {
                    MessageBox.Show(
                        ManagementText("UpToDateMessage"),
                        ManagementText("UpToDateTitle"),
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                }
                return;
            }

            if (_notifiedUpdateVersion != release.Version)
            {
                _notifiedUpdateVersion = release.Version;
                _trayIcon.BalloonTipTitle = ManagementText("UpdateAvailableTitle");
                _trayIcon.BalloonTipText =
                    ManagementFormat("UpdateAvailableMessage", release.Version.ToString(3));
                _trayIcon.ShowBalloonTip(10000);
            }
        }
        catch (OperationCanceledException) when (_exiting || _lifetimeCancellation.IsCancellationRequested)
        {
        }
        catch (OperationCanceledException) when (userCancellation.IsCancellationRequested)
        {
            cancelled = true;
        }
        catch (Exception exception)
        {
            if (showResult && !_exiting)
            {
                MessageBox.Show(
                    $"{ManagementText("UpdateCheckFailed")}{Environment.NewLine}{exception.Message}",
                    ManagementText("UpdateCheckFailed"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
        }
        finally
        {
            if (ReferenceEquals(_activeUpdateCancellation, userCancellation))
                _activeUpdateCancellation = null;
            _checkingUpdate = false;
            if (!_exiting)
            {
                UpdateSettingsManagementState();
                if (cancelled)
                    _settingsForm?.ShowManagementMessage("UpdateCancelled");
            }
        }
    }

    private async Task InstallUpdateAsync()
    {
        if (_availableUpdate is null || _installingUpdate || _exiting)
            return;

        using var userCancellation = new CancellationTokenSource();
        _activeUpdateCancellation = userCancellation;
        _installingUpdate = true;
        UpdateSettingsManagementState();
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(
                _lifetimeCancellation.Token,
                userCancellation.Token);
            timeout.CancelAfter(TimeSpan.FromMinutes(10));
            string updaterPath = await _updateService.PrepareAsync(_availableUpdate, timeout.Token);
            UpdateService.LaunchInstaller(updaterPath);
            Exit();
        }
        catch (OperationCanceledException) when (!_exiting && userCancellation.IsCancellationRequested)
        {
            _installingUpdate = false;
            if (ReferenceEquals(_activeUpdateCancellation, userCancellation))
                _activeUpdateCancellation = null;
            UpdateSettingsManagementState();
            _settingsForm?.ShowManagementMessage("UpdateCancelled");
        }
        catch (Exception exception)
        {
            _installingUpdate = false;
            if (ReferenceEquals(_activeUpdateCancellation, userCancellation))
                _activeUpdateCancellation = null;
            if (!_exiting)
            {
                UpdateSettingsManagementState();
                MessageBox.Show(
                    $"{ManagementText("UpdateInstallFailed")}{Environment.NewLine}{exception.Message}",
                    ManagementText("UpdateInstallFailed"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        }
    }

    private void UpdateSettingsManagementState(SettingsForm? form = null)
    {
        (form ?? _settingsForm)?.SetManagementState(
            _checkingUpdate,
            _installingUpdate,
            _availableUpdate?.Version,
            UninstallService.IsInstalledApplication());
    }

    private AppLanguage ManagementLanguage =>
        ResolveManagementLanguage(
            _settings.Language,
            _settingsForm is { IsDisposed: false } form
                ? form.DisplayLanguage
                : null);

    internal static AppLanguage ResolveManagementLanguage(
        AppLanguage savedLanguage,
        AppLanguage? openSettingsLanguage) =>
        openSettingsLanguage ?? savedLanguage;

    private string ManagementText(string key) =>
        Localization.Text(ManagementLanguage, key);

    private string ManagementFormat(string key, params object[] args) =>
        Localization.Format(ManagementLanguage, key, args);

    private void Uninstall()
    {
        if (!UninstallService.IsInstalledApplication())
        {
            MessageBox.Show(
                ManagementText("UninstallUnavailable"),
                ManagementText("UninstallTitle"),
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return;
        }

        if (MessageBox.Show(
                ManagementText("UninstallConfirm"),
                ManagementText("UninstallTitle"),
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2) != DialogResult.Yes)
        {
            return;
        }

        DialogResult settingsChoice = MessageBox.Show(
            ManagementText("UninstallDeleteSettings"),
            ManagementText("UninstallTitle"),
            MessageBoxButtons.YesNoCancel,
            MessageBoxIcon.Question,
            MessageBoxDefaultButton.Button2);
        if (settingsChoice == DialogResult.Cancel)
            return;

        try
        {
            UninstallService.Launch(deleteSettings: settingsChoice == DialogResult.Yes);
            Exit();
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not start uninstall.", exception);
            MessageBox.Show(
                $"{ManagementText("UninstallFailed")}{Environment.NewLine}{exception.Message}",
                ManagementText("UninstallTitle"),
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }

    private void Exit()
    {
        if (_exiting)
            return;
        _exiting = true;
        AppLog.Info("Application shutdown started.");
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        _lifetimeCancellation.Cancel();
        _activeUpdateCancellation?.Cancel();
        _settingsForm?.Close();
        _preparedSettingsForm?.Dispose();
        _preparedSettingsForm = null;
        _usageTimer.Stop();
        _systemTimer.Stop();
        _resumeTimer.Stop();
        _updateTimer.Stop();
        _trayIcon.Visible = false;
        _compactBar.Dispose();
        _activityMonitor.Dispose();
        _activityMonitorSecondary.Dispose();
        _activityMonitorDesktop.Dispose();
        _client.DisposeAsync().AsTask().GetAwaiter().GetResult();
        _clientSecondary.DisposeAsync().AsTask().GetAwaiter().GetResult();
        _agyClient.Dispose();
        _claudeCodeClient.Dispose();
        _updateService.Dispose();
        _trayIcon.Dispose();
        _usageTimer.Dispose();
        _systemTimer.Dispose();
        _resumeTimer.Dispose();
        _updateTimer.Dispose();
        _lifetimeCancellation.Dispose();
        _uiDispatcher.Dispose();
        AppLog.Info("Application shutdown completed.");
        ExitThread();
    }

    protected override void ExitThreadCore()
    {
        if (_trayIcon.Visible)
            Exit();
        else
            base.ExitThreadCore();
    }

    private static Color ParseColor(string html, Color fallback)
    {
        return HexColor.ParseOrDefault(html, fallback);
    }

    internal void ActivateSettings() => PostToUi(ShowSettings);

    private static void ActivateExistingWindow(Form form)
    {
        if (form.WindowState == FormWindowState.Minimized)
            form.WindowState = FormWindowState.Normal;

        IntPtr target = GetLastActivePopup(form.Handle);
        if (target == IntPtr.Zero)
            target = form.Handle;
        ShowWindow(target, SwRestore);
        SetForegroundWindow(target);
    }

    private void PostToUi(Action action)
    {
        if (_uiDispatcher.IsDisposed || !_uiDispatcher.IsHandleCreated)
            return;
        if (_uiDispatcher.InvokeRequired)
            _uiDispatcher.BeginInvoke(action);
        else
            action();
    }

    private const int SwRestore = 9;

    private static long GetUserIdleMilliseconds()
    {
        var info = new LastInputInfo { cbSize = (uint)Marshal.SizeOf<LastInputInfo>() };
        if (!GetLastInputInfo(ref info))
            return 0;
        uint elapsed = unchecked((uint)Environment.TickCount - info.dwTime);
        return elapsed;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInputInfo
    {
        public uint cbSize;
        public uint dwTime;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetLastInputInfo(ref LastInputInfo plii);

    [DllImport("user32.dll")]
    private static extern IntPtr GetLastActivePopup(IntPtr window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr window, int command);
}

internal static class TrayIconFactory
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr handle);

    public static Icon LoadAppIcon(int size = 32)
    {
        try
        {
            using Stream? stream = typeof(TrayIconFactory).Assembly.GetManifestResourceStream("AIUsageMonitor.AppIcon.ico");
            if (stream is not null)
                return new Icon(stream, new Size(size, size));
        }
        catch { }

        try
        {
            string? exe = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exe) && File.Exists(exe))
            {
                Icon? associated = Icon.ExtractAssociatedIcon(exe);
                if (associated is not null) return associated;
            }
        }
        catch { }

        return Create(null, Color.FromArgb(0, 114, 178));
    }

    public static Icon Create(double? percentage, Color accent)
    {
        using var bitmap = new Bitmap(32, 32);
        using Graphics graphics = Graphics.FromImage(bitmap);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.Clear(Color.Transparent);

        using var background = new SolidBrush(Color.FromArgb(35, 37, 43));
        using var border = new Pen(accent, 3f);
        graphics.FillEllipse(background, 2, 2, 28, 28);
        graphics.DrawEllipse(border, 3, 3, 26, 26);

        string text = percentage is null ? "--" : $"{Math.Clamp((int)Math.Round(percentage.Value), 0, 100)}";
        float fontSize = text.Length switch { 1 => 12f, 2 => 10f, _ => 8f };
        using var font = new Font("Segoe UI", fontSize, FontStyle.Bold, GraphicsUnit.Pixel);
        using var brush = new SolidBrush(Color.White);
        SizeF size = graphics.MeasureString(text, font);
        graphics.DrawString(text, font, brush, (32 - size.Width) / 2f, (32 - size.Height) / 2f - 1);

        IntPtr handle = bitmap.GetHicon();
        try
        {
            using Icon temporary = Icon.FromHandle(handle);
            return (Icon)temporary.Clone();
        }
        finally
        {
            DestroyIcon(handle);
        }
    }
}
