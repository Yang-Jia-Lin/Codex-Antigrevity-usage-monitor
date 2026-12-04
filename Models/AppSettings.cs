using System.Text.Json;
using System.Text.Json.Serialization;

namespace CodexUsageMonitor.Models;

[JsonConverter(typeof(PanelIdJsonConverter))]
public enum PanelId
{
    FiveHour = 0,
    Weekly = 1,
    GeminiFiveHour = 2,
    GeminiWeekly = 3,
    ClaudeFiveHour = 4,
    ClaudeWeekly = 5,
    FiveHourReset = 6,
    WeeklyReset = 7,
    CodexActivity = 8
}

internal sealed class PanelIdJsonConverter : JsonConverter<PanelId>
{
    public override PanelId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out int num))
            return (PanelId)num;

        if (reader.TokenType == JsonTokenType.String)
        {
            string? text = reader.GetString();
            if (string.Equals(text, "Cpu", StringComparison.OrdinalIgnoreCase))
                return PanelId.GeminiFiveHour;
            if (string.Equals(text, "Memory", StringComparison.OrdinalIgnoreCase))
                return PanelId.GeminiWeekly;
            if (Enum.TryParse<PanelId>(text, ignoreCase: true, out PanelId parsed))
                return parsed;
        }

        throw new JsonException("Invalid PanelId value.");
    }

    public override void Write(Utf8JsonWriter writer, PanelId value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString());
}

public enum BarLayoutMode
{
    TwoRowGrouped = 0,
    SingleRowFlat = 1
}

public enum DisplayGroupId
{
    Codex = 0,
    Gemini = 1,
    Claude = 2,
    ClaudeCode = 3,
    System = 4
}

public enum DisplayItemId
{
    CodexFiveHour = 0,
    CodexWeekly = 1,
    GeminiFiveHour = 2,
    GeminiWeekly = 3,
    ClaudeFiveHour = 4,
    ClaudeWeekly = 5,
    ClaudeCodeFiveHour = 6,
    ClaudeCodeWeekly = 7,
    Cpu = 8,
    Ram = 9
}

public enum MetricPresentation
{
    PercentOnly,
    BarOnly,
    PercentAndBar
}

public enum PercentageMode
{
    Remaining,
    Used
}

public enum ResetTimeDisplayMode
{
    All = 0,
    CodexOnly = 1,
    AntigravityOnly = 2,
    None = 3
}

public enum CompactBarStyle
{
    DarkMinimal = 0,
    Classic = DarkMinimal,
    LabelBoxes = 1,
    NeonGlow = 2,
    Light = 3,
    Cards = 4,
    CircularGauges = 5,
    CompactRows = 6,
    RoundedCapsules = 7,
    Gradient = 8,
    MinimalIcons = 9
}

public enum ThemeVariant
{
    Dark = 0,
    Light = 1,
    CodexDark = 2,
    CodexLight = 3
}

public enum CodexPalette
{
    Absolutely,
    Ayu,
    Catppuccin,
    Codex,
    Dracula,
    Everforest,
    GitHub,
    Gruvbox,
    Linear,
    Lobster,
    Material,
    Matrix,
    Monokai,
    NightOwl,
    Nord,
    Notion,
    One,
    Oscurange,
    Proof,
    Raycast,
    RosePine,
    Sentry,
    Solarized,
    Temple,
    TokyoNight,
    Vercel,
    VSCodePlus,
    Xcode
}

public enum AppLanguage
{
    English,
    Korean,
    ChineseSimplified,
    Japanese,
    ChineseTraditional
}

