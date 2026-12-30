using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using CodexUsageMonitor.Models;
using CodexUsageMonitor.Services;

namespace CodexUsageMonitor.UI;

internal static class CompactBarRenderer
{
    private const int GridRowHeight = 22;
    private const int SingleRowHeight = 24;
    private const int ProviderIconSlotWidth = 20;
    private const int SingleRowIconWidth = 17;
    private const int ProviderColumnGap = 6;
    private static readonly string[] LinearPanelTitles = ["5H", "WK", "00m", "00h", "00d", "CPU", "RAM"];

    internal enum Element { Panel, Label, Bar, Percent, ResetTime, ActivityDot }
    internal enum ProviderKind { ChatGpt, ChatGpt2, Gemini, Claude, Gemini2, Claude2, ClaudeCode, System }
    internal sealed record HitRegion(PanelId Panel, Element Element, Rectangle Bounds);
    internal sealed record PanelLayout(PanelId Panel, Rectangle Bounds, Rectangle Content, Rectangle Reset);
    internal sealed record ProviderColumnBounds(ProviderKind Provider, Rectangle Bounds);

    private readonly record struct MetricRowVisual(
        DisplayItemId ItemId,
        ProviderKind Provider,
        string Title,
        double? Percent,
        MetricSettings Settings,
        bool IsStandby = false);

    private sealed record ComputedBar(
        List<ProviderColumnBounds> HoverColumns,
        List<(ProviderKind Provider, Rectangle Bounds, bool DrawDividerBefore, int DividerX, int DividerTop, int DividerBottom, bool IsStandby)> Badges,
        List<(MetricRowVisual Row, Rectangle Bounds, bool IsSystem)> Rows,
        Rectangle ActivityBounds,
        Size TotalSize);

    internal static string FormatResetTime(DateTimeOffset? resetsAt, bool weekly, DateTimeOffset now)
    {
        if (resetsAt is null) return "--";
        TimeSpan remaining = resetsAt.Value - now;
        if (weekly && remaining.TotalDays >= 1) return $"{(int)remaining.TotalDays:00}d";
        if (remaining.TotalHours >= 1) return $"{(int)remaining.TotalHours:00}h";
        return $"{Math.Max(0, (int)remaining.TotalMinutes):00}m";
    }

    internal static string FormatResetTooltip(
        UsageSnapshot snapshot,
        AppLanguage language,
        CodexActivityState? activityState = null,
        PercentageMode percentageMode = PercentageMode.Remaining)
    {
        string FormatWindow(string label, QuotaWindow? window)
        {
            if (window is null) return $"{label} --%";
            double pct = percentageMode == PercentageMode.Remaining ? window.RemainingPercent : window.UsedPercent;
            string pctText = $"{Math.Round(pct):0}%";
            if (window.ResetsAt is null) return $"{label} {pctText}";
            string resetAt = Localization.Format(language, "ResetAt",
                window.ResetsAt.Value.ToLocalTime().ToString("MM-dd HH:mm", CultureInfo.InvariantCulture));
            return $"{label} {pctText} ({resetAt})";
        }

        AntigravityUsageSnapshot? agy = snapshot.Antigravity;
        var lines = new List<string>(4)
        {
            $"ChatGPT · {FormatWindow("5H", snapshot.FiveHour)} · {FormatWindow("WK", snapshot.Weekly)}",
            $"Gemini · {FormatWindow("5H", agy?.GeminiFiveHour)} · {FormatWindow("WK", agy?.GeminiWeekly)}",
            $"Claude · {FormatWindow("5H", agy?.ClaudeFiveHour)} · {FormatWindow("WK", agy?.ClaudeWeekly)}"
        };
        return string.Join(Environment.NewLine, lines);
    }

    internal static List<ProviderColumnBounds> GetProviderColumns(AppSettings settings, float scale, int taskbarHeight) =>
        ComputeBar(settings, null, null, scale).HoverColumns;

    public static Size CalculateSize(AppSettings settings, float scale, int taskbarHeight) =>
        ComputeBar(settings, null, null, scale).TotalSize;

    public static void Draw(Graphics graphics, Size size, AppSettings settings, UsageSnapshot snapshot,
        SystemUsageSnapshot systemUsage, float scale, bool themeResolved = false) =>
        DrawWithRegions(graphics, size, settings, snapshot, systemUsage, scale, themeResolved: themeResolved);

    internal static void DrawWithRegions(Graphics graphics, Size size, AppSettings settings, UsageSnapshot snapshot,
        SystemUsageSnapshot systemUsage, float scale, List<HitRegion>? regions = null, bool themeResolved = false,
        CodexActivityState activityState = CodexActivityState.Unknown, bool activityPulseBright = true) =>
        DrawWithRegions(graphics, size, settings, snapshot, systemUsage, scale, regions, themeResolved,
            new ProviderActivityStates(activityState, CodexActivityState.Unknown, CodexActivityState.Unknown), activityPulseBright);

    internal static void DrawWithRegions(Graphics graphics, Size size, AppSettings settings, UsageSnapshot snapshot,
        SystemUsageSnapshot systemUsage, float scale, List<HitRegion>? regions, bool themeResolved,
        ProviderActivityStates activityStates, bool activityPulseBright = true)
    {
        if (!themeResolved)
            settings = AppearanceTheme.Resolve(settings);

        ComputedBar bar = ComputeBar(settings, snapshot, systemUsage, scale);
        graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        graphics.TextContrast = 0;

        DrawBackground(graphics, size, settings, bar, scale);

        bool lightTheme = CompactBarTheme.IsLight(settings.ThemeVariant);
        Color foreground = CompactBarTheme.Foreground(settings.CodexPalette, settings.ThemeVariant);
        Color barBg = HexColor.ParseOrDefault(settings.BackgroundColor, lightTheme ? Color.FromArgb(245, 247, 250) : Color.FromArgb(24, 26, 31));
        bool twoCodex = settings.HasTwoCodexAccountsEnabled();
        bool twoAgy = settings.HasTwoAntigravityAccountsEnabled();

        foreach (var badge in bar.Badges)
        {
            if (badge.DrawDividerBefore)
            {
                using var dividerPen = new Pen(Color.FromArgb(lightTheme ? 38 : 42, foreground), Math.Max(1f, scale));
                graphics.DrawLine(dividerPen, badge.DividerX, badge.DividerTop, badge.DividerX, badge.DividerBottom);
            }
            if (!badge.Bounds.IsEmpty)
            {
                int maxIcon = settings.LayoutMode == BarLayoutMode.SingleRowFlat ? S(14, scale) : S(16, scale);
                int iconSize = Math.Min(
                    Math.Max(S(11, scale), badge.Bounds.Width - S(3, scale)),
                    Math.Max(S(11, scale), Math.Min(maxIcon, badge.Bounds.Height - S(4, scale))));
                var iconRect = new Rectangle(
                    badge.Bounds.X + (badge.Bounds.Width - iconSize) / 2,
                    badge.Bounds.Y + (badge.Bounds.Height - iconSize) / 2,
                    iconSize,
                    iconSize);
                bool showBadge = badge.Provider is ProviderKind.ChatGpt or ProviderKind.ChatGpt2 ? twoCodex : twoAgy;
                DrawProviderIcon(graphics, badge.Provider, iconRect, lightTheme, scale, showBadge, badge.IsStandby);

                // Top-right micro activity dot on active live AI providers (symmetrical with bottom-right 1/2 badge).
                if (settings.ShowActivityPanel && !badge.IsStandby && badge.Provider is not (ProviderKind.System or ProviderKind.ClaudeCode))
                {
                    CodexActivityState providerState = badge.Provider switch
                    {
                        ProviderKind.ChatGpt => activityStates.Codex1,
                        ProviderKind.ChatGpt2 => activityStates.Codex2,
                        _ => activityStates.Antigravity
                    };
                    DrawActivityCornerDot(graphics, iconRect, settings, providerState, lightTheme, barBg, scale, activityPulseBright);
                }
            }
        }

        using var primaryFont = new Font("Segoe UI", 9.5f, FontStyle.Bold, GraphicsUnit.Point);
        int maxAiTitleWidth = Math.Max(S(24, scale), new[] { "5H", "WK", "00m", "00h", "00d" }
            .Max(title => MeasureThemeTextWidth(graphics, title, primaryFont)));
        int maxSysTitleWidth = Math.Max(S(29, scale), new[] { "CPU", "RAM" }
            .Max(title => MeasureThemeTextWidth(graphics, title, primaryFont)));

        LinearStyle style = settings.CompactBarStyle switch
        {
            CompactBarStyle.LabelBoxes => LinearStyle.LabelBoxes,
            CompactBarStyle.NeonGlow => LinearStyle.Neon,
            CompactBarStyle.Gradient => LinearStyle.Gradient,
            _ => LinearStyle.Light
        };

        foreach (var (row, bounds, isSystem) in bar.Rows)
        {
            int titleWidth = isSystem ? maxSysTitleWidth : maxAiTitleWidth;
            DrawLinearMetric(graphics, bounds, row, style, settings.GlobalPresentation,
                settings.ThemeVariant, settings.CodexPalette, scale, primaryFont, titleWidth);
        }
    }

