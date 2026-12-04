using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using CodexUsageMonitor.Models;
using CodexUsageMonitor.Services;

namespace CodexUsageMonitor.UI;

internal static class CompactBarRenderer
{
    private const int GridCellWidth = 110;
    private const int InlineResetWidth = 34;
    private const int GridRowHeight = 22;
    private const int ProviderIconSlotWidth = 20;
    private const int ProviderColumnGap = 6;
    private const int ResetLabelColumnWidth = 22;
    private const int ResetPanelWidthWithLabel = 65;
    private const int ResetPanelWidthWithoutLabel = 43;
    private static readonly string[] LinearPanelTitles = ["5H", "WK"];

    internal enum Element { Panel, Label, Bar, Percent, ResetTime, ActivityDot }
    internal sealed record HitRegion(PanelId Panel, Element Element, Rectangle Bounds);
    internal sealed record PanelLayout(PanelId Panel, Rectangle Bounds, Rectangle Content, Rectangle Reset);
    private readonly record struct BrandBadge(ProviderBrand Brand, Rectangle Bounds, bool DrawDividerBefore, int DividerX, int DividerTop, int DividerBottom);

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
            if (window is null)
                return $"{label} --%";
            double pct = percentageMode == PercentageMode.Remaining
                ? window.RemainingPercent
                : window.UsedPercent;
            string pctText = $"{Math.Round(pct):0}%";
            if (window.ResetsAt is null)
                return $"{label} {pctText}";
            string resetAt = Localization.Format(
                language,
                "ResetAt",
                window.ResetsAt.Value.ToLocalTime().ToString("MM-dd HH:mm", CultureInfo.InvariantCulture));
            return $"{label} {pctText} ({resetAt})";
        }

        string ProviderLine(string name, QuotaWindow? fiveHour, QuotaWindow? weekly) =>
            $"{name} · {FormatWindow("5H", fiveHour)} · {FormatWindow("WK", weekly)}";

        AntigravityUsageSnapshot? agy = snapshot.Antigravity;
        var lines = new List<string>(4)
        {
            ProviderLine("ChatGPT", snapshot.FiveHour, snapshot.Weekly),
            ProviderLine("Gemini", agy?.GeminiFiveHour, agy?.GeminiWeekly),
            ProviderLine("Claude", agy?.ClaudeFiveHour, agy?.ClaudeWeekly)
        };

        if (activityState is not null)
        {
            string stateKey = activityState.Value switch
            {
                CodexActivityState.Working => "ActivityWorking",
                CodexActivityState.Completed => "ActivityCompleted",
                CodexActivityState.Interrupted => "ActivityInterrupted",
                _ => "ActivityUnknown"
            };
            lines.Add("Codex · " + Localization.Text(language, stateKey));
        }

        return string.Join(Environment.NewLine, lines);
    }

    internal static string FormatResetPanelText(PanelId panel, AppSettings settings, UsageSnapshot snapshot, DateTimeOffset now)
    {
        bool weekly = panel == PanelId.WeeklyReset;
        string label = settings.Metric(panel).ShowResetTimeLabel ? (weekly ? "WK " : "5H ") : "";
        return label + FormatResetCountdown(panel, snapshot, now);
    }

    private static string FormatResetCountdown(PanelId panel, UsageSnapshot snapshot, DateTimeOffset now)
    {
        bool weekly = panel == PanelId.WeeklyReset;
        DateTimeOffset? resetsAt = (weekly ? snapshot.Weekly : snapshot.FiveHour)?.ResetsAt;
        return "↻ " + FormatResetTime(resetsAt, weekly, now);
    }

    internal static List<PanelLayout> Layout(AppSettings settings, float scale, int taskbarHeight) =>
        ComputeLayout(settings, scale, taskbarHeight).Panels;

    private static (List<PanelLayout> Panels, List<BrandBadge> Badges) ComputeLayout(
        AppSettings settings, float scale, int taskbarHeight)
    {
        PanelId[] order = HasCompletePanelOrder(settings.PanelOrder)
            ? settings.PanelOrder
            : AppSettings.NormalizePanelOrder(settings.PanelOrder);
        var result = new List<PanelLayout>(AppSettings.GridSlotCount + 1);
        var badges = new List<BrandBadge>(AppSettings.GridColumnCount);

        bool rows = settings.CompactBarStyle == CompactBarStyle.CompactRows;
        bool gauges = settings.CompactBarStyle == CompactBarStyle.CircularGauges;
        bool icons = settings.CompactBarStyle == CompactBarStyle.MinimalIcons;

        int width = settings.CompactBarStyle switch
        {
            CompactBarStyle.CompactRows => S(226, scale),
            CompactBarStyle.CircularGauges => Math.Max(S(50, scale), (int)Math.Round(taskbarHeight * 1.15)),
            CompactBarStyle.MinimalIcons => S(72, scale),
            CompactBarStyle.Cards or CompactBarStyle.RoundedCapsules or CompactBarStyle.LabelBoxes => S(124, scale),
            _ => S(GridCellWidth, scale)
        };
        int height = settings.CompactBarStyle switch
        {
            CompactBarStyle.CircularGauges => taskbarHeight,
            CompactBarStyle.MinimalIcons => S(48, scale),
            CompactBarStyle.Cards => S(26, scale),
            CompactBarStyle.RoundedCapsules => S(25, scale),
            _ => S(GridRowHeight, scale)
        };

        int cols = AppSettings.GridColumnCount;
        int outerPad = S(2, scale);
        int rowGap = S(2, scale);

        if (rows || gauges || icons)
        {
            int offset = outerPad;
            for (int slot = 0; slot < order.Length; slot++)
            {
                PanelId id = order[slot];
                if (!IsPanelVisible(settings, id))
                    continue;
                int panelWidth = IsResetPanel(id)
                    ? S(settings.Metric(id).ShowResetTimeLabel ? ResetPanelWidthWithLabel : ResetPanelWidthWithoutLabel, scale)
                    : width;
                int x, y;
                if (rows)
                {
                    x = outerPad;
                    y = offset;
                    offset += height + rowGap;
                }
                else
                {
                    x = offset;
                    y = outerPad;
                    offset += panelWidth + S(4, scale);
                }
                var bounds = new Rectangle(x, y, panelWidth, height);
                result.Add(new(id, bounds, bounds, IsResetPanel(id) ? bounds : Rectangle.Empty));
            }
        }
        else
        {
            bool firstRowVisible = false;
            for (int c = 0; c < cols; c++)
                firstRowVisible |= IsPanelVisible(settings, order[c]);

            int cursorX = outerPad;
            int visibleProviderColCount = 0;
            int iconSlotWidth = S(ProviderIconSlotWidth, scale);
            int iconInnerGap = S(1, scale);
            int colGap = S(ProviderColumnGap, scale);
            int resetGap = S(4, scale);

            for (int col = 0; col < cols; col++)
            {
                PanelId topId = order[col];
                PanelId bottomId = order[col + cols];
                bool topVisible = IsPanelVisible(settings, topId);
                bool bottomVisible = IsPanelVisible(settings, bottomId);
                if (!topVisible && !bottomVisible)
                    continue;

                int topWidth = topVisible ? MeasureGridPanelWidth(settings, topId, width, scale) : 0;
                int bottomWidth = bottomVisible ? MeasureGridPanelWidth(settings, bottomId, width, scale) : 0;
                int colCellWidth = Math.Max(topWidth, bottomWidth);

                ProviderBrand? topBrand = topVisible ? BrandFor(topId) : null;
                ProviderBrand? bottomBrand = bottomVisible ? BrandFor(bottomId) : null;
                bool hasProvider = topBrand is not null || bottomBrand is not null;

                int dividerX = cursorX - colGap / 2;
                bool drawDivider = hasProvider && visibleProviderColCount > 0;
                if (hasProvider)
                    visibleProviderColCount++;

                int contentX = cursorX;
                if (hasProvider)
                {
                    int topY = outerPad;
                    int bottomY = outerPad + (firstRowVisible ? height + rowGap : 0);
                    int colTop = topVisible ? topY : bottomY;
                    int colBottom = bottomVisible ? bottomY + height : topY + height;
                    int colHeight = Math.Max(height, colBottom - colTop);

                    if (topBrand is not null && bottomBrand is not null && topBrand != bottomBrand)
                    {
                        badges.Add(new(topBrand.Value, new Rectangle(cursorX, topY, iconSlotWidth, height),
                            drawDivider, dividerX, colTop + S(4, scale), colBottom - S(4, scale)));
                        badges.Add(new(bottomBrand.Value, new Rectangle(cursorX, bottomY, iconSlotWidth, height),
                            false, 0, 0, 0));
                    }
                    else
                    {
                        ProviderBrand brand = topBrand ?? bottomBrand!.Value;
                        badges.Add(new(brand, new Rectangle(cursorX, colTop, iconSlotWidth, colHeight),
                            drawDivider, dividerX, colTop + S(4, scale), colBottom - S(4, scale)));
                    }

                    contentX += iconSlotWidth + iconInnerGap;
                }

                if (topVisible)
                {
                    var bounds = new Rectangle(contentX, outerPad, topWidth, height);
                    result.Add(new(topId, bounds, bounds, IsResetPanel(topId) ? bounds : Rectangle.Empty));
                }

                if (bottomVisible)
                {
                    int y = outerPad + (firstRowVisible ? height + rowGap : 0);
                    var bounds = new Rectangle(contentX, y, bottomWidth, height);
                    result.Add(new(bottomId, bounds, bounds, IsResetPanel(bottomId) ? bounds : Rectangle.Empty));
                }

                bool isResetCol = (!hasProvider) && ((topVisible && IsResetPanel(topId)) || (bottomVisible && IsResetPanel(bottomId)));
                cursorX = contentX + colCellWidth + (isResetCol ? resetGap : colGap);
            }
        }

        if (!settings.ShowActivityPanel)
            return (result, badges);

        int activityWidth = S(12, scale);
        int activityGap = S(4, scale);
        int position = AppSettings.NormalizeActivityPanelPosition(
            settings.CompactBarStyle, settings.ActivityPanelPosition);
        int activityHeight = result.Count > 0
            ? Math.Max(S(GridRowHeight * 2 + 2, scale), result.Max(p => p.Bounds.Bottom) - outerPad)
            : S(GridRowHeight * 2 + 2, scale);

        if (rows)
        {
            int x = position == 0 || result.Count == 0
                ? outerPad
                : result.Max(panel => panel.Bounds.Right) + activityGap;
            if (position == 0)
                result = result.Select(panel => MoveX(panel, activityWidth + activityGap)).ToList();
            result.Add(new(PanelId.CodexActivity,
                new Rectangle(x, outerPad, activityWidth, S(GridRowHeight * 2 + 2, scale)),
                Rectangle.Empty, Rectangle.Empty));
            return (result, badges);
        }

        int insertionX = outerPad;
        if (position > 0)
        {
            insertionX = result
                .Where(panel => Array.IndexOf(order, panel.Panel) % cols < position)
                .Select(panel => panel.Bounds.Right)
                .DefaultIfEmpty(outerPad)
                .Max() + activityGap;
        }
        int delta = activityWidth + activityGap;
        result = result.Select(panel =>
        {
            int slot = Array.IndexOf(order, panel.Panel);
            return slot >= 0 && slot % cols >= position ? MoveX(panel, delta) : panel;
        }).ToList();
        badges = badges.Select(badge => badge.Bounds.X >= insertionX - S(2, scale)
            ? badge with
            {
                Bounds = new Rectangle(badge.Bounds.X + delta, badge.Bounds.Y, badge.Bounds.Width, badge.Bounds.Height),
                DividerX = badge.DrawDividerBefore ? badge.DividerX + delta : badge.DividerX
            }
            : badge).ToList();

        result.Add(new(PanelId.CodexActivity,
            new Rectangle(insertionX, outerPad, activityWidth, activityHeight),
            Rectangle.Empty, Rectangle.Empty));
        return (result, badges);
    }

    private static int MeasureGridPanelWidth(AppSettings settings, PanelId id, int metricWidth, float scale)
    {
        if (IsResetPanel(id))
            return S(settings.Metric(id).ShowResetTimeLabel ? ResetPanelWidthWithLabel : ResetPanelWidthWithoutLabel, scale);
        return metricWidth + (settings.ShouldShowResetTime(id) ? S(InlineResetWidth, scale) : 0);
    }

    private static PanelLayout MoveX(PanelLayout panel, int delta) => panel with
    {
        Bounds = new Rectangle(panel.Bounds.X + delta, panel.Bounds.Y, panel.Bounds.Width, panel.Bounds.Height),
        Content = new Rectangle(panel.Content.X + delta, panel.Content.Y, panel.Content.Width, panel.Content.Height),
        Reset = panel.Reset.IsEmpty ? panel.Reset : new Rectangle(panel.Reset.X + delta, panel.Reset.Y, panel.Reset.Width, panel.Reset.Height)
    };

    private static bool HasCompletePanelOrder(PanelId[]? order)
    {
        if (order is not { Length: AppSettings.GridSlotCount })
            return false;
        int seen = 0;
        foreach (PanelId id in order)
        {
            int value = (int)id;
            if ((uint)value >= AppSettings.GridSlotCount || (seen & (1 << value)) != 0)
                return false;
            seen |= 1 << value;
        }
        return seen == ((1 << AppSettings.GridSlotCount) - 1);
    }

    internal static bool IsResetPanel(PanelId id) => id is PanelId.FiveHourReset or PanelId.WeeklyReset;

    internal static bool IsPanelVisible(AppSettings settings, PanelId id) => id == PanelId.CodexActivity
        ? settings.ShowActivityPanel
        : IsResetPanel(id)
        ? false : settings.Metric(id).Enabled;

    public static Size CalculateSize(AppSettings settings, float scale, int taskbarHeight)
        => CalculateSize(Layout(settings, scale, taskbarHeight), scale);

    internal static Size CalculateSize(IReadOnlyList<PanelLayout> panels, float scale)
    {
        if (panels.Count == 0)
            return new Size(1, 1);
        int right = 0, bottom = 0;
        foreach (PanelLayout panel in panels)
        {
            right = Math.Max(right, panel.Bounds.Right);
            bottom = Math.Max(bottom, panel.Bounds.Bottom);
        }
        return new Size(right + S(2, scale), bottom + S(2, scale));
    }

    public static void Draw(Graphics graphics, Size size, AppSettings settings, UsageSnapshot snapshot,
        SystemUsageSnapshot systemUsage, float scale, bool themeResolved = false) =>
        DrawWithRegions(graphics, size, settings, snapshot, systemUsage, scale, themeResolved: themeResolved);

    internal static void DrawWithRegions(Graphics graphics, Size size, AppSettings settings, UsageSnapshot snapshot,
        SystemUsageSnapshot systemUsage, float scale, List<HitRegion>? regions = null, bool themeResolved = false,
        CodexActivityState activityState = CodexActivityState.Unknown, bool activityPulseBright = true)
    {
        if (!themeResolved)
            settings = AppearanceTheme.Resolve(settings);
        MetricVisual[] metrics = Metrics(settings, snapshot);
        graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        graphics.TextContrast = 0;
        DrawBackground(graphics, size, settings, metrics, scale);
        int gaugeHeight = Math.Max(1, size.Height - S(4, scale));
        using var primaryFont = new Font("Segoe UI", 9.5f, FontStyle.Bold, GraphicsUnit.Point);
        int maxLinearTitleWidth = Math.Max(S(21, scale), LinearPanelTitles.Max(title =>
            MeasureThemeTextWidth(graphics, title, primaryFont)));

        var (panels, badges) = ComputeLayout(settings, scale, gaugeHeight);

        bool lightTheme = CompactBarTheme.IsLight(settings.ThemeVariant);
        Color foreground = CompactBarTheme.Foreground(settings.CodexPalette, settings.ThemeVariant);

        foreach (BrandBadge badge in badges)
        {
            if (badge.DrawDividerBefore)
            {
                using var dividerPen = new Pen(Color.FromArgb(lightTheme ? 38 : 42, foreground), Math.Max(1f, scale));
                graphics.DrawLine(dividerPen, badge.DividerX, badge.DividerTop, badge.DividerX, badge.DividerBottom);
            }
            int iconSize = Math.Min(
                Math.Max(S(12, scale), badge.Bounds.Width - S(4, scale)),
                Math.Max(S(12, scale), Math.Min(S(16, scale), badge.Bounds.Height - S(4, scale))));
            var iconRect = new Rectangle(
                badge.Bounds.X + (badge.Bounds.Width - iconSize) / 2,
                badge.Bounds.Y + (badge.Bounds.Height - iconSize) / 2,
                iconSize,
                iconSize);
            DrawProviderBrandIcon(graphics, badge.Brand, iconRect, lightTheme, scale);
        }

        foreach (var panel in panels)
        {
            regions?.Add(new(panel.Panel, Element.Panel, panel.Bounds));
            void Hit(Element element, Rectangle bounds) => regions?.Add(new(panel.Panel, element, bounds));
            if (panel.Panel == PanelId.CodexActivity)
            {
                Rectangle dot = DrawActivity(graphics, panel.Bounds, settings, activityState, scale, activityPulseBright);
                Hit(Element.ActivityDot, dot);
                continue;
            }
            if (IsResetPanel(panel.Panel))
            {
                MetricSettings resetSettings = settings.Metric(panel.Panel);
                string resetText = FormatResetCountdown(panel.Panel, snapshot, DateTimeOffset.Now);
                Color resetColor = HexColor.ParseOrDefault(resetSettings.ResetTimeColor, foreground);
                Rectangle timeBounds = panel.Bounds;
                if (resetSettings.ShowResetTimeLabel)
                {
                    int labelWidth = S(ResetLabelColumnWidth, scale);
                    var labelBounds = new Rectangle(panel.Bounds.X, panel.Bounds.Y, labelWidth, panel.Bounds.Height);
                    DrawThemeText(graphics, panel.Panel == PanelId.WeeklyReset ? "WK" : "5H", primaryFont,
                        labelBounds, resetColor,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                        TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
                    timeBounds = new Rectangle(labelBounds.Right, panel.Bounds.Y,
                        panel.Bounds.Width - labelWidth, panel.Bounds.Height);
                }
                DrawThemeText(graphics, resetText, primaryFont, timeBounds, resetColor,
                    TextFormatFlags.Left |
                    TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                    TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
                Hit(Element.ResetTime, panel.Reset);
                continue;
            }
            MetricVisual metric = metrics[(int)panel.Panel];
            if (settings.CompactBarStyle is CompactBarStyle.CircularGauges or CompactBarStyle.MinimalIcons)
            {
                var state = graphics.Save();
                graphics.TranslateTransform(panel.Content.X, panel.Content.Y);
                graphics.SetClip(new Rectangle(Point.Empty, panel.Content.Size));
                if (settings.CompactBarStyle == CompactBarStyle.CircularGauges)
                    DrawCircularGauges(graphics, [metric], scale, settings.ThemeVariant, settings.CodexPalette);
                else DrawMinimalIcons(graphics, [metric], scale, settings.ThemeVariant, settings.CodexPalette);
                graphics.Restore(state);
                Hit(Element.Label, new Rectangle(panel.Content.X, panel.Content.Y, panel.Content.Width, S(18, scale)));
                var lower = new Rectangle(panel.Content.X, panel.Content.Y + S(18, scale), panel.Content.Width, Math.Max(1, panel.Content.Height - S(18, scale)));
                if (metric.Settings.Presentation != MetricPresentation.PercentOnly) Hit(Element.Bar, lower);
                if (metric.Settings.Presentation != MetricPresentation.BarOnly)
                {
                    var value = lower;
                    if (settings.CompactBarStyle == CompactBarStyle.CircularGauges) value.Inflate(-S(10, scale), -S(5, scale));
                    else value.Height = Math.Min(value.Height, S(22, scale));
                    Hit(Element.Percent, value);
                }
            }
            else if (settings.CompactBarStyle == CompactBarStyle.CompactRows)
            {
                var state = graphics.Save();
                graphics.TranslateTransform(panel.Content.X, panel.Content.Y - S(4, scale));
                DrawCompactRows(graphics, [metric], scale, settings.ThemeVariant, settings.CodexPalette);
                graphics.Restore(state);
                Hit(Element.Label, new Rectangle(panel.Content.X, panel.Content.Y, S(58, scale), panel.Content.Height));
                if (metric.Settings.Presentation != MetricPresentation.PercentOnly)
                    Hit(Element.Bar, new Rectangle(panel.Content.X + S(62, scale), panel.Content.Y, S(118, scale), panel.Content.Height));
                if (metric.Settings.Presentation != MetricPresentation.BarOnly)
                    Hit(Element.Percent, new Rectangle(panel.Content.X + S(184, scale), panel.Content.Y, S(42, scale), panel.Content.Height));
            }
            else
            {
                LinearStyle style = settings.CompactBarStyle switch
                {
                    CompactBarStyle.LabelBoxes => LinearStyle.LabelBoxes,
                    CompactBarStyle.Cards => LinearStyle.Cards,
                    CompactBarStyle.RoundedCapsules => LinearStyle.Capsules,
                    CompactBarStyle.NeonGlow => LinearStyle.Neon,
                    CompactBarStyle.Light => LinearStyle.Light,
                    CompactBarStyle.Gradient => LinearStyle.Gradient,
                    _ => LinearStyle.Dark
                };
                DrawLinearMetric(graphics, panel.Content, metric, style, settings.ThemeVariant,
                    settings.CodexPalette, scale, primaryFont, maxLinearTitleWidth, Hit);
            }
        }
    }

    internal static string PanelTitle(PanelId id) => id switch
    {
        PanelId.FiveHour => "ChatGPT 5H",
        PanelId.Weekly => "ChatGPT WK",
        PanelId.GeminiFiveHour => "Gemini 5H",
        PanelId.GeminiWeekly => "Gemini WK",
        PanelId.ClaudeFiveHour => "Claude 5H",
        PanelId.ClaudeWeekly => "Claude WK",
        PanelId.FiveHourReset => "5H ↻",
        PanelId.WeeklyReset => "WK ↻",
        PanelId.CodexActivity => "Codex",
        _ => "WK"
    };

    private static ProviderBrand? BrandFor(PanelId id) => id switch
    {
        PanelId.FiveHour or PanelId.Weekly => ProviderBrand.ChatGpt,
        PanelId.GeminiFiveHour or PanelId.GeminiWeekly => ProviderBrand.Gemini,
        PanelId.ClaudeFiveHour or PanelId.ClaudeWeekly => ProviderBrand.Claude,
        _ => null
    };

    private static Rectangle DrawActivity(Graphics graphics, Rectangle bounds, AppSettings settings,
        CodexActivityState state, float scale, bool activityPulseBright)
    {
        Color color = ActivityColor(settings, state, activityPulseBright);
        int diameter = Math.Max(S(6, scale), Math.Min(bounds.Width - S(2, scale), S(8, scale)));
        int travel = Math.Max(0, bounds.Height - diameter - S(2, scale));
        int y = bounds.Y + S(1, scale)
                + (int)Math.Round(travel * (100 - Math.Clamp(settings.ActivityDotPositionPercent, 0, 100)) / 100d);
        var dot = new Rectangle(bounds.X + (bounds.Width - diameter) / 2, y, diameter, diameter);
        SmoothingMode old = graphics.SmoothingMode;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var brush = new SolidBrush(color);
        if (state == CodexActivityState.Unknown)
        {
            using var pen = new Pen(color, Math.Max(1, S(1, scale)));
            graphics.DrawEllipse(pen, dot);
        }
        else
        {
            graphics.FillEllipse(brush, dot);
        }
        graphics.SmoothingMode = old;
        return dot;
    }

    internal static Color ActivityColor(AppSettings settings, CodexActivityState state,
        bool activityPulseBright = true)
    {
        Color foreground = CompactBarTheme.Foreground(settings.CodexPalette, settings.ThemeVariant);
        Color accent = HexColor.ParseOrDefault(
            CompactBarPaletteCatalog.Get(settings.CodexPalette, settings.ThemeVariant).Accent,
            foreground);
        string custom = state switch
        {
            CodexActivityState.Working => settings.ActivityWorkingColor,
            CodexActivityState.Completed => settings.ActivityCompletedColor,
            CodexActivityState.Interrupted => settings.ActivityInterruptedColor,
            _ => settings.ActivityUnknownColor
        };
        Color fallback = state switch
        {
            CodexActivityState.Working => accent,
            CodexActivityState.Completed => Color.FromArgb(115, foreground),
            CodexActivityState.Interrupted => Color.FromArgb(220, 224, 168, 78),
            _ => Color.FromArgb(190, foreground)
        };
        Color color = HexColor.ParseOrDefault(custom, fallback);
        if (state != CodexActivityState.Working || activityPulseBright)
            return color;
        return Color.FromArgb((int)Math.Round(color.A * 72d / 255d), color);
    }

    private static MetricVisual[] Metrics(AppSettings settings, UsageSnapshot? snapshot)
    {
        double? PercentOf(QuotaWindow? window) => window is null
            ? null
            : settings.PercentageMode == PercentageMode.Remaining
                ? window.RemainingPercent
                : window.UsedPercent;

        AntigravityUsageSnapshot? agy = snapshot?.Antigravity;
        return
        [
            new MetricVisual(0, "5H", PercentOf(snapshot?.FiveHour), settings.FiveHour, ProviderBrand.ChatGpt,
                snapshot?.FiveHour?.ResetsAt, false, settings.ShouldShowResetTime(PanelId.FiveHour)),
            new MetricVisual(1, "WK", PercentOf(snapshot?.Weekly), settings.Weekly, ProviderBrand.ChatGpt,
                snapshot?.Weekly?.ResetsAt, true, settings.ShouldShowResetTime(PanelId.Weekly)),
            new MetricVisual(2, "5H", PercentOf(agy?.GeminiFiveHour), settings.GeminiFiveHour, ProviderBrand.Gemini,
                agy?.GeminiFiveHour?.ResetsAt, false, settings.ShouldShowResetTime(PanelId.GeminiFiveHour)),
            new MetricVisual(3, "WK", PercentOf(agy?.GeminiWeekly), settings.GeminiWeekly, ProviderBrand.Gemini,
                agy?.GeminiWeekly?.ResetsAt, true, settings.ShouldShowResetTime(PanelId.GeminiWeekly)),
            new MetricVisual(4, "5H", PercentOf(agy?.ClaudeFiveHour), settings.ClaudeFiveHour, ProviderBrand.Claude,
                agy?.ClaudeFiveHour?.ResetsAt, false, settings.ShouldShowResetTime(PanelId.ClaudeFiveHour)),
            new MetricVisual(5, "WK", PercentOf(agy?.ClaudeWeekly), settings.ClaudeWeekly, ProviderBrand.Claude,
                agy?.ClaudeWeekly?.ResetsAt, true, settings.ShouldShowResetTime(PanelId.ClaudeWeekly))
        ];
    }

    private static void DrawBackground(
        Graphics graphics,
        Size size,
        AppSettings settings,
        MetricVisual[] metrics,
        float scale)
    {
        Color configured = HexColor.ParseOrDefault(settings.BackgroundColor, Color.FromArgb(255, 22, 24, 28));
        // UpdateLayeredWindow lets fully transparent pixels pass mouse input
        // through to windows behind the bar. Alpha 1 remains visually
        // transparent while keeping the complete Compact Bar draggable.
        int alpha = settings.TransparentBackground ? 1 : Math.Max(1, (int)configured.A);
        Rectangle area = new(0, 0, Math.Max(1, size.Width - 1), Math.Max(1, size.Height - 1));
        int radius = S(8, scale);
        using GraphicsPath backgroundPath = Rounded(area, radius);

        if (settings.CompactBarStyle == CompactBarStyle.Gradient)
        {
            Color left = MetricColor(metrics[0], Color.FromArgb(52, 130, 150));
            Color right = MetricColor(metrics[^1], Color.FromArgb(90, 68, 170));
            bool lightTheme = CompactBarTheme.IsLight(settings.ThemeVariant);
            Color baseColor = lightTheme
                ? Color.FromArgb(244, 247, 250)
                : configured;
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

        if (metrics.Any(m => m.Settings.Enabled) && settings.CompactBarStyle == CompactBarStyle.NeonGlow && size.Width > 4 && size.Height > 4)
        {
            Color accent = MetricColor(metrics.FirstOrDefault(metric => metric.Settings.Enabled), Color.Cyan);
            using var border = new Pen(Color.FromArgb(170, accent), S(1, scale));
            graphics.DrawPath(border, backgroundPath);
        }
    }

    private static void DrawLinearMetric(
        Graphics graphics,
        Rectangle bounds,
        MetricVisual metric,
        LinearStyle style,
        ThemeVariant theme,
        CodexPalette palette,
        float scale,
        Font font,
        int maxTitleWidth,
        Action<Element, Rectangle>? hit = null)
    {
        bool light = CompactBarTheme.IsLight(theme);
        Color fillColor = MetricColor(metric, Color.FromArgb(98, 214, 167));
        Color trackColor = CompactBarTheme.Track(metric.Settings.TrackColor, palette, theme);
        Color textColor = CompactBarTheme.Foreground(palette, theme);
        Color titleColor = style is LinearStyle.Neon or LinearStyle.LabelBoxes
            ? fillColor
            : textColor;
        if (style is LinearStyle.Cards or LinearStyle.Capsules)
        {
            int radius = style == LinearStyle.Capsules ? bounds.Height / 2 : S(5, scale);
            using var cellBrush = new SolidBrush(Color.FromArgb(light ? 38 : 30, fillColor.R, fillColor.G, fillColor.B));
            using GraphicsPath cellPath = Rounded(bounds, radius);
            graphics.FillPath(cellBrush, cellPath);
        }

        titleColor = HexColor.ParseOrDefault(metric.Settings.LabelColor, titleColor);
        textColor = HexColor.ParseOrDefault(metric.Settings.PercentColor, textColor);
        using var textBrush = new SolidBrush(textColor);
        using var titleBrush = new SolidBrush(titleColor);
        string percentText = PercentText(metric.Percent);
        int measuredTitleWidth = MeasureThemeTextWidth(graphics, metric.Title, font);
        int graphStartX = bounds.X + maxTitleWidth + (style switch
        {
            LinearStyle.LabelBoxes => S(1, scale) + S(8, scale) + S(4, scale),
            _ => S(3, scale) + S(4, scale)
        });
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
            DrawCenteredText(graphics, metric.Title, font, titleBrush, label);
            contentX = Math.Max(label.Right + S(4, scale), graphStartX);
        }
        else
        {
            contentX = bounds.X + S(3, scale);
            int titleWidth = measuredTitleWidth + S(4, scale);
            var titleBounds = new Rectangle(contentX, bounds.Y, titleWidth, bounds.Height);
            DrawThemeText(graphics, metric.Title, font,
                titleBounds, titleBrush.Color,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            contentX = Math.Max(contentX + titleWidth, graphStartX);
        }

        hit?.Invoke(Element.Label, new Rectangle(bounds.X, bounds.Y, contentX - bounds.X, bounds.Height));
        int resetSlotWidth = metric.ShowResetTime ? S(InlineResetWidth, scale) : 0;
        int metricRight = bounds.Right - resetSlotWidth;
        if (metric.ShowResetTime)
        {
            string resetText = metric.ResetsAt is null
                ? "--"
                : "↻" + FormatResetTime(metric.ResetsAt, metric.IsWeekly, DateTimeOffset.Now);
            Color baseForeground = CompactBarTheme.Foreground(palette, theme);
            Color defaultResetColor = Color.FromArgb(metric.ResetsAt is null ? 115 : 185, baseForeground);
            Color resetColor = HexColor.ParseOrDefault(metric.Settings.ResetTimeColor, defaultResetColor);
            using var resetFont = new Font("Segoe UI", 8.25f, FontStyle.Bold, GraphicsUnit.Point);
            var resetBounds = new Rectangle(metricRight + S(2, scale), bounds.Y,
                Math.Max(1, resetSlotWidth - S(3, scale)), bounds.Height);
            DrawThemeText(graphics, resetText, resetFont, resetBounds, resetColor,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            hit?.Invoke(Element.ResetTime, resetBounds);
        }

        int valueWidth = MeasureThemeTextWidth(graphics, percentText, font) + S(4, scale);
        var valueBounds = new Rectangle(metricRight - valueWidth, bounds.Y,
            valueWidth - S(2, scale), bounds.Height);
        if (metric.Settings.Presentation != MetricPresentation.BarOnly)
        {
            DrawThemeText(graphics, percentText, font, valueBounds, textBrush.Color,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            hit?.Invoke(Element.Percent, valueBounds);
        }
        if (metric.Settings.Presentation != MetricPresentation.PercentOnly)
        {
            var track = new Rectangle(contentX, bounds.Y + (bounds.Height - S(6, scale)) / 2,
                Math.Max(S(8, scale), metricRight - contentX - valueWidth - S(3, scale)), S(6, scale));
            hit?.Invoke(Element.Bar, new Rectangle(track.X, bounds.Y, track.Width, bounds.Height));
            DrawTrack(graphics, track, metric.Percent, trackColor, fillColor, style == LinearStyle.Neon, scale);
        }
    }

    private static void DrawCircularGauges(Graphics graphics, MetricVisual[] metrics, float scale, ThemeVariant theme, CodexPalette palette)
    {
        int height = Math.Max(1, (int)Math.Round(graphics.VisibleClipBounds.Height));
        int titleHeight = Math.Min(S(17, scale), Math.Max(S(12, scale), height / 3));
        int diameter = Math.Max(S(12, scale), height - titleHeight - S(4, scale));
        int cellWidth = Math.Max(S(50, scale), (int)Math.Round(height * 1.15d));
        int index = 0;
        foreach (MetricVisual metric in metrics.Where(metric => metric.Settings.Enabled))
        {
            Color color = MetricColor(metric, Color.CornflowerBlue);
            int x = S(3, scale) + index * cellWidth;
            var gauge = new Rectangle(
                x + (cellWidth - diameter) / 2,
                titleHeight + S(1, scale),
                diameter,
                diameter);
            using var font = new Font("Segoe UI", 8.5f, FontStyle.Bold, GraphicsUnit.Point);
            using var boldFont = new Font("Segoe UI", diameter < S(34, scale) ? 7.5f : 9f, FontStyle.Bold, GraphicsUnit.Point);
            using var titleBrush = new SolidBrush(HexColor.ParseOrDefault(metric.Settings.LabelColor, color));
            Color textColor = CompactBarTheme.Foreground(palette, theme);
            using var valueBrush = new SolidBrush(HexColor.ParseOrDefault(metric.Settings.PercentColor, textColor));
            DrawCenteredText(graphics, metric.Title, font, titleBrush, new Rectangle(x, 0, cellWidth, titleHeight));
            float penWidth = Math.Max(2f, Math.Min(S(6, scale), diameter / 7f));
            using var trackPen = new Pen(CompactBarTheme.Track(metric.Settings.TrackColor, palette, theme), penWidth);
            using var fillPen = new Pen(color, penWidth) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            if (metric.Settings.Presentation != MetricPresentation.PercentOnly)
            {
                graphics.DrawArc(trackPen, gauge, -90, 360);
                if (metric.Percent is not null)
                    graphics.DrawArc(fillPen, gauge, -90, (float)(360d * Math.Clamp(metric.Percent.Value, 0d, 100d) / 100d));
            }
            if (metric.Settings.Presentation != MetricPresentation.BarOnly)
                DrawCenteredText(graphics, PercentText(metric.Percent), boldFont, valueBrush, gauge);
            index++;
        }
    }

    private static void DrawCompactRows(Graphics graphics, MetricVisual[] metrics, float scale, ThemeVariant theme, CodexPalette palette)
    {
        bool lightTheme = CompactBarTheme.IsLight(theme);
        int row = 0;
        foreach (MetricVisual metric in metrics.Where(metric => metric.Settings.Enabled))
        {
            int y = S(4 + row * 21, scale);
            Color color = MetricColor(metric, Color.CornflowerBlue);
            Color track = CompactBarTheme.Track(metric.Settings.TrackColor, palette, theme);
            Color textColor = CompactBarTheme.Foreground(palette, theme);
            using var font = new Font("Segoe UI", 9.5f, FontStyle.Bold, GraphicsUnit.Point);
            DrawProviderBrandIcon(graphics, metric.Brand, new Rectangle(S(5, scale), y + S(3, scale), S(14, scale), S(14, scale)), lightTheme, scale);
            using var labelBrush = new SolidBrush(HexColor.ParseOrDefault(metric.Settings.LabelColor, textColor));
            using var percentBrush = new SolidBrush(HexColor.ParseOrDefault(metric.Settings.PercentColor, textColor));
            graphics.DrawString(metric.Title, font, labelBrush, S(24, scale), y);

            int trackX = S(62, scale);
            int valueWidth = S(42, scale);
            if (metric.Settings.Presentation != MetricPresentation.PercentOnly)
            {
                var trackBounds = new Rectangle(trackX, y + S(7, scale), S(222, scale) - trackX - valueWidth, S(6, scale));
                DrawTrack(graphics, trackBounds, metric.Percent, track, color, false, scale);
            }
            if (metric.Settings.Presentation != MetricPresentation.BarOnly)
                graphics.DrawString(PercentText(metric.Percent), font, percentBrush, S(184, scale), y);
            row++;
        }
    }

    private static void DrawMinimalIcons(Graphics graphics, MetricVisual[] metrics, float scale, ThemeVariant theme, CodexPalette palette)
    {
        bool lightTheme = CompactBarTheme.IsLight(theme);
        int index = 0;
        foreach (MetricVisual metric in metrics.Where(metric => metric.Settings.Enabled))
        {
            int x = S(5 + index * 72, scale);
            Color color = MetricColor(metric, Color.CornflowerBlue);
            using var font = new Font("Segoe UI", 9f, FontStyle.Bold, GraphicsUnit.Point);
            using var boldFont = new Font("Segoe UI", 9.5f, FontStyle.Bold, GraphicsUnit.Point);
            Color textColor = CompactBarTheme.Foreground(palette, theme);
            using var titleBrush = new SolidBrush(HexColor.ParseOrDefault(metric.Settings.LabelColor, textColor));
            using var valueBrush = new SolidBrush(HexColor.ParseOrDefault(metric.Settings.PercentColor, color));
            DrawProviderBrandIcon(graphics, metric.Brand, new Rectangle(x, S(6, scale), S(14, scale), S(14, scale)), lightTheme, scale);
            graphics.DrawString(metric.Title, font, titleBrush, x + S(19, scale), S(4, scale));
            if (metric.Settings.Presentation != MetricPresentation.BarOnly)
                graphics.DrawString(PercentText(metric.Percent), boldFont, valueBrush, x + S(18, scale), S(24, scale));
            if (metric.Settings.Presentation != MetricPresentation.PercentOnly)
                DrawTrack(graphics, new Rectangle(x + S(4, scale), S(42, scale), S(60, scale), S(4, scale)), metric.Percent,
                    CompactBarTheme.Track(metric.Settings.TrackColor, palette, theme), color, false, scale);
            if (index > 0)
            {
                using var divider = new Pen(lightTheme ? Color.FromArgb(55, 30, 34, 42) : Color.FromArgb(65, 255, 255, 255), S(1, scale));
                graphics.DrawLine(divider, x - S(6, scale), S(8, scale), x - S(6, scale), S(40, scale));
            }
            index++;
        }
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

    private static void DrawProviderBrandIcon(
        Graphics graphics,
        ProviderBrand brand,
        Rectangle bounds,
        bool lightTheme,
        float scale)
    {
        SmoothingMode prevSmoothing = graphics.SmoothingMode;
        PixelOffsetMode prevPixel = graphics.PixelOffsetMode;
        graphics.SmoothingMode = SmoothingMode.HighQuality;
        graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;

        try
        {
            switch (brand)
            {
                case ProviderBrand.ChatGpt:
                    DrawChatGptIcon(graphics, bounds, lightTheme);
                    break;
                case ProviderBrand.Gemini:
                    DrawGeminiIcon(graphics, bounds);
                    break;
                case ProviderBrand.Claude:
                    DrawClaudeIcon(graphics, bounds, lightTheme);
                    break;
            }
        }
        finally
        {
            graphics.SmoothingMode = prevSmoothing;
            graphics.PixelOffsetMode = prevPixel;
        }
    }

    private static void DrawChatGptIcon(Graphics graphics, Rectangle bounds, bool lightTheme)
    {
        // OpenAI / ChatGPT 6-petal interwoven hexagonal knot
        Color strokeColor = lightTheme
            ? Color.FromArgb(255, 16, 163, 127)
            : Color.FromArgb(255, 25, 195, 125);
        float cx = bounds.X + bounds.Width / 2f;
        float cy = bounds.Y + bounds.Height / 2f;
        float radius = Math.Min(bounds.Width, bounds.Height) * 0.46f;
        float penWidth = Math.Max(1.25f, radius * 0.22f);

        using var pen = new Pen(strokeColor, penWidth)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round
        };

        float loopRadius = radius * 0.42f;
        float offsetDist = radius * 0.45f;
        for (int i = 0; i < 6; i++)
        {
            double angle = (i * 60d - 90d) * Math.PI / 180d;
            float px = cx + (float)(Math.Cos(angle) * offsetDist);
            float py = cy + (float)(Math.Sin(angle) * offsetDist);
            float startDeg = (float)(i * 60d - 145d);
            graphics.DrawArc(
                pen,
                px - loopRadius,
                py - loopRadius,
                loopRadius * 2f,
                loopRadius * 2f,
                startDeg,
                215f);
        }

        // Subtle inner hexagon link for unmistakable OpenAI blossom center
        float innerR = radius * 0.26f;
        var hex = new PointF[6];
        for (int i = 0; i < 6; i++)
        {
            double a = (i * 60d - 60d) * Math.PI / 180d;
            hex[i] = new PointF(cx + (float)(Math.Cos(a) * innerR), cy + (float)(Math.Sin(a) * innerR));
        }
        using var innerPen = new Pen(strokeColor, Math.Max(1.0f, penWidth * 0.78f))
        {
            LineJoin = LineJoin.Round
        };
        graphics.DrawPolygon(innerPen, hex);
    }

    private static void DrawGeminiIcon(Graphics graphics, Rectangle bounds)
    {
        // Google Gemini 4-point concave sparkle star with blue-to-violet gradient
        float cx = bounds.X + bounds.Width / 2f;
        float cy = bounds.Y + bounds.Height / 2f;
        float r = Math.Min(bounds.Width, bounds.Height) * 0.50f;
        float c = r * 0.28f;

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
            new PointF(bounds.Left, bounds.Top),
            new PointF(bounds.Right, bounds.Bottom),
            Color.FromArgb(255, 66, 133, 244),
            Color.FromArgb(255, 168, 112, 248));
        brush.InterpolationColors = new ColorBlend
        {
            Colors =
            [
                Color.FromArgb(255, 56, 160, 255),
                Color.FromArgb(255, 110, 128, 252),
                Color.FromArgb(255, 178, 108, 246)
            ],
            Positions = [0f, 0.52f, 1f]
        };
        graphics.FillPath(brush, path);
    }

    private static void DrawClaudeIcon(Graphics graphics, Rectangle bounds, bool lightTheme)
    {
        // Anthropic Claude iconic terracotta starburst spark
        Color color = lightTheme
            ? Color.FromArgb(255, 217, 119, 87)
            : Color.FromArgb(255, 232, 131, 96);
        float cx = bounds.X + bounds.Width / 2f;
        float cy = bounds.Y + bounds.Height / 2f;
        float r = Math.Min(bounds.Width, bounds.Height) * 0.48f;
        float penWidth = Math.Max(1.3f, r * 0.25f);

        using var pen = new Pen(color, penWidth)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        };

        // 10 crisp rays with Claude's slight signature length rhythm
        const int rayCount = 10;
        for (int i = 0; i < rayCount; i++)
        {
            double angle = (i * (360d / rayCount) - 82d) * Math.PI / 180d;
            float len = i % 2 == 0 ? r : r * 0.78f;
            float x1 = cx + (float)(Math.Cos(angle) * (r * 0.12f));
            float y1 = cy + (float)(Math.Sin(angle) * (r * 0.12f));
            float x2 = cx + (float)(Math.Cos(angle) * len);
            float y2 = cy + (float)(Math.Sin(angle) * len);
            graphics.DrawLine(pen, x1, y1, x2, y2);
        }

        float coreR = r * 0.22f;
        using var brush = new SolidBrush(color);
        graphics.FillEllipse(brush, cx - coreR, cy - coreR, coreR * 2f, coreR * 2f);
    }

    private static void DrawCenteredText(
        Graphics graphics,
        string text,
        Font font,
        SolidBrush brush,
        Rectangle bounds)
    {
        DrawThemeText(graphics, text, font, bounds, brush.Color,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
            TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
    }

    private static void DrawThemeText(Graphics graphics, string text, Font font, Rectangle bounds, Color color,
        TextFormatFlags flags)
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

    private static Color MetricColor(MetricVisual metric, Color fallback)
    {
        Color color = HexColor.ParseOrDefault(metric.Settings.FillColor, fallback);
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

    private readonly record struct MetricVisual(
        int Slot,
        string Title,
        double? Percent,
        MetricSettings Settings,
        ProviderBrand Brand,
        DateTimeOffset? ResetsAt,
        bool IsWeekly,
        bool ShowResetTime);

    private enum ProviderBrand
    {
        ChatGpt,
        Gemini,
        Claude
    }

    private enum LinearStyle
    {
        Dark,
        LabelBoxes,
        Neon,
        Light,
        Cards,
        Capsules,
        Gradient
    }
}

internal static class CompactBarTheme
{
    public static bool IsLight(ThemeVariant variant) =>
        variant is ThemeVariant.Light or ThemeVariant.CodexLight;

    public static Color Foreground(CodexPalette palette, ThemeVariant variant) =>
        ParseColor(CompactBarPaletteCatalog.Get(palette, variant).Foreground, Color.White);

    public static string DefaultFill(CodexPalette palette, ThemeVariant variant)
    {
        Color accent = ParseColor(
            CompactBarPaletteCatalog.EffectiveAccent(palette, variant),
            Color.CornflowerBlue);
        return HexColor.Format(accent, includeAlpha: true);
    }

    public static string DefaultTrack(CodexPalette palette, ThemeVariant variant)
    {
        CodexPaletteColors colors = CompactBarPaletteCatalog.Get(palette, variant);
        Color surface = ParseColor(colors.Surface, Color.FromArgb(58, 61, 69));
        Color foreground = ParseColor(colors.Foreground, Color.White);
        return HexColor.Format(
            Mix(surface, foreground, IsLight(variant) ? 0.16f : 0.2f),
            includeAlpha: true);
    }

    public static Color Track(string configured, CodexPalette palette, ThemeVariant variant)
    {
        if (!string.Equals(configured, "#3A3D45", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(configured, "#FF3A3D45", StringComparison.OrdinalIgnoreCase))
        {
            Color custom = HexColor.ParseOrDefault(configured, Color.FromArgb(58, 61, 69));
            return IsLight(variant) ? Mix(custom, Color.White, 0.72f) : custom;
        }

        return HexColor.ParseOrDefault(
            DefaultTrack(palette, variant),
            Color.FromArgb(58, 61, 69));
    }

    public static string DefaultBackground(CompactBarStyle style, CodexPalette palette, ThemeVariant variant)
    {
        Color background = ParseColor(
            CompactBarPaletteCatalog.Get(palette, variant).Background,
            IsLight(variant) ? Color.White : Color.FromArgb(22, 24, 28));
        return HexColor.Format(background, includeAlpha: true);
    }

    private static Color ParseColor(string value, Color fallback) =>
        HexColor.ParseOrDefault(value, fallback);

    private static Color Mix(Color first, Color second, float secondWeight)
    {
        float weight = Math.Clamp(secondWeight, 0f, 1f);
        return Color.FromArgb(
            (int)Math.Round(first.R * (1f - weight) + second.R * weight),
            (int)Math.Round(first.G * (1f - weight) + second.G * weight),
            (int)Math.Round(first.B * (1f - weight) + second.B * weight));
    }
}