public sealed class MetricSettings
{
    public string LabelColor { get; set; } = "";
    public string PercentColor { get; set; } = "";
    public bool ShowResetTime { get; set; } = true;
    public bool ShowResetTimeLabel { get; set; }
    public string ResetTimeColor { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public MetricPresentation Presentation { get; set; } = MetricPresentation.PercentAndBar;
    public string FillColor { get; set; } = "#62D6A7";
    public string TrackColor { get; set; } = "#3A3D45";
}

public sealed class CompactBarPreset
{
    public CompactBarStyle Style { get; set; } = CompactBarStyle.Light;
    public CodexPalette CodexPalette { get; set; } = CodexPalette.Codex;
    public bool FollowSystemTheme { get; set; } = true;
    public PanelId[] PanelOrder { get; set; } = AppSettings.DefaultPanelOrder();
    public ThemeVariant ThemeVariant { get; set; } = ThemeVariant.Light;
    public int ScalePercent { get; set; } = 100;
    public string BackgroundColor { get; set; } = "#0016181C";
    public bool TransparentBackground { get; set; } = true;
    public PercentageMode PercentageMode { get; set; } = PercentageMode.Remaining;
    public ResetTimeDisplayMode ResetTimeDisplayMode { get; set; } = ResetTimeDisplayMode.All;
    public bool ShowActivityPanel { get; set; } = true;
    public int ActivityPanelPosition { get; set; } = AppSettings.GridColumnCount;
    public int ActivityDotPositionPercent { get; set; } = 50;
    public string ActivityWorkingColor { get; set; } = "";
    public string ActivityCompletedColor { get; set; } = "";
    public string ActivityInterruptedColor { get; set; } = "";
    public string ActivityUnknownColor { get; set; } = "";
    public MetricSettings FiveHour { get; set; } = new();
    public MetricSettings Weekly { get; set; } = new() { FillColor = "#77A8FF" };
    public MetricSettings GeminiFiveHour { get; set; } = new() { FillColor = "#5AA9FF" };
    public MetricSettings GeminiWeekly { get; set; } = new() { FillColor = "#A68BFF" };
    public MetricSettings ClaudeFiveHour { get; set; } = new() { FillColor = "#E58E65" };
    public MetricSettings ClaudeWeekly { get; set; } = new() { FillColor = "#F2C66D" };

    public CompactBarPreset Copy() => new()
    {
        Style = Style,
        CodexPalette = CodexPalette,
        FollowSystemTheme = FollowSystemTheme,
        PanelOrder = AppSettings.NormalizePanelOrder(PanelOrder),
        ThemeVariant = ThemeVariant,
        ScalePercent = ScalePercent,
        BackgroundColor = BackgroundColor,
        TransparentBackground = TransparentBackground,
        PercentageMode = PercentageMode,
        ResetTimeDisplayMode = ResetTimeDisplayMode,
        ShowActivityPanel = ShowActivityPanel,
        ActivityPanelPosition = ActivityPanelPosition,
        ActivityDotPositionPercent = ActivityDotPositionPercent,
        ActivityWorkingColor = ActivityWorkingColor,
        ActivityCompletedColor = ActivityCompletedColor,
        ActivityInterruptedColor = ActivityInterruptedColor,
        ActivityUnknownColor = ActivityUnknownColor,
        FiveHour = AppSettings.CopyMetric(FiveHour),
        Weekly = AppSettings.CopyMetric(Weekly),
        GeminiFiveHour = AppSettings.CopyMetric(GeminiFiveHour),
        GeminiWeekly = AppSettings.CopyMetric(GeminiWeekly),
        ClaudeFiveHour = AppSettings.CopyMetric(ClaudeFiveHour),
        ClaudeWeekly = AppSettings.CopyMetric(ClaudeWeekly)
    };
}

public sealed class QuotaAlertState
{
    public DateTimeOffset? ResetsAt { get; set; }
    public bool Notified { get; set; }
    public double LastRemainingPercent { get; set; } = 100;
    public QuotaAlertState Copy() => new() { ResetsAt = ResetsAt, Notified = Notified, LastRemainingPercent = LastRemainingPercent };
}

public sealed class AppSettings
{
    public const int CurrentSettingsVersion = 5;
    public const int GridColumnCount = 4;
    public const int GridSlotCount = GridColumnCount * 2;

    public static readonly PanelId[] MetricPanelIds =
    [
        PanelId.FiveHour,
        PanelId.Weekly,
        PanelId.GeminiFiveHour,
        PanelId.GeminiWeekly,
        PanelId.ClaudeFiveHour,
        PanelId.ClaudeWeekly
    ];