    private static ComputedBar ComputeBar(
        AppSettings settings,
        UsageSnapshot? snapshot,
        SystemUsageSnapshot? systemUsage,
        float scale)
    {
        var hoverColumns = new List<ProviderColumnBounds>(10);
        var badges = new List<(ProviderKind, Rectangle, bool, int, int, int, bool)>(10);
        var rows = new List<(MetricRowVisual, Rectangle, bool)>(14);

        int outerPad = S(2, scale);
        int colGap = S(ProviderColumnGap, scale);

        if (settings.LayoutMode == BarLayoutMode.SingleRowFlat)
        {
            int rowH = S(SingleRowHeight, scale);
            int iconW = S(SingleRowIconWidth, scale);
            int iconGap = S(1, scale);
            int itemGap = S(4, scale);
            DisplayItemId[] order = AppSettings.NormalizeItemOrder(settings.ItemOrder);

            int cursorX = outerPad;
            ProviderKind? prevProvider = null;
            int visibleCount = 0;

            foreach (DisplayItemId itemId in order)
            {
                if (!settings.IsItemEnabled(itemId))
                    continue;

                MetricRowVisual visual = BuildRowVisual(itemId, settings, snapshot, systemUsage);
                bool newProvider = prevProvider is null || prevProvider.Value != visual.Provider;
                int itemStartX = cursorX;

                if (visibleCount > 0)
                {
                    if (newProvider)
                    {
                        int dividerX = cursorX + colGap / 2;
                        badges.Add((visual.Provider, Rectangle.Empty, true, dividerX, outerPad + S(4, scale), outerPad + rowH - S(4, scale), visual.IsStandby));
                        cursorX += colGap;
                    }
                    else
                    {
                        cursorX += itemGap;
                    }
                }

                itemStartX = cursorX;
                if (newProvider)
                {
                    badges.Add((visual.Provider, new Rectangle(cursorX, outerPad, iconW, rowH), false, 0, 0, 0, visual.IsStandby));
                    cursorX += iconW + iconGap;
                }

                bool isSystem = itemId is DisplayItemId.Cpu or DisplayItemId.Ram;
                int cellW = S(CellWidthFor(settings.GlobalPresentation, settings.CompactBarStyle, isSystem), scale);
                var bounds = new Rectangle(cursorX, outerPad, cellW, rowH);
                rows.Add((visual, bounds, isSystem));
                cursorX += cellW;

                hoverColumns.Add(new ProviderColumnBounds(visual.Provider,
                    new Rectangle(itemStartX, outerPad, cursorX - itemStartX, rowH)));

                prevProvider = visual.Provider;
                visibleCount++;
            }

            Size total = visibleCount == 0
                ? new Size(1, 1)
                : new Size(cursorX + outerPad, rowH + outerPad * 2);
            return new ComputedBar(hoverColumns, badges, rows, Rectangle.Empty, total);
        }
        else
        {
            int rowH = S(GridRowHeight, scale);
            int rowGap = S(2, scale);
            int iconW = S(ProviderIconSlotWidth, scale);
            int iconGap = S(1, scale);
            DisplayGroupId[] groupOrder = AppSettings.NormalizeGroupOrder(settings.GroupOrder);

            var activeGroups = new List<(DisplayGroupId Group, DisplayItemId? Top, DisplayItemId? Bottom)>(5);
            foreach (DisplayGroupId group in groupOrder)
            {
                if (!settings.IsGroupEnabled(group))
                    continue;
                (DisplayItemId topId, DisplayItemId bottomId) = GroupItems(group);
                DisplayItemId? top = settings.IsItemEnabled(topId) ? topId : null;
                DisplayItemId? bottom = settings.IsItemEnabled(bottomId) ? bottomId : null;
                if (top is null && bottom is null)
                    continue;
                activeGroups.Add((group, top, bottom));
            }

            bool anyTop = activeGroups.Any(g => g.Top is not null);
            bool anyBottom = activeGroups.Any(g => g.Bottom is not null);
            int totalContentH = (anyTop && anyBottom) ? rowH * 2 + rowGap : rowH;

            int cursorX = outerPad;
            for (int i = 0; i < activeGroups.Count; i++)
            {
                var (group, topId, bottomId) = activeGroups[i];
                ProviderKind provider = GroupToProvider(group);
                bool isSystem = group == DisplayGroupId.System;

                int dividerX = cursorX + colGap / 2;
                bool drawDivider = i > 0;
                if (i > 0) cursorX += colGap;

                int colStartX = cursorX;
                bool isStandby = IsProviderStandby(provider, settings, snapshot);
                badges.Add((provider, new Rectangle(cursorX, outerPad, iconW, totalContentH),
                    drawDivider, dividerX, outerPad + S(4, scale), outerPad + totalContentH - S(4, scale), isStandby));
                cursorX += iconW + iconGap;

                int cellW = S(CellWidthFor(settings.GlobalPresentation, settings.CompactBarStyle, isSystem), scale);
                if (topId is { } t)
                {
                    MetricRowVisual visual = BuildRowVisual(t, settings, snapshot, systemUsage);
                    rows.Add((visual, new Rectangle(cursorX, outerPad, cellW, rowH), isSystem));
                }
                if (bottomId is { } b)
                {
                    int y = outerPad + (anyTop ? rowH + rowGap : 0);
                    MetricRowVisual visual = BuildRowVisual(b, settings, snapshot, systemUsage);
                    rows.Add((visual, new Rectangle(cursorX, y, cellW, rowH), isSystem));
                }
                cursorX += cellW;

                hoverColumns.Add(new ProviderColumnBounds(provider,
                    new Rectangle(colStartX, outerPad, cursorX - colStartX, totalContentH)));
            }

            Size total = activeGroups.Count == 0
                ? new Size(1, 1)
                : new Size(cursorX + outerPad, totalContentH + outerPad * 2);
            return new ComputedBar(hoverColumns, badges, rows, Rectangle.Empty, total);
        }
    }

