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

        throw new JsonException($"Invalid PanelId value.");
    }

    public override void Write(Utf8JsonWriter writer, PanelId value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString());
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
    // Kept for settings.json compatibility. SettingsStore migrates these to
    // CodexPalette + Dark/Light.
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

    public static CompactBarPreset Capture(AppSettings settings) => new()
    {
        Style = settings.CompactBarStyle,
        CodexPalette = settings.CodexPalette,
        FollowSystemTheme = settings.FollowSystemTheme,
        PanelOrder = AppSettings.NormalizePanelOrder(settings.PanelOrder),
        ThemeVariant = settings.ThemeVariant,
        ScalePercent = settings.CompactBarScalePercent,
        BackgroundColor = settings.BackgroundColor,
        TransparentBackground = settings.TransparentBackground,
        PercentageMode = settings.PercentageMode,
        ResetTimeDisplayMode = settings.ResetTimeDisplayMode,
        ShowActivityPanel = settings.ShowActivityPanel,
        ActivityPanelPosition = settings.ActivityPanelPosition,
        ActivityDotPositionPercent = settings.ActivityDotPositionPercent,
        ActivityWorkingColor = settings.ActivityWorkingColor,
        ActivityCompletedColor = settings.ActivityCompletedColor,
        ActivityInterruptedColor = settings.ActivityInterruptedColor,
        ActivityUnknownColor = settings.ActivityUnknownColor,
        FiveHour = AppSettings.CopyMetric(settings.FiveHour),
        Weekly = AppSettings.CopyMetric(settings.Weekly),
        GeminiFiveHour = AppSettings.CopyMetric(settings.GeminiFiveHour),
        GeminiWeekly = AppSettings.CopyMetric(settings.GeminiWeekly),
        ClaudeFiveHour = AppSettings.CopyMetric(settings.ClaudeFiveHour),
        ClaudeWeekly = AppSettings.CopyMetric(settings.ClaudeWeekly)
    };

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

    public void ApplyTo(AppSettings settings)
    {
        settings.CompactBarStyle = AppSettings.NormalizeStyle(Style);
        settings.CodexPalette = CodexPalette;
        settings.FollowSystemTheme = FollowSystemTheme;
        settings.PanelOrder = AppSettings.NormalizePanelOrder(PanelOrder);
        settings.ThemeVariant = ThemeVariant;
        settings.CompactBarScalePercent = ScalePercent;
        settings.BackgroundColor = BackgroundColor;
        settings.TransparentBackground = TransparentBackground;
        settings.PercentageMode = PercentageMode;
        settings.ResetTimeDisplayMode = ResetTimeDisplayMode;
        settings.ShowActivityPanel = ShowActivityPanel;
        settings.ActivityPanelPosition = AppSettings.NormalizeActivityPanelPosition(
            settings.CompactBarStyle, ActivityPanelPosition);
        settings.ActivityDotPositionPercent = Math.Clamp(ActivityDotPositionPercent, 0, 100);
        settings.ActivityWorkingColor = ActivityWorkingColor;
        settings.ActivityCompletedColor = ActivityCompletedColor;
        settings.ActivityInterruptedColor = ActivityInterruptedColor;
        settings.ActivityUnknownColor = ActivityUnknownColor;
        AppSettings.CopyMetricInto(FiveHour, settings.FiveHour);
        AppSettings.CopyMetricInto(Weekly, settings.Weekly);
        AppSettings.CopyMetricInto(GeminiFiveHour, settings.GeminiFiveHour);
        AppSettings.CopyMetricInto(GeminiWeekly, settings.GeminiWeekly);
        AppSettings.CopyMetricInto(ClaudeFiveHour, settings.ClaudeFiveHour);
        AppSettings.CopyMetricInto(ClaudeWeekly, settings.ClaudeWeekly);
    }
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
    public const int CurrentSettingsVersion = 4;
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

    public int SettingsVersion { get; set; } = CurrentSettingsVersion;
    public AppLanguage Language { get; set; } = AppLanguage.ChineseSimplified;
    public CompactBarStyle CompactBarStyle { get; set; } = CompactBarStyle.Light;
    public CodexPalette CodexPalette { get; set; } = CodexPalette.Codex;
    public bool FollowSystemTheme { get; set; } = true;
    public PanelId[] PanelOrder { get; set; } = DefaultPanelOrder();
    public ThemeVariant ThemeVariant { get; set; } = ThemeVariant.Light;
    public int CompactBarScalePercent { get; set; } = 100;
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
    // Retained as the migration source for settings written before thresholds were split.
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
    public MetricSettings Weekly { get; set; } = new()
    {
        FillColor = "#77A8FF"
    };
    public MetricSettings GeminiFiveHour { get; set; } = new()
    {
        Enabled = true,
        FillColor = "#5AA9FF"
    };
    public MetricSettings GeminiWeekly { get; set; } = new()
    {
        Enabled = true,
        FillColor = "#A68BFF"
    };
    public MetricSettings ClaudeFiveHour { get; set; } = new()
    {
        Enabled = true,
        FillColor = "#E58E65"
    };
    public MetricSettings ClaudeWeekly { get; set; } = new()
    {
        Enabled = true,
        FillColor = "#F2C66D"
    };
    public CompactBarPreset? Preset1 { get; set; } = CreateInitialPreset();
    public CompactBarPreset? Preset2 { get; set; }
    public CompactBarPreset? Preset3 { get; set; }

    private static CompactBarPreset CreateInitialPreset() => new()
    {
        Style = CompactBarStyle.Light,
        CodexPalette = CodexPalette.Codex,
        FollowSystemTheme = true,
        ThemeVariant = ThemeVariant.Light,
        BackgroundColor = "#0016181C",
        TransparentBackground = true,
        FiveHour = new MetricSettings(),
        Weekly = new MetricSettings { FillColor = "#77A8FF" },
        GeminiFiveHour = new MetricSettings { FillColor = "#5AA9FF" },
        GeminiWeekly = new MetricSettings { FillColor = "#A68BFF" },
        ClaudeFiveHour = new MetricSettings { FillColor = "#E58E65" },
        ClaudeWeekly = new MetricSettings { FillColor = "#F2C66D" }
    };

    public AppSettings Copy() => new()
    {
        SettingsVersion = SettingsVersion,
        Language = Language,
        CompactBarStyle = CompactBarStyle,
        CodexPalette = CodexPalette,
        FollowSystemTheme = FollowSystemTheme,
        PanelOrder = NormalizePanelOrder(PanelOrder),
        ThemeVariant = ThemeVariant,
        CompactBarScalePercent = CompactBarScalePercent,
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
        Preset1 = Preset1?.Copy(),
        Preset2 = Preset2?.Copy(),
        Preset3 = Preset3?.Copy()
    };

    public static PanelId[] DefaultPanelOrder() =>
        [PanelId.FiveHourReset, PanelId.FiveHour, PanelId.GeminiFiveHour, PanelId.ClaudeFiveHour,
         PanelId.WeeklyReset, PanelId.Weekly, PanelId.GeminiWeekly, PanelId.ClaudeWeekly];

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

            if (!valid.Contains(PanelId.FiveHourReset) && !valid.Contains(PanelId.WeeklyReset))
            {
                PanelId[] old = valid.Concat([PanelId.FiveHour, PanelId.Weekly, PanelId.GeminiFiveHour, PanelId.GeminiWeekly])
                    .Distinct().ToArray();
                return [PanelId.FiveHourReset, old[0], old[2], PanelId.ClaudeFiveHour,
                        PanelId.WeeklyReset, old[1], old[3], PanelId.ClaudeWeekly];
            }
        }
        return valid.Concat(DefaultPanelOrder()).Distinct().ToArray();
    }

    public static CompactBarStyle NormalizeStyle(CompactBarStyle style) => style switch
    {
        CompactBarStyle.DarkMinimal or CompactBarStyle.Cards or CompactBarStyle.CircularGauges
            or CompactBarStyle.RoundedCapsules => CompactBarStyle.Light,
        _ when Enum.IsDefined(style) => style,
        _ => CompactBarStyle.Light
    };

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
        MetricPanelIds.Any(id => Metric(id).Enabled) || ShowActivityPanel;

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
        NormalizeStyle(style) == CompactBarStyle.CompactRows
            ? position <= 0 ? 0 : GridColumnCount
            : Math.Clamp(position, 0, GridColumnCount);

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