    public static readonly DisplayGroupId[] AllGroupIds =
    [
        DisplayGroupId.Codex,
        DisplayGroupId.Gemini,
        DisplayGroupId.Claude,
        DisplayGroupId.ClaudeCode,
        DisplayGroupId.System
    ];

    public static readonly DisplayItemId[] AllItemIds =
    [
        DisplayItemId.CodexFiveHour,
        DisplayItemId.CodexWeekly,
        DisplayItemId.GeminiFiveHour,
        DisplayItemId.GeminiWeekly,
        DisplayItemId.ClaudeFiveHour,
        DisplayItemId.ClaudeWeekly,
        DisplayItemId.ClaudeCodeFiveHour,
        DisplayItemId.ClaudeCodeWeekly,
        DisplayItemId.Cpu,
        DisplayItemId.Ram
    ];

    public int SettingsVersion { get; set; } = CurrentSettingsVersion;
    public AppLanguage Language { get; set; } = AppLanguage.ChineseSimplified;
    public CompactBarStyle CompactBarStyle { get; set; } = CompactBarStyle.Light;
    public CodexPalette CodexPalette { get; set; } = CodexPalette.Codex;
    public bool FollowSystemTheme { get; set; } = true;
    public PanelId[] PanelOrder { get; set; } = DefaultPanelOrder();
    public BarLayoutMode LayoutMode { get; set; } = BarLayoutMode.TwoRowGrouped;
    public DisplayGroupId[] GroupOrder { get; set; } = DefaultGroupOrder();
    public DisplayItemId[] ItemOrder { get; set; } = DefaultItemOrder();
    public bool EnableCodex { get; set; } = true;
    public bool EnableAntigravity { get; set; } = true;
    public bool ShowAntigravityGemini { get; set; } = true;
    public bool ShowAntigravityClaude { get; set; } = true;
    public bool EnableClaudeCode { get; set; }
    public bool EnableSystemMetrics { get; set; }
    public MetricPresentation GlobalPresentation { get; set; } = MetricPresentation.PercentAndBar;
    public ThemeVariant ThemeVariant { get; set; } = ThemeVariant.Light;
    public int CompactBarScalePercent { get; set; } = 100;
    public int SettingsUiZoomPercent { get; set; } = 100;
    public int SettingsWindowWidth { get; set; } = 880;
    public int SettingsWindowHeight { get; set; } = 740;
    public bool ShowCompactBar { get; set; } = true;
    public string BackgroundColor { get; set; } = "#0016181C";
    public bool TransparentBackground { get; set; } = true;
    public int WindowPositionX { get; set; } = -1;
    public int WindowPositionY { get; set; } = -1;
    public bool StartWithWindows { get; set; }
    public bool AlignToTaskbarEnd { get; set; } = true;
    public bool UseCustomTaskbarPosition { get; set; }
    public int TaskbarPositionPercent { get; set; } = 75;
    public int RefreshIntervalSeconds { get; set; } = 60;
    public int QuotaNotificationPercent { get; set; } = 20;
    public int FiveHourNotificationPercent { get; set; }
    public int WeeklyNotificationPercent { get; set; }
    public QuotaAlertState FiveHourAlert { get; set; } = new();
    public QuotaAlertState WeeklyAlert { get; set; } = new();
    public bool EnableQuotaNotifications { get; set; } = true;
    public bool QuietHoursEnabled { get; set; }
    public int QuietHoursStart { get; set; } = 22;
    public int QuietHoursEnd { get; set; } = 8;
    public PercentageMode PercentageMode { get; set; } = PercentageMode.Remaining;
    public ResetTimeDisplayMode ResetTimeDisplayMode { get; set; } = ResetTimeDisplayMode.All;
    public string CodexExecutable { get; set; } = "codex";
    public string AgyExecutable { get; set; } = "agy";
    public bool ShowActivityPanel { get; set; } = true;
    public int ActivityPanelPosition { get; set; } = GridColumnCount;
    public int ActivityDotPositionPercent { get; set; } = 50;
    public string ActivityWorkingColor { get; set; } = "";
    public string ActivityCompletedColor { get; set; } = "";
    public string ActivityInterruptedColor { get; set; } = "";
    public string ActivityUnknownColor { get; set; } = "";
    public MetricSettings FiveHour { get; set; } = new();
    public MetricSettings Weekly { get; set; } = new() { FillColor = "#77A8FF" };
    public MetricSettings GeminiFiveHour { get; set; } = new() { FillColor = "#5AA9FF" };
    public MetricSettings GeminiWeekly { get; set; } = new() { FillColor = "#A68BFF" };
    public MetricSettings ClaudeFiveHour { get; set; } = new() { FillColor = "#E58E65" };
    public MetricSettings ClaudeWeekly { get; set; } = new() { FillColor = "#F2C66D" };
    public MetricSettings ClaudeCodeFiveHour { get; set; } = new() { FillColor = "#DF7C5B" };
    public MetricSettings ClaudeCodeWeekly { get; set; } = new() { FillColor = "#C992F6" };
    public MetricSettings Cpu { get; set; } = new() { FillColor = "#4CC9B0" };
    public MetricSettings Memory { get; set; } = new() { FillColor = "#F5A962" };
    public CompactBarPreset? Preset1 { get; set; }
    public CompactBarPreset? Preset2 { get; set; }
    public CompactBarPreset? Preset3 { get; set; }