    private static int CellWidthFor(MetricPresentation presentation, CompactBarStyle style, bool isSystem)
    {
        int baseWidth = presentation switch
        {
            MetricPresentation.PercentOnly => isSystem ? 74 : 68,
            MetricPresentation.BarOnly => isSystem ? 94 : 88,
            _ => isSystem ? 122 : 116
        };
        if (style == CompactBarStyle.LabelBoxes)
            baseWidth += 6;
        return baseWidth;
    }

    private static (DisplayItemId Top, DisplayItemId Bottom) GroupItems(DisplayGroupId group) => group switch
    {
        DisplayGroupId.Codex => (DisplayItemId.CodexFiveHour, DisplayItemId.CodexWeekly),
        DisplayGroupId.Codex2 => (DisplayItemId.Codex2FiveHour, DisplayItemId.Codex2Weekly),
        DisplayGroupId.Gemini => (DisplayItemId.GeminiFiveHour, DisplayItemId.GeminiWeekly),
        DisplayGroupId.Claude => (DisplayItemId.ClaudeFiveHour, DisplayItemId.ClaudeWeekly),
        DisplayGroupId.Gemini2 => (DisplayItemId.Gemini2FiveHour, DisplayItemId.Gemini2Weekly),
        DisplayGroupId.Claude2 => (DisplayItemId.Claude2FiveHour, DisplayItemId.Claude2Weekly),
        DisplayGroupId.ClaudeCode => (DisplayItemId.ClaudeCodeFiveHour, DisplayItemId.ClaudeCodeWeekly),
        _ => (DisplayItemId.Cpu, DisplayItemId.Ram)
    };

    private static ProviderKind GroupToProvider(DisplayGroupId group) => group switch
    {
        DisplayGroupId.Codex => ProviderKind.ChatGpt,
        DisplayGroupId.Codex2 => ProviderKind.ChatGpt2,
        DisplayGroupId.Gemini => ProviderKind.Gemini,
        DisplayGroupId.Claude => ProviderKind.Claude,
        DisplayGroupId.Gemini2 => ProviderKind.Gemini2,
        DisplayGroupId.Claude2 => ProviderKind.Claude2,
        DisplayGroupId.ClaudeCode => ProviderKind.ClaudeCode,
        _ => ProviderKind.System
    };

    private static bool IsProviderStandby(ProviderKind provider, AppSettings settings, UsageSnapshot? snapshot)
    {
        if (snapshot is null)
            return false;
        return provider switch
        {
            ProviderKind.ChatGpt => settings.HasTwoCodexAccountsEnabled() && (snapshot.CodexPrimary is null || !snapshot.CodexPrimary.HasAnyQuota || snapshot.CodexPrimary.IsCached),
            ProviderKind.ChatGpt2 => settings.HasTwoCodexAccountsEnabled() && (snapshot.CodexSecondary is null || !snapshot.CodexSecondary.HasAnyQuota || snapshot.CodexSecondary.IsCached),
            ProviderKind.Gemini or ProviderKind.Claude => settings.HasTwoAntigravityAccountsEnabled() && (snapshot.Antigravity is { IsCached: true }),
            ProviderKind.Gemini2 or ProviderKind.Claude2 => settings.HasTwoAntigravityAccountsEnabled() && (snapshot.AntigravitySecondary is null or { IsCached: true }),
            _ => false
        };
    }

    private static MetricRowVisual BuildRowVisual(
        DisplayItemId itemId,
        AppSettings settings,
        UsageSnapshot? snapshot,
        SystemUsageSnapshot? systemUsage)
    {
        double? PercentOf(QuotaWindow? window) => window is null
            ? null
            : settings.PercentageMode == PercentageMode.Remaining
                ? window.RemainingPercent
                : window.UsedPercent;

        DateTimeOffset now = DateTimeOffset.Now;
        string LabelFor(string fallback, QuotaWindow? window, bool isWeekly)
        {
            if (!settings.ShouldShowResetTime(itemId) || window?.ResetsAt is null)
                return fallback;
            return FormatResetTime(window.ResetsAt, isWeekly, now);
        }

        CodexAccountUsageSnapshot? codex1 = snapshot?.CodexPrimary?.ProjectCachedAt(now);
        CodexAccountUsageSnapshot? codex2 = snapshot?.CodexSecondary?.ProjectCachedAt(now);
        QuotaWindow? c1Five = codex1 is not null ? codex1.FiveHour : snapshot?.FiveHour;
        QuotaWindow? c1Weekly = codex1 is not null ? codex1.Weekly : snapshot?.Weekly;
        AntigravityUsageSnapshot? agy1 = snapshot?.Antigravity?.ProjectCachedAt(now);
        AntigravityUsageSnapshot? agy2 = snapshot?.AntigravitySecondary?.ProjectCachedAt(now);
        ClaudeCodeUsageSnapshot? cc = snapshot?.ClaudeCode;
        MetricSettings metricSettings = settings.MetricFor(itemId);
        bool twoCodex = settings.HasTwoCodexAccountsEnabled();
        bool codexStandby1 = twoCodex && (codex1 is null || !codex1.HasAnyQuota || codex1.IsCached);
        bool codexStandby2 = twoCodex && (codex2 is null || !codex2.HasAnyQuota || codex2.IsCached);
        bool twoAccounts = settings.HasTwoAntigravityAccountsEnabled();
        bool standby1 = twoAccounts && (agy1 is { IsCached: true });
        bool standby2 = twoAccounts && (agy2 is null or { IsCached: true });

        return itemId switch
        {
            DisplayItemId.CodexFiveHour => new(itemId, ProviderKind.ChatGpt, LabelFor("5H", c1Five, false), PercentOf(c1Five), metricSettings, codexStandby1),
            DisplayItemId.CodexWeekly => new(itemId, ProviderKind.ChatGpt, LabelFor("WK", c1Weekly, true), PercentOf(c1Weekly), metricSettings, codexStandby1),
            DisplayItemId.Codex2FiveHour => new(itemId, ProviderKind.ChatGpt2, LabelFor("5H", codex2?.FiveHour, false), PercentOf(codex2?.FiveHour), metricSettings, codexStandby2),
            DisplayItemId.Codex2Weekly => new(itemId, ProviderKind.ChatGpt2, LabelFor("WK", codex2?.Weekly, true), PercentOf(codex2?.Weekly), metricSettings, codexStandby2),
            DisplayItemId.GeminiFiveHour => new(itemId, ProviderKind.Gemini, LabelFor("5H", agy1?.GeminiFiveHour, false), PercentOf(agy1?.GeminiFiveHour), metricSettings, standby1),
            DisplayItemId.GeminiWeekly => new(itemId, ProviderKind.Gemini, LabelFor("WK", agy1?.GeminiWeekly, true), PercentOf(agy1?.GeminiWeekly), metricSettings, standby1),
            DisplayItemId.ClaudeFiveHour => new(itemId, ProviderKind.Claude, LabelFor("5H", agy1?.ClaudeFiveHour, false), PercentOf(agy1?.ClaudeFiveHour), metricSettings, standby1),
            DisplayItemId.ClaudeWeekly => new(itemId, ProviderKind.Claude, LabelFor("WK", agy1?.ClaudeWeekly, true), PercentOf(agy1?.ClaudeWeekly), metricSettings, standby1),
            DisplayItemId.Gemini2FiveHour => new(itemId, ProviderKind.Gemini2, LabelFor("5H", agy2?.GeminiFiveHour, false), PercentOf(agy2?.GeminiFiveHour), metricSettings, standby2),
            DisplayItemId.Gemini2Weekly => new(itemId, ProviderKind.Gemini2, LabelFor("WK", agy2?.GeminiWeekly, true), PercentOf(agy2?.GeminiWeekly), metricSettings, standby2),
            DisplayItemId.Claude2FiveHour => new(itemId, ProviderKind.Claude2, LabelFor("5H", agy2?.ClaudeFiveHour, false), PercentOf(agy2?.ClaudeFiveHour), metricSettings, standby2),
            DisplayItemId.Claude2Weekly => new(itemId, ProviderKind.Claude2, LabelFor("WK", agy2?.ClaudeWeekly, true), PercentOf(agy2?.ClaudeWeekly), metricSettings, standby2),
            DisplayItemId.ClaudeCodeFiveHour => new(itemId, ProviderKind.ClaudeCode, LabelFor("5H", cc?.FiveHour, false), PercentOf(cc?.FiveHour), metricSettings),
            DisplayItemId.ClaudeCodeWeekly => new(itemId, ProviderKind.ClaudeCode, LabelFor("WK", cc?.Weekly, true), PercentOf(cc?.Weekly), metricSettings),
            DisplayItemId.Cpu => new(itemId, ProviderKind.System, "CPU", systemUsage?.CpuPercent, metricSettings),
            _ => new(itemId, ProviderKind.System, "RAM", systemUsage?.MemoryPercent, metricSettings)
        };
    }