    public AppSettings Copy() => new()
    {
        SettingsVersion = SettingsVersion,
        Language = Language,
        CompactBarStyle = CompactBarStyle,
        CodexPalette = CodexPalette,
        FollowSystemTheme = FollowSystemTheme,
        PanelOrder = NormalizePanelOrder(PanelOrder),
        LayoutMode = LayoutMode,
        GroupOrder = NormalizeGroupOrder(GroupOrder),
        ItemOrder = NormalizeItemOrder(ItemOrder),
        EnableCodex = EnableCodex,
        EnableAntigravity = EnableAntigravity,
        ShowAntigravityGemini = ShowAntigravityGemini,
        ShowAntigravityClaude = ShowAntigravityClaude,
        EnableClaudeCode = EnableClaudeCode,
        EnableSystemMetrics = EnableSystemMetrics,
        GlobalPresentation = GlobalPresentation,
        ThemeVariant = ThemeVariant,
        CompactBarScalePercent = CompactBarScalePercent,
        SettingsUiZoomPercent = SettingsUiZoomPercent,
        SettingsWindowWidth = SettingsWindowWidth,
        SettingsWindowHeight = SettingsWindowHeight,
        ShowCompactBar = ShowCompactBar,
        BackgroundColor = BackgroundColor,
        TransparentBackground = TransparentBackground,
        WindowPositionX = WindowPositionX,
        WindowPositionY = WindowPositionY,
        StartWithWindows = StartWithWindows,
        AlignToTaskbarEnd = AlignToTaskbarEnd,
        UseCustomTaskbarPosition = UseCustomTaskbarPosition,
        TaskbarPositionPercent = TaskbarPositionPercent,
        RefreshIntervalSeconds = RefreshIntervalSeconds,
        QuotaNotificationPercent = QuotaNotificationPercent,
        FiveHourNotificationPercent = FiveHourNotificationPercent,
        WeeklyNotificationPercent = WeeklyNotificationPercent,
        FiveHourAlert = FiveHourAlert.Copy(),
        WeeklyAlert = WeeklyAlert.Copy(),
        EnableQuotaNotifications = EnableQuotaNotifications,
        QuietHoursEnabled = QuietHoursEnabled,
        QuietHoursStart = QuietHoursStart,
        QuietHoursEnd = QuietHoursEnd,
        PercentageMode = PercentageMode,
        ResetTimeDisplayMode = ResetTimeDisplayMode,
        CodexExecutable = CodexExecutable,
        AgyExecutable = AgyExecutable,
        ShowActivityPanel = ShowActivityPanel,
        ActivityPanelPosition = ActivityPanelPosition,
        ActivityDotPositionPercent = ActivityDotPositionPercent,
        ActivityWorkingColor = ActivityWorkingColor,
        ActivityCompletedColor = ActivityCompletedColor,
        ActivityInterruptedColor = ActivityInterruptedColor,
        ActivityUnknownColor = ActivityUnknownColor,
        FiveHour = CopyMetric(FiveHour),
        Weekly = CopyMetric(Weekly),
        GeminiFiveHour = CopyMetric(GeminiFiveHour),
        GeminiWeekly = CopyMetric(GeminiWeekly),
        ClaudeFiveHour = CopyMetric(ClaudeFiveHour),
        ClaudeWeekly = CopyMetric(ClaudeWeekly),
        ClaudeCodeFiveHour = CopyMetric(ClaudeCodeFiveHour),
        ClaudeCodeWeekly = CopyMetric(ClaudeCodeWeekly),
        Cpu = CopyMetric(Cpu),
        Memory = CopyMetric(Memory),
        Preset1 = Preset1?.Copy(),
        Preset2 = Preset2?.Copy(),
        Preset3 = Preset3?.Copy()
    };