    private static void DrawBackground(Graphics graphics, Size size, AppSettings settings, ComputedBar bar, float scale)
    {
        Color configured = HexColor.ParseOrDefault(settings.BackgroundColor, Color.FromArgb(255, 22, 24, 28));
        int alpha = settings.TransparentBackground ? 1 : Math.Max(1, (int)configured.A);
        Rectangle area = new(0, 0, Math.Max(1, size.Width - 1), Math.Max(1, size.Height - 1));
        int radius = S(8, scale);
        using GraphicsPath backgroundPath = Rounded(area, radius);

        if (settings.CompactBarStyle == CompactBarStyle.Gradient && !settings.TransparentBackground)
        {
            Color left = bar.Rows.Count > 0 ? MetricColor(bar.Rows[0].Row.Settings, Color.FromArgb(52, 130, 150)) : Color.FromArgb(52, 130, 150);
            Color right = bar.Rows.Count > 0 ? MetricColor(bar.Rows[^1].Row.Settings, Color.FromArgb(90, 68, 170)) : Color.FromArgb(90, 68, 170);
            bool lightTheme = CompactBarTheme.IsLight(settings.ThemeVariant);
            Color baseColor = lightTheme ? Color.FromArgb(244, 247, 250) : configured;
            using var gradient = new LinearGradientBrush(
                area,
                Color.FromArgb(alpha, Mix(left, baseColor, lightTheme ? 0.82f : 0.58f)),
                Color.FromArgb(alpha, Mix(right, baseColor, lightTheme ? 0.82f : 0.55f)),
                LinearGradientMode.Horizontal);
            graphics.FillPath(gradient, backgroundPath);
            return;
        }

        using (var background = new SolidBrush(Color.FromArgb(alpha, configured.R, configured.G, configured.B)))
            graphics.FillPath(background, backgroundPath);

        if (bar.Rows.Count > 0 && settings.CompactBarStyle == CompactBarStyle.NeonGlow && size.Width > 4 && size.Height > 4)
        {
            Color accent = MetricColor(bar.Rows[0].Row.Settings, Color.Cyan);
            using var border = new Pen(Color.FromArgb(170, accent), S(1, scale));
            graphics.DrawPath(border, backgroundPath);
        }
    }