    public static PanelId[] DefaultPanelOrder() =>
        [PanelId.FiveHourReset, PanelId.FiveHour, PanelId.GeminiFiveHour, PanelId.ClaudeFiveHour,
         PanelId.WeeklyReset, PanelId.Weekly, PanelId.GeminiWeekly, PanelId.ClaudeWeekly];

    public static DisplayGroupId[] DefaultGroupOrder() =>
        [DisplayGroupId.Codex, DisplayGroupId.Gemini, DisplayGroupId.Claude, DisplayGroupId.ClaudeCode, DisplayGroupId.System];

    public static DisplayItemId[] DefaultItemOrder() =>
        [
            DisplayItemId.CodexFiveHour, DisplayItemId.CodexWeekly,
            DisplayItemId.GeminiFiveHour, DisplayItemId.GeminiWeekly,
            DisplayItemId.ClaudeFiveHour, DisplayItemId.ClaudeWeekly,
            DisplayItemId.ClaudeCodeFiveHour, DisplayItemId.ClaudeCodeWeekly,
            DisplayItemId.Cpu, DisplayItemId.Ram
        ];

    public static DisplayGroupId[] NormalizeGroupOrder(DisplayGroupId[]? order) =>
        (order ?? []).Where(Enum.IsDefined).Concat(DefaultGroupOrder()).Distinct().ToArray();

    public static DisplayItemId[] NormalizeItemOrder(DisplayItemId[]? order) =>
        (order ?? []).Where(Enum.IsDefined).Concat(DefaultItemOrder()).Distinct().ToArray();

    public static PanelId[] NormalizePanelOrder(PanelId[]? order)
    {
        PanelId[] valid = (order ?? []).Where(id => (uint)(int)id < GridSlotCount).Distinct().ToArray();
        if (valid.Length == 0) return DefaultPanelOrder();
        if (!valid.Contains(PanelId.ClaudeFiveHour) && !valid.Contains(PanelId.ClaudeWeekly))
        {
            if (valid.Length == 6 && valid.Contains(PanelId.FiveHourReset) && valid.Contains(PanelId.WeeklyReset))
            {
                return [valid[0], valid[1], valid[2], PanelId.ClaudeFiveHour,
                        valid[3], valid[4], valid[5], PanelId.ClaudeWeekly];
            }
        }
        return valid.Concat(DefaultPanelOrder()).Distinct().ToArray();
    }

    public static CompactBarStyle NormalizeStyle(CompactBarStyle style) => style switch
    {
        CompactBarStyle.DarkMinimal or CompactBarStyle.Cards or CompactBarStyle.CircularGauges
            or CompactBarStyle.RoundedCapsules or CompactBarStyle.CompactRows or CompactBarStyle.MinimalIcons => CompactBarStyle.Light,
        _ when Enum.IsDefined(style) => style,
        _ => CompactBarStyle.Light
    };

    public bool IsGroupEnabled(DisplayGroupId group) => group switch
    {
        DisplayGroupId.Codex => EnableCodex,
        DisplayGroupId.Gemini => EnableAntigravity && ShowAntigravityGemini,
        DisplayGroupId.Claude => EnableAntigravity && ShowAntigravityClaude,
        DisplayGroupId.ClaudeCode => EnableClaudeCode,
        DisplayGroupId.System => EnableSystemMetrics,
        _ => false
    };

    public bool IsItemEnabled(DisplayItemId item) => item switch
    {
        DisplayItemId.CodexFiveHour => EnableCodex && FiveHour.Enabled,
        DisplayItemId.CodexWeekly => EnableCodex && Weekly.Enabled,
        DisplayItemId.GeminiFiveHour => EnableAntigravity && ShowAntigravityGemini && GeminiFiveHour.Enabled,
        DisplayItemId.GeminiWeekly => EnableAntigravity && ShowAntigravityGemini && GeminiWeekly.Enabled,
        DisplayItemId.ClaudeFiveHour => EnableAntigravity && ShowAntigravityClaude && ClaudeFiveHour.Enabled,
        DisplayItemId.ClaudeWeekly => EnableAntigravity && ShowAntigravityClaude && ClaudeWeekly.Enabled,
        DisplayItemId.ClaudeCodeFiveHour => EnableClaudeCode && ClaudeCodeFiveHour.Enabled,
        DisplayItemId.ClaudeCodeWeekly => EnableClaudeCode && ClaudeCodeWeekly.Enabled,
        DisplayItemId.Cpu => EnableSystemMetrics && Cpu.Enabled,
        DisplayItemId.Ram => EnableSystemMetrics && Memory.Enabled,
        _ => false
    };

    public MetricSettings MetricFor(DisplayItemId item) => item switch
    {
        DisplayItemId.CodexFiveHour => FiveHour,
        DisplayItemId.CodexWeekly => Weekly,
        DisplayItemId.GeminiFiveHour => GeminiFiveHour,
        DisplayItemId.GeminiWeekly => GeminiWeekly,
        DisplayItemId.ClaudeFiveHour => ClaudeFiveHour,
        DisplayItemId.ClaudeWeekly => ClaudeWeekly,
        DisplayItemId.ClaudeCodeFiveHour => ClaudeCodeFiveHour,
        DisplayItemId.ClaudeCodeWeekly => ClaudeCodeWeekly,
        DisplayItemId.Cpu => Cpu,
        _ => Memory
    };

    public IEnumerable<MetricSettings> AllMetrics() =>
        [FiveHour, Weekly, GeminiFiveHour, GeminiWeekly, ClaudeFiveHour, ClaudeWeekly, ClaudeCodeFiveHour, ClaudeCodeWeekly, Cpu, Memory];

    public MetricSettings Metric(PanelId id) => id switch
    {
        PanelId.FiveHour or PanelId.FiveHourReset => FiveHour,
        PanelId.Weekly or PanelId.WeeklyReset => Weekly,
        PanelId.GeminiFiveHour => GeminiFiveHour,
        PanelId.GeminiWeekly => GeminiWeekly,
        PanelId.ClaudeFiveHour => ClaudeFiveHour,
        _ => ClaudeWeekly
    };

    public bool HasAnyMetricEnabled() =>
        AllItemIds.Any(IsItemEnabled) || (EnableCodex && ShowActivityPanel);

    public bool ShouldShowResetTime(DisplayItemId item) => ResetTimeDisplayMode switch
    {
        ResetTimeDisplayMode.All => item is not (DisplayItemId.Cpu or DisplayItemId.Ram),
        ResetTimeDisplayMode.CodexOnly => item is DisplayItemId.CodexFiveHour or DisplayItemId.CodexWeekly,
        ResetTimeDisplayMode.AntigravityOnly => item is DisplayItemId.GeminiFiveHour or DisplayItemId.GeminiWeekly
            or DisplayItemId.ClaudeFiveHour or DisplayItemId.ClaudeWeekly,
        _ => false
    };