    private static void DrawLinearMetric(
        Graphics graphics,
        Rectangle bounds,
        MetricRowVisual metric,
        LinearStyle style,
        MetricPresentation presentation,
        ThemeVariant theme,
        CodexPalette palette,
        float scale,
        Font font,
        int maxTitleWidth)
    {
        Color fillColor = MetricColor(metric.Settings, Color.FromArgb(98, 214, 167));
        Color trackColor = CompactBarTheme.Track(metric.Settings.TrackColor, palette, theme);
        Color textColor = CompactBarTheme.Foreground(palette, theme);
        Color titleColor = style is LinearStyle.Neon or LinearStyle.LabelBoxes ? fillColor : textColor;

        titleColor = HexColor.ParseOrDefault(metric.Settings.LabelColor, titleColor);
        textColor = HexColor.ParseOrDefault(metric.Settings.PercentColor, textColor);
        if (metric.IsStandby)
        {
            fillColor = Color.FromArgb(170, fillColor.R, fillColor.G, fillColor.B);
            titleColor = Color.FromArgb(180, titleColor.R, titleColor.G, titleColor.B);
            textColor = Color.FromArgb(185, textColor.R, textColor.G, textColor.B);
        }
        string percentText = PercentText(metric.Percent);
        int measuredTitleWidth = MeasureThemeTextWidth(graphics, metric.Title, font);
        int graphStartX = bounds.X + maxTitleWidth + (style == LinearStyle.LabelBoxes
            ? S(1, scale) + S(8, scale) + S(4, scale)
            : S(3, scale) + S(4, scale));
        int contentX;

        if (style == LinearStyle.LabelBoxes)
        {
            var label = new Rectangle(
                bounds.X + S(1, scale),
                bounds.Y + S(1, scale),
                measuredTitleWidth + S(8, scale),
                bounds.Height - S(2, scale));
            using (var labelBackground = new SolidBrush(Color.FromArgb(48, fillColor.R, fillColor.G, fillColor.B)))
            using (GraphicsPath labelPath = Rounded(label, S(4, scale)))
                graphics.FillPath(labelBackground, labelPath);
            DrawThemeText(graphics, metric.Title, font, label, titleColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            contentX = Math.Max(label.Right + S(4, scale), graphStartX);
        }
        else
        {
            contentX = bounds.X + S(3, scale);
            int titleWidth = measuredTitleWidth + S(4, scale);
            var titleBounds = new Rectangle(contentX, bounds.Y, titleWidth, bounds.Height);
            DrawThemeText(graphics, metric.Title, font, titleBounds, titleColor,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            contentX = Math.Max(contentX + titleWidth, graphStartX);
        }

        int valueWidth = presentation == MetricPresentation.BarOnly
            ? 0
            : MeasureThemeTextWidth(graphics, percentText, font) + S(4, scale);

        if (presentation != MetricPresentation.BarOnly)
        {
            var valueBounds = new Rectangle(bounds.Right - valueWidth, bounds.Y,
                valueWidth - S(2, scale), bounds.Height);
            DrawThemeText(graphics, percentText, font, valueBounds, textColor,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        }

        if (presentation != MetricPresentation.PercentOnly)
        {
            int trackRight = bounds.Right - valueWidth - (valueWidth > 0 ? S(3, scale) : S(2, scale));
            var track = new Rectangle(contentX, bounds.Y + (bounds.Height - S(6, scale)) / 2,
                Math.Max(S(8, scale), trackRight - contentX), S(6, scale));
            DrawTrack(graphics, track, metric.Percent, trackColor, fillColor, style == LinearStyle.Neon, scale);
        }
    }

    private static void DrawActivityCornerDot(
        Graphics graphics,
        Rectangle iconBounds,
        AppSettings settings,
        CodexActivityState state,
        bool lightTheme,
        Color barBackground,
        float scale,
        bool activityPulseBright)
    {
        Color color = ActivityColor(settings, state, activityPulseBright);
        int dotSize = Math.Max(5, (int)Math.Round(5.5f * scale));
        var dotRect = new Rectangle(
            iconBounds.Right - dotSize + S(2, scale),
            iconBounds.Top - S(2, scale),
            dotSize,
            dotSize);
        SmoothingMode old = graphics.SmoothingMode;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        try
        {
            // Subtle separating halo ring matching the bar tone.
            Color halo = lightTheme ? Color.FromArgb(220, 248, 250, 252) : Color.FromArgb(235, 22, 24, 29);
            using (var haloBrush = new SolidBrush(halo))
                graphics.FillEllipse(haloBrush, dotRect.X - 1, dotRect.Y - 1, dotRect.Width + 2, dotRect.Height + 2);
            using (var brush = new SolidBrush(color))
                graphics.FillEllipse(brush, dotRect);
        }
        finally
        {
            graphics.SmoothingMode = old;
        }
    }

    internal static Color ActivityColor(AppSettings settings, CodexActivityState state, bool activityPulseBright = true)
    {
        string custom = state switch
        {
            CodexActivityState.Working => settings.ActivityWorkingColor,
            CodexActivityState.Completed => settings.ActivityCompletedColor,
            CodexActivityState.Interrupted => settings.ActivityInterruptedColor,
            _ => settings.ActivityUnknownColor
        };
        Color fallback = state switch
        {
            CodexActivityState.Working => Color.FromArgb(255, 74, 222, 128),
            CodexActivityState.Completed => Color.FromArgb(185, 148, 163, 184),
            CodexActivityState.Interrupted => Color.FromArgb(245, 249, 115, 22),
            _ => Color.FromArgb(165, 148, 163, 184)
        };
        Color color = HexColor.ParseOrDefault(custom, fallback);
        if (state != CodexActivityState.Working || activityPulseBright)
            return color;
        return Color.FromArgb((int)Math.Round(color.A * 82d / 255d), color);
    }

    private static void DrawTrack(
        Graphics graphics,
        Rectangle track,
        double? percent,
        Color trackColor,
        Color fillColor,
        bool glow,
        float scale)
    {
        using (var trackBrush = new SolidBrush(trackColor))
        using (GraphicsPath trackPath = Rounded(track, track.Height / 2))
            graphics.FillPath(trackBrush, trackPath);

        int fillWidth = percent is null
            ? 0
            : (int)Math.Round(track.Width * Math.Clamp(percent.Value, 0d, 100d) / 100d);
        if (fillWidth <= 0)
            return;

        var fill = new Rectangle(track.X, track.Y, Math.Min(track.Width, Math.Max(fillWidth, S(5, scale))), track.Height);
        if (glow)
        {
            var glowBounds = Rectangle.Inflate(fill, S(3, scale), S(3, scale));
            using var glowBrush = new SolidBrush(Color.FromArgb(42, fillColor.R, fillColor.G, fillColor.B));
            using GraphicsPath glowPath = Rounded(glowBounds, glowBounds.Height / 2);
            graphics.FillPath(glowBrush, glowPath);
        }
        using var fillBrush = new SolidBrush(fillColor);
        using GraphicsPath fillPath = Rounded(fill, fill.Height / 2);
        graphics.FillPath(fillBrush, fillPath);
    }

    internal static void DrawProviderIcon(
        Graphics graphics,
        ProviderKind provider,
        Rectangle bounds,
        bool lightTheme,
        float scale,
        bool showSlotBadge = false,
        bool dimmed = false)
    {
        if (bounds.Width <= 2 || bounds.Height <= 2)
            return;

        SmoothingMode prevSmoothing = graphics.SmoothingMode;
        PixelOffsetMode prevPixel = graphics.PixelOffsetMode;
        graphics.SmoothingMode = SmoothingMode.HighQuality;
        graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;

        try
        {
            int alpha = dimmed ? 155 : 255;
            switch (provider)
            {
                case ProviderKind.ChatGpt:
                case ProviderKind.ChatGpt2:
                    DrawChatGptIcon(graphics, bounds, lightTheme, alpha);
                    if (showSlotBadge)
                        DrawSlotNumberBadge(graphics, bounds, provider == ProviderKind.ChatGpt ? "1" : "2", lightTheme, dimmed, scale);
                    break;
                case ProviderKind.Gemini:
                case ProviderKind.Gemini2:
                    DrawGeminiIcon(graphics, bounds, alpha);
                    if (showSlotBadge)
                        DrawSlotNumberBadge(graphics, bounds, provider == ProviderKind.Gemini ? "1" : "2", lightTheme, dimmed, scale);
                    break;
                case ProviderKind.Claude:
                case ProviderKind.Claude2:
                    DrawClaudeIcon(graphics, bounds, lightTheme, terminalBadge: false, alpha);
                    if (showSlotBadge)
                        DrawSlotNumberBadge(graphics, bounds, provider == ProviderKind.Claude ? "1" : "2", lightTheme, dimmed, scale);
                    break;
                case ProviderKind.ClaudeCode:
                    DrawClaudeIcon(graphics, bounds, lightTheme, terminalBadge: true, 255);
                    break;
                case ProviderKind.System:
                    DrawSystemChipIcon(graphics, bounds, lightTheme);
                    break;
            }
        }
        finally
        {
            graphics.SmoothingMode = prevSmoothing;
            graphics.PixelOffsetMode = prevPixel;
        }
    }

    private static void DrawSlotNumberBadge(Graphics graphics, Rectangle iconBounds, string digit, bool lightTheme, bool dimmed, float scale)
    {
        int badgeSize = Math.Max(8, (int)Math.Round(9.5f * scale));
        var badgeRect = new Rectangle(
            iconBounds.Right - badgeSize + S(2, scale),
            iconBounds.Bottom - badgeSize + S(2, scale),
            badgeSize,
            badgeSize);
        Color bg = dimmed
            ? (lightTheme ? Color.FromArgb(220, 120, 130, 145) : Color.FromArgb(220, 72, 78, 90))
            : (lightTheme ? Color.FromArgb(245, 24, 30, 42) : Color.FromArgb(245, 18, 22, 30));
        Color ring = dimmed
            ? Color.FromArgb(140, 200, 210, 225)
            : (lightTheme ? Color.FromArgb(220, 255, 255, 255) : Color.FromArgb(200, 140, 195, 255));
        Color fg = dimmed ? Color.FromArgb(225, 230, 238) : Color.White;

        using (var bgBrush = new SolidBrush(bg))
            graphics.FillEllipse(bgBrush, badgeRect);
        using (var pen = new Pen(ring, Math.Max(0.8f, 0.9f * scale)))
            graphics.DrawEllipse(pen, badgeRect);

        float fontSize = Math.Max(5.8f, 6.2f * scale);
        using var font = new Font("Segoe UI", fontSize, FontStyle.Bold, GraphicsUnit.Pixel);
        using var fgBrush = new SolidBrush(fg);
        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        graphics.DrawString(digit, font, fgBrush, new RectangleF(badgeRect.X, badgeRect.Y + 0.5f, badgeRect.Width, badgeRect.Height), sf);
    }

    private const string OpenAiSvgPath =
        "M22.282 9.821a6 6 0 0 0-.516-4.91a6.05 6.05 0 0 0-6.51-2.9A6.065 6.065 0 0 0 4.981 4.18a6 6 0 0 0-3.998 2.9a6.05 6.05 0 0 0 .743 7.097a5.98 5.98 0 0 0 .51 4.911a6.05 6.05 0 0 0 6.515 2.9A6 6 0 0 0 13.26 24a6.06 6.06 0 0 0 5.772-4.206a6 6 0 0 0 3.997-2.9a6.06 6.06 0 0 0-.747-7.073M13.26 22.43a4.48 4.48 0 0 1-2.876-1.04l.141-.081l4.779-2.758a.8.8 0 0 0 .392-.681v-6.737l2.02 1.168a.07.07 0 0 1 .038.052v5.583a4.504 4.504 0 0 1-4.494 4.494M3.6 18.304a4.47 4.47 0 0 1-.535-3.014l.142.085l4.783 2.759a.77.77 0 0 0 .78 0l5.843-3.369v2.332a.08.08 0 0 1-.033.062L9.74 19.95a4.5 4.5 0 0 1-6.14-1.646M2.34 7.896a4.5 4.5 0 0 1 2.366-1.973V11.6a.77.77 0 0 0 .388.677l5.815 3.354l-2.02 1.168a.08.08 0 0 1-.071 0l-4.83-2.786A4.504 4.504 0 0 1 2.34 7.872zm16.597 3.855l-5.833-3.387L15.119 7.2a.08.08 0 0 1 .071 0l4.83 2.791a4.494 4.494 0 0 1-.676 8.105v-5.678a.79.79 0 0 0-.407-.667m2.01-3.023l-.141-.085l-4.774-2.782a.78.78 0 0 0-.785 0L9.409 9.23V6.897a.07.07 0 0 1 .028-.061l4.83-2.787a4.5 4.5 0 0 1 6.68 4.66zm-12.64 4.135l-2.02-1.164a.08.08 0 0 1-.038-.057V6.075a4.5 4.5 0 0 1 7.375-3.453l-.142.08L8.704 5.46a.8.8 0 0 0-.393.681zm1.097-2.365l2.602-1.5l2.607 1.5v2.999l-2.597 1.5l-2.607-1.5Z";

    private static GraphicsPath? _cachedOpenAiPath;

    private static void DrawChatGptIcon(Graphics graphics, Rectangle bounds, bool lightTheme, int alpha = 255)
    {
        Color fillColor = lightTheme
            ? Color.FromArgb(alpha, 24, 24, 27)
            : Color.FromArgb(alpha, 245, 245, 245);

        GraphicsPath template = _cachedOpenAiPath ??= ParseSvgPath(OpenAiSvgPath);
        using var scaled = (GraphicsPath)template.Clone();
        float s = Math.Min(bounds.Width, bounds.Height) / 24f;
        float tx = bounds.X + (bounds.Width - 24f * s) / 2f;
        float ty = bounds.Y + (bounds.Height - 24f * s) / 2f;
        using var matrix = new Matrix();
        matrix.Translate(tx, ty);
        matrix.Scale(s, s);
        scaled.Transform(matrix);

        using var brush = new SolidBrush(fillColor);
        graphics.FillPath(brush, scaled);
    }

    private static void DrawGeminiIcon(Graphics graphics, Rectangle bounds, int alpha = 255)
    {
        float cx = bounds.X + bounds.Width / 2f;
        float cy = bounds.Y + bounds.Height / 2f;
        // Optically enlarged 4-point star so its visual weight matches the solid ChatGPT spiral.
        float r = Math.Min(bounds.Width, bounds.Height) * 0.61f;
        float c = r * 0.29f;

        using var path = new GraphicsPath();
        var top = new PointF(cx, cy - r);
        var right = new PointF(cx + r, cy);
        var bottom = new PointF(cx, cy + r);
        var left = new PointF(cx - r, cy);

        path.AddBezier(top, new PointF(cx, cy - c), new PointF(cx + c, cy), right);
        path.AddBezier(right, new PointF(cx + c, cy), new PointF(cx, cy + c), bottom);
        path.AddBezier(bottom, new PointF(cx, cy + c), new PointF(cx - c, cy), left);
        path.AddBezier(left, new PointF(cx - c, cy), new PointF(cx, cy - c), top);
        path.CloseFigure();

        using var brush = new LinearGradientBrush(
            new PointF(cx - r, cy - r),
            new PointF(cx + r, cy + r),
            Color.FromArgb(alpha, 66, 133, 244),
            Color.FromArgb(alpha, 168, 112, 248));
        brush.InterpolationColors = new ColorBlend
        {
            Colors =
            [
                Color.FromArgb(alpha, 56, 160, 255),
                Color.FromArgb(alpha, 110, 128, 252),
                Color.FromArgb(alpha, 178, 108, 246)
            ],
            Positions = [0f, 0.52f, 1f]
        };
        graphics.FillPath(brush, path);
    }

    private static void DrawClaudeIcon(Graphics graphics, Rectangle bounds, bool lightTheme, bool terminalBadge, int alpha = 255)
    {
        Color color = terminalBadge
            ? (lightTheme ? Color.FromArgb(alpha, 180, 92, 214) : Color.FromArgb(alpha, 206, 128, 245))
            : (lightTheme ? Color.FromArgb(alpha, 217, 119, 87) : Color.FromArgb(alpha, 232, 131, 96));
        float cx = bounds.X + bounds.Width / 2f;
        float cy = bounds.Y + bounds.Height / 2f;
        float r = Math.Min(bounds.Width, bounds.Height) * 0.48f;
        float penWidth = Math.Max(1.3f, r * 0.25f);

        using var pen = new Pen(color, penWidth) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        const int rayCount = 10;
        for (int i = 0; i < rayCount; i++)
        {
            double angle = (i * (360d / rayCount) - 82d) * Math.PI / 180d;
            float len = i % 2 == 0 ? r : r * 0.78f;
            graphics.DrawLine(pen,
                cx + (float)(Math.Cos(angle) * (r * 0.12f)),
                cy + (float)(Math.Sin(angle) * (r * 0.12f)),
                cx + (float)(Math.Cos(angle) * len),
                cy + (float)(Math.Sin(angle) * len));
        }

        float coreR = r * 0.22f;
        using var brush = new SolidBrush(color);
        graphics.FillEllipse(brush, cx - coreR, cy - coreR, coreR * 2f, coreR * 2f);
    }

    private static void DrawSystemChipIcon(Graphics graphics, Rectangle bounds, bool lightTheme)
    {
        Color color = lightTheme
            ? Color.FromArgb(255, 45, 145, 126)
            : Color.FromArgb(255, 76, 201, 176);
        float w = Math.Min(bounds.Width, bounds.Height);
        float x = bounds.X + (bounds.Width - w) / 2f;
        float y = bounds.Y + (bounds.Height - w) / 2f;
        float pad = w * 0.22f;
        float penW = Math.Max(1.2f, w * 0.09f);
        using var pen = new Pen(color, penW) { StartCap = LineCap.Round, EndCap = LineCap.Round };

        var body = new RectangleF(x + pad, y + pad, w - pad * 2f, w - pad * 2f);
        using (GraphicsPath path = Rounded(Rectangle.Round(body), Math.Max(2, (int)(w * 0.14f))))
            graphics.DrawPath(pen, path);

        // Inner core square
        float innerPad = w * 0.36f;
        using var coreBrush = new SolidBrush(Color.FromArgb(190, color));
        graphics.FillRectangle(coreBrush, x + innerPad, y + innerPad, w - innerPad * 2f, w - innerPad * 2f);

        // Pins on 4 sides
        float[] pinFracs = [0.36f, 0.64f];
        foreach (float f in pinFracs)
        {
            float px = x + w * f;
            float py = y + w * f;
            graphics.DrawLine(pen, px, y + penW * 0.5f, px, body.Top);
            graphics.DrawLine(pen, px, body.Bottom, px, y + w - penW * 0.5f);
            graphics.DrawLine(pen, x + penW * 0.5f, py, body.Left, py);
            graphics.DrawLine(pen, body.Right, py, x + w - penW * 0.5f, py);
        }
    }

    private static GraphicsPath ParseSvgPath(string d)
    {
        var path = new GraphicsPath(FillMode.Alternate);
        int i = 0, len = d.Length;
        char cmd = '\0';
        double cx = 0, cy = 0, sx = 0, sy = 0;

        void SkipSep() { while (i < len && (char.IsWhiteSpace(d[i]) || d[i] == ',')) i++; }
        bool HasNumber() { SkipSep(); if (i >= len) return false; char c = d[i]; return char.IsDigit(c) || c is '+' or '-' or '.'; }
        double ReadNumber()
        {
            SkipSep();
            int start = i;
            if (i < len && d[i] is '+' or '-') i++;
            while (i < len && char.IsDigit(d[i])) i++;
            if (i < len && d[i] == '.') { i++; while (i < len && char.IsDigit(d[i])) i++; }
            if (i < len && d[i] is 'e' or 'E') { i++; if (i < len && d[i] is '+' or '-') i++; while (i < len && char.IsDigit(d[i])) i++; }
            return double.Parse(d[start..i], CultureInfo.InvariantCulture);
        }
        int ReadFlag() { SkipSep(); return d[i++] == '1' ? 1 : 0; }

        while (true)
        {
            SkipSep();
            if (i >= len) break;
            if (char.IsLetter(d[i])) cmd = d[i++];
            switch (cmd)
            {
                case 'M': case 'm':
                {
                    bool first = true;
                    while (HasNumber())
                    {
                        double x = ReadNumber(), y = ReadNumber();
                        if (cmd == 'm') { x += cx; y += cy; }
                        if (first) { path.StartFigure(); sx = cx = x; sy = cy = y; first = false; }
                        else { path.AddLine((float)cx, (float)cy, (float)x, (float)y); cx = x; cy = y; }
                    }
                    break;
                }
                case 'L': case 'l':
                    while (HasNumber())
                    {
                        double x = ReadNumber(), y = ReadNumber();
                        if (cmd == 'l') { x += cx; y += cy; }
                        path.AddLine((float)cx, (float)cy, (float)x, (float)y);
                        cx = x; cy = y;
                    }
                    break;
                case 'H': case 'h':
                    while (HasNumber())
                    {
                        double x = ReadNumber();
                        if (cmd == 'h') x += cx;
                        path.AddLine((float)cx, (float)cy, (float)x, (float)cy);
                        cx = x;
                    }
                    break;
                case 'V': case 'v':
                    while (HasNumber())
                    {
                        double y = ReadNumber();
                        if (cmd == 'v') y += cy;
                        path.AddLine((float)cx, (float)cy, (float)cx, (float)y);
                        cy = y;
                    }
                    break;
                case 'A': case 'a':
                    while (HasNumber())
                    {
                        double rx = ReadNumber(), ry = ReadNumber(), rot = ReadNumber();
                        int largeArc = ReadFlag(), sweep = ReadFlag();
                        double x = ReadNumber(), y = ReadNumber();
                        if (cmd == 'a') { x += cx; y += cy; }
                        AddSvgArc(path, cx, cy, rx, ry, rot, largeArc != 0, sweep != 0, x, y);
                        cx = x; cy = y;
                    }
                    break;
                case 'Z': case 'z':
                    path.CloseFigure();
                    cx = sx; cy = sy;
                    break;
            }
        }
        return path;
    }

    private static void AddSvgArc(GraphicsPath path, double x1, double y1, double rx, double ry,
        double angleDeg, bool largeArc, bool sweep, double x2, double y2)
    {
        if (Math.Abs(x1 - x2) < 1e-6 && Math.Abs(y1 - y2) < 1e-6) return;
        rx = Math.Abs(rx); ry = Math.Abs(ry);
        if (rx < 1e-6 || ry < 1e-6) { path.AddLine((float)x1, (float)y1, (float)x2, (float)y2); return; }

        double phi = angleDeg * Math.PI / 180d;
        double cosPhi = Math.Cos(phi), sinPhi = Math.Sin(phi);
        double dx2 = (x1 - x2) / 2d, dy2 = (y1 - y2) / 2d;
        double x1p = cosPhi * dx2 + sinPhi * dy2;
        double y1p = -sinPhi * dx2 + cosPhi * dy2;
        double lambda = (x1p * x1p) / (rx * rx) + (y1p * y1p) / (ry * ry);
        if (lambda > 1d) { double s = Math.Sqrt(lambda); rx *= s; ry *= s; }

        double rx2 = rx * rx, ry2 = ry * ry, x1p2 = x1p * x1p, y1p2 = y1p * y1p;
        double num = Math.Max(0d, rx2 * ry2 - rx2 * y1p2 - ry2 * x1p2);
        double den = rx2 * y1p2 + ry2 * x1p2;
        double coef = (largeArc == sweep ? -1d : 1d) * Math.Sqrt(num / Math.Max(1e-12, den));
        double cxp = coef * (rx * y1p / ry);
        double cyp = coef * (-ry * x1p / rx);
        double cx = cosPhi * cxp - sinPhi * cyp + (x1 + x2) / 2d;
        double cy = sinPhi * cxp + cosPhi * cyp + (y1 + y2) / 2d;

        static double VecAngle(double ux, double uy, double vx, double vy)
        {
            double dot = ux * vx + uy * vy;
            double mag = Math.Sqrt((ux * ux + uy * uy) * (vx * vx + vy * vy));
            double ang = Math.Acos(Math.Clamp(dot / Math.Max(1e-12, mag), -1d, 1d));
            return (ux * vy - uy * vx) < 0 ? -ang : ang;
        }

        double theta1 = VecAngle(1, 0, (x1p - cxp) / rx, (y1p - cyp) / ry);
        double dtheta = VecAngle((x1p - cxp) / rx, (y1p - cyp) / ry, (-x1p - cxp) / rx, (-y1p - cyp) / ry);
        if (!sweep && dtheta > 0) dtheta -= 2 * Math.PI;
        else if (sweep && dtheta < 0) dtheta += 2 * Math.PI;

        int segments = Math.Max(1, (int)Math.Ceiling(Math.Abs(dtheta) / (Math.PI / 2d)));
        double delta = dtheta / segments;
        double t = (8d / 3d) * Math.Sin(delta / 4d) * Math.Sin(delta / 4d) / Math.Sin(delta / 2d);
        double startAngle = theta1;
        for (int seg = 0; seg < segments; seg++)
        {
            double endAngle = startAngle + delta;
            double cos1 = Math.Cos(startAngle), sin1 = Math.Sin(startAngle);
            double cos2 = Math.Cos(endAngle), sin2 = Math.Sin(endAngle);
            double p1x = rx * cos1, p1y = ry * sin1, p2x = rx * cos2, p2y = ry * sin2;
            double q1x = p1x - t * rx * sin1, q1y = p1y + t * ry * cos1;
            double q2x = p2x + t * rx * sin2, q2y = p2y - t * ry * cos2;
            PointF Map(double px, double py) => new((float)(cosPhi * px - sinPhi * py + cx), (float)(sinPhi * px + cosPhi * py + cy));
            path.AddBezier(Map(p1x, p1y), Map(q1x, q1y), Map(q2x, q2y), Map(p2x, p2y));
            startAngle = endAngle;
        }
    }

    private static void DrawThemeText(Graphics graphics, string text, Font font, Rectangle bounds, Color color, TextFormatFlags flags)
    {
        using var brush = new SolidBrush(color);
        using var format = (StringFormat)StringFormat.GenericTypographic.Clone();
        format.Alignment = flags.HasFlag(TextFormatFlags.HorizontalCenter) ? StringAlignment.Center
            : flags.HasFlag(TextFormatFlags.Right) ? StringAlignment.Far : StringAlignment.Near;
        format.LineAlignment = StringAlignment.Center;
        format.FormatFlags |= StringFormatFlags.NoWrap;
        graphics.DrawString(text, font, brush, bounds, format);
    }

    internal static int MeasureThemeTextWidth(Graphics graphics, string text, Font font)
    {
        using var format = (StringFormat)StringFormat.GenericTypographic.Clone();
        format.FormatFlags |= StringFormatFlags.NoWrap;
        return Math.Max(1, (int)Math.Ceiling(graphics.MeasureString(text, font, PointF.Empty, format).Width));
    }

    private static string PercentText(double? percent) =>
        percent is null ? "--%" : $"{Math.Round(percent.Value):0}%";

    private static Color MetricColor(MetricSettings settings, Color fallback)
    {
        Color color = HexColor.ParseOrDefault(settings.FillColor, fallback);
        return Color.FromArgb(Math.Max(1, (int)color.A), color.R, color.G, color.B);
    }

    private static Color Mix(Color first, Color second, float secondWeight)
    {
        float weight = Math.Clamp(secondWeight, 0f, 1f);
        return Color.FromArgb(
            (int)Math.Round(first.R * (1f - weight) + second.R * weight),
            (int)Math.Round(first.G * (1f - weight) + second.G * weight),
            (int)Math.Round(first.B * (1f - weight) + second.B * weight));
    }

    private static GraphicsPath Rounded(Rectangle rectangle, int requestedRadius)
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

    private static int S(int value, float scale) => Math.Max(1, (int)Math.Round(value * scale));

    private enum LinearStyle { Dark, LabelBoxes, Neon, Light, Gradient }
}

internal static class CompactBarTheme
{
    public static bool IsLight(ThemeVariant variant) => variant is ThemeVariant.Light or ThemeVariant.CodexLight;

    public static Color Foreground(CodexPalette palette, ThemeVariant variant) =>
        ParseColor(CompactBarPaletteCatalog.Get(palette, variant).Foreground, Color.White);

    public static string DefaultFill(CodexPalette palette, ThemeVariant variant)
    {
        Color accent = ParseColor(CompactBarPaletteCatalog.EffectiveAccent(palette, variant), Color.CornflowerBlue);
        return HexColor.Format(accent, includeAlpha: true);
    }

    public static string DefaultTrack(CodexPalette palette, ThemeVariant variant)
    {
        CodexPaletteColors colors = CompactBarPaletteCatalog.Get(palette, variant);
        Color surface = ParseColor(colors.Surface, Color.FromArgb(58, 61, 69));
        Color foreground = ParseColor(colors.Foreground, Color.White);
        return HexColor.Format(Mix(surface, foreground, IsLight(variant) ? 0.16f : 0.2f), includeAlpha: true);
    }

    public static Color Track(string configured, CodexPalette palette, ThemeVariant variant)
    {
        if (!string.Equals(configured, "#3A3D45", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(configured, "#FF3A3D45", StringComparison.OrdinalIgnoreCase))
        {
            Color custom = HexColor.ParseOrDefault(configured, Color.FromArgb(58, 61, 69));
            return IsLight(variant) ? Mix(custom, Color.White, 0.72f) : custom;
        }
        return HexColor.ParseOrDefault(DefaultTrack(palette, variant), Color.FromArgb(58, 61, 69));
    }

    public static string DefaultBackground(CompactBarStyle style, CodexPalette palette, ThemeVariant variant)
    {
        Color background = ParseColor(
            CompactBarPaletteCatalog.Get(palette, variant).Background,
            IsLight(variant) ? Color.White : Color.FromArgb(22, 24, 28));
        return HexColor.Format(background, includeAlpha: true);
    }

    private static Color ParseColor(string value, Color fallback) => HexColor.ParseOrDefault(value, fallback);

    private static Color Mix(Color first, Color second, float secondWeight)
    {
        float weight = Math.Clamp(secondWeight, 0f, 1f);
        return Color.FromArgb(
            (int)Math.Round(first.R * (1f - weight) + second.R * weight),
            (int)Math.Round(first.G * (1f - weight) + second.G * weight),
            (int)Math.Round(first.B * (1f - weight) + second.B * weight));
    }
}