    public bool ShouldShowResetTime(PanelId id) => ResetTimeDisplayMode switch
    {
        ResetTimeDisplayMode.All => id is PanelId.FiveHour or PanelId.Weekly
            or PanelId.GeminiFiveHour or PanelId.GeminiWeekly
            or PanelId.ClaudeFiveHour or PanelId.ClaudeWeekly,
        ResetTimeDisplayMode.CodexOnly => id is PanelId.FiveHour or PanelId.Weekly,
        ResetTimeDisplayMode.AntigravityOnly => id is PanelId.GeminiFiveHour or PanelId.GeminiWeekly
            or PanelId.ClaudeFiveHour or PanelId.ClaudeWeekly,
        _ => false
    };

    public void NormalizeActivityPanel()
    {
        ActivityPanelPosition = NormalizeActivityPanelPosition(CompactBarStyle, ActivityPanelPosition);
        ActivityDotPositionPercent = Math.Clamp(ActivityDotPositionPercent, 0, 100);
    }

    public static int NormalizeActivityPanelPosition(CompactBarStyle style, int position) =>
        Math.Clamp(position, 0, GridColumnCount);

    public int NotificationPercent(PanelId id)
    {
        int configured = id == PanelId.FiveHour ? FiveHourNotificationPercent : WeeklyNotificationPercent;
        return Math.Clamp(configured is >= 1 and <= 99 ? configured : QuotaNotificationPercent, 1, 99);
    }

    public void SwapPanels(PanelId first, PanelId second)
    {
        PanelOrder = NormalizePanelOrder(PanelOrder);
        int a = Array.IndexOf(PanelOrder, first), b = Array.IndexOf(PanelOrder, second);
        if (a >= 0 && b >= 0)
            (PanelOrder[a], PanelOrder[b]) = (PanelOrder[b], PanelOrder[a]);
    }

    public static void ApplyDefaultMetricColors(AppSettings settings)
    {
        settings.FiveHour.FillColor = "#62D6A7";
        settings.Weekly.FillColor = "#77A8FF";
        settings.GeminiFiveHour.FillColor = "#5AA9FF";
        settings.GeminiWeekly.FillColor = "#A68BFF";
        settings.ClaudeFiveHour.FillColor = "#E58E65";
        settings.ClaudeWeekly.FillColor = "#F2C66D";
        settings.ClaudeCodeFiveHour.FillColor = "#DF7C5B";
        settings.ClaudeCodeWeekly.FillColor = "#C992F6";
        settings.Cpu.FillColor = "#4CC9B0";
        settings.Memory.FillColor = "#F5A962";
        foreach (MetricSettings metric in settings.AllMetrics())
        {
            metric.LabelColor = "";
            metric.PercentColor = "";
            metric.ResetTimeColor = "";
        }
    }

    internal static MetricSettings CopyMetric(MetricSettings source) => new()
    {
        LabelColor = source.LabelColor,
        PercentColor = source.PercentColor,
        ShowResetTime = source.ShowResetTime,
        ShowResetTimeLabel = source.ShowResetTimeLabel,
        ResetTimeColor = source.ResetTimeColor,
        Enabled = source.Enabled,
        Presentation = source.Presentation,
        FillColor = source.FillColor,
        TrackColor = source.TrackColor
    };

    internal static void CopyMetricInto(MetricSettings source, MetricSettings destination)
    {
        destination.LabelColor = source.LabelColor;
        destination.PercentColor = source.PercentColor;
        destination.ShowResetTime = source.ShowResetTime;
        destination.ShowResetTimeLabel = source.ShowResetTimeLabel;
        destination.ResetTimeColor = source.ResetTimeColor;
        destination.Enabled = source.Enabled;
        destination.Presentation = source.Presentation;
        destination.FillColor = source.FillColor;
        destination.TrackColor = source.TrackColor;
    }
}
