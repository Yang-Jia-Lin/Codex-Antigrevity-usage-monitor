using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using CodexUsageMonitor.Models;
using CodexUsageMonitor.Services;

namespace CodexUsageMonitor.UI;

internal static class CompactBarRenderer
{
    private const int GridCellWidth = 116;
    private const int GridRowHeight = 22;
    private const int ProviderIconSlotWidth = 20;
    private const int ProviderColumnGap = 6;
    private const int ResetLabelColumnWidth = 22;
    private const int ResetPanelWidthWithLabel = 65;
    private const int ResetPanelWidthWithoutLabel = 43;
    private static readonly string[] LinearPanelTitles = ["5H", "WK", "00m", "00h", "00d"];

    internal enum Element { Panel, Label, Bar, Percent, ResetTime, ActivityDot }
    internal enum ProviderKind { ChatGpt, Gemini, Claude }
    internal sealed record HitRegion(PanelId Panel, Element Element, Rectangle Bounds);
    internal sealed record PanelLayout(PanelId Panel, Rectangle Bounds, Rectangle Content, Rectangle Reset);
    internal sealed record ProviderColumnBounds(ProviderKind Provider, Rectangle Bounds);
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

    internal static List<ProviderColumnBounds> GetProviderColumns(AppSettings settings, float scale, int taskbarHeight)
    {
        var (panels, badges) = ComputeLayout(settings, scale, taskbarHeight);
        var byProvider = new Dictionary<ProviderKind, Rectangle>();

        void Merge(ProviderKind kind, Rectangle rect)
        {
            if (byProvider.TryGetValue(kind, out Rectangle existing))
                byProvider[kind] = Rectangle.Union(existing, rect);
            else
                byProvider[kind] = rect;
        }

        foreach (PanelLayout panel in panels)
        {
            ProviderKind? kind = panel.Panel switch
            {
                PanelId.FiveHour or PanelId.Weekly or PanelId.FiveHourReset or PanelId.WeeklyReset or PanelId.CodexActivity => ProviderKind.ChatGpt,
                PanelId.GeminiFiveHour or PanelId.GeminiWeekly => ProviderKind.Gemini,
                PanelId.ClaudeFiveHour or PanelId.ClaudeWeekly => ProviderKind.Claude,
                _ => null
            };
            if (kind is not null)
                Merge(kind.Value, panel.Bounds);
        }

        foreach (BrandBadge badge in badges)
        {
            ProviderKind kind = badge.Brand switch
            {
                ProviderBrand.Gemini => ProviderKind.Gemini,
                ProviderBrand.Claude => ProviderKind.Claude,
                _ => ProviderKind.ChatGpt
            };
            Merge(kind, badge.Bounds);
        }

        // Keep ChatGPT activity dot separate so hovering Claude isn't overlapped by ChatGPT union!
        // Recompute cleanly excluding CodexActivity from ChatGPT's bounding box, and return CodexActivity as ChatGpt separately.
        var result = new List<ProviderColumnBounds>(4);
        byProvider.Clear();
        PanelLayout? activityPanel = null;
        foreach (PanelLayout panel in panels)
        {
            if (panel.Panel == PanelId.CodexActivity)
            {
                activityPanel = panel;
                continue;
            }
            ProviderKind? kind = panel.Panel switch
            {
                PanelId.FiveHour or PanelId.Weekly or PanelId.FiveHourReset or PanelId.WeeklyReset => ProviderKind.ChatGpt,
                PanelId.GeminiFiveHour or PanelId.GeminiWeekly => ProviderKind.Gemini,
                PanelId.ClaudeFiveHour or PanelId.ClaudeWeekly => ProviderKind.Claude,
                _ => null
            };
            if (kind is not null)
                Merge(kind.Value, panel.Bounds);
        }
        foreach (BrandBadge badge in badges)
        {
            ProviderKind kind = badge.Brand switch
            {
                ProviderBrand.Gemini => ProviderKind.Gemini,
                ProviderBrand.Claude => ProviderKind.Claude,
                _ => ProviderKind.ChatGpt
            };
            Merge(kind, badge.Bounds);
        }
        foreach (var (provider, bounds) in byProvider)
            result.Add(new ProviderColumnBounds(provider, bounds));
        if (activityPanel is not null)
            result.Add(new ProviderColumnBounds(ProviderKind.ChatGpt, activityPanel.Bounds));
        return result;
    }

    internal static void DrawProviderIcon(Graphics graphics, ProviderKind provider, Rectangle bounds, bool lightTheme, float scale)
    {
        ProviderBrand brand = provider switch
        {
            ProviderKind.Gemini => ProviderBrand.Gemini,
            ProviderKind.Claude => ProviderBrand.Claude,
            _ => ProviderBrand.ChatGpt
        };
        DrawProviderBrandIcon(graphics, brand, bounds, lightTheme, scale);
    }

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
        return metricWidth;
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
        DateTimeOffset now = DateTimeOffset.Now;
        string LabelFor(string fallback, QuotaWindow? window, bool isWeekly, PanelId panelId)
        {
            if (!settings.ShouldShowResetTime(panelId) || window?.ResetsAt is null)
                return fallback;
            return FormatResetTime(window.ResetsAt, isWeekly, now);
        }

        return
        [
            new MetricVisual(0, LabelFor("5H", snapshot?.FiveHour, false, PanelId.FiveHour), PercentOf(snapshot?.FiveHour), settings.FiveHour, ProviderBrand.ChatGpt,
                snapshot?.FiveHour?.ResetsAt, false, settings.ShouldShowResetTime(PanelId.FiveHour)),
            new MetricVisual(1, LabelFor("WK", snapshot?.Weekly, true, PanelId.Weekly), PercentOf(snapshot?.Weekly), settings.Weekly, ProviderBrand.ChatGpt,
                snapshot?.Weekly?.ResetsAt, true, settings.ShouldShowResetTime(PanelId.Weekly)),
            new MetricVisual(2, LabelFor("5H", agy?.GeminiFiveHour, false, PanelId.GeminiFiveHour), PercentOf(agy?.GeminiFiveHour), settings.GeminiFiveHour, ProviderBrand.Gemini,
                agy?.GeminiFiveHour?.ResetsAt, false, settings.ShouldShowResetTime(PanelId.GeminiFiveHour)),
            new MetricVisual(3, LabelFor("WK", agy?.GeminiWeekly, true, PanelId.GeminiWeekly), PercentOf(agy?.GeminiWeekly), settings.GeminiWeekly, ProviderBrand.Gemini,
                agy?.GeminiWeekly?.ResetsAt, true, settings.ShouldShowResetTime(PanelId.GeminiWeekly)),
            new MetricVisual(4, LabelFor("5H", agy?.ClaudeFiveHour, false, PanelId.ClaudeFiveHour), PercentOf(agy?.ClaudeFiveHour), settings.ClaudeFiveHour, ProviderBrand.Claude,
                agy?.ClaudeFiveHour?.ResetsAt, false, settings.ShouldShowResetTime(PanelId.ClaudeFiveHour)),
            new MetricVisual(5, LabelFor("WK", agy?.ClaudeWeekly, true, PanelId.ClaudeWeekly), PercentOf(agy?.ClaudeWeekly), settings.ClaudeWeekly, ProviderBrand.Claude,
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
        int valueWidth = MeasureThemeTextWidth(graphics, percentText, font) + S(4, scale);
        var valueBounds = new Rectangle(bounds.Right - valueWidth, bounds.Y,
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
                Math.Max(S(8, scale), bounds.Right - contentX - valueWidth - S(3, scale)), S(6, scale));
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

    private const string OpenAiSvgPath =
        "M22.282 9.821a6 6 0 0 0-.516-4.91a6.05 6.05 0 0 0-6.51-2.9A6.065 6.065 0 0 0 4.981 4.18a6 6 0 0 0-3.998 2.9a6.05 6.05 0 0 0 .743 7.097a5.98 5.98 0 0 0 .51 4.911a6.05 6.05 0 0 0 6.515 2.9A6 6 0 0 0 13.26 24a6.06 6.06 0 0 0 5.772-4.206a6 6 0 0 0 3.997-2.9a6.06 6.06 0 0 0-.747-7.073M13.26 22.43a4.48 4.48 0 0 1-2.876-1.04l.141-.081l4.779-2.758a.8.8 0 0 0 .392-.681v-6.737l2.02 1.168a.07.07 0 0 1 .038.052v5.583a4.504 4.504 0 0 1-4.494 4.494M3.6 18.304a4.47 4.47 0 0 1-.535-3.014l.142.085l4.783 2.759a.77.77 0 0 0 .78 0l5.843-3.369v2.332a.08.08 0 0 1-.033.062L9.74 19.95a4.5 4.5 0 0 1-6.14-1.646M2.34 7.896a4.5 4.5 0 0 1 2.366-1.973V11.6a.77.77 0 0 0 .388.677l5.815 3.354l-2.02 1.168a.08.08 0 0 1-.071 0l-4.83-2.786A4.504 4.504 0 0 1 2.34 7.872zm16.597 3.855l-5.833-3.387L15.119 7.2a.08.08 0 0 1 .071 0l4.83 2.791a4.494 4.494 0 0 1-.676 8.105v-5.678a.79.79 0 0 0-.407-.667m2.01-3.023l-.141-.085l-4.774-2.782a.78.78 0 0 0-.785 0L9.409 9.23V6.897a.07.07 0 0 1 .028-.061l4.83-2.787a4.5 4.5 0 0 1 6.68 4.66zm-12.64 4.135l-2.02-1.164a.08.08 0 0 1-.038-.057V6.075a4.5 4.5 0 0 1 7.375-3.453l-.142.08L8.704 5.46a.8.8 0 0 0-.393.681zm1.097-2.365l2.602-1.5l2.607 1.5v2.999l-2.597 1.5l-2.607-1.5Z";

    private static GraphicsPath? _cachedOpenAiPath;

    private static void DrawChatGptIcon(Graphics graphics, Rectangle bounds, bool lightTheme)
    {
        // Official monochrome OpenAI blossom (white on dark, near-black on light)
        Color fillColor = lightTheme
            ? Color.FromArgb(255, 24, 24, 27)
            : Color.FromArgb(255, 245, 245, 245);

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

    private static GraphicsPath ParseSvgPath(string d)
    {
        var path = new GraphicsPath(FillMode.Alternate);
        int i = 0;
        int len = d.Length;
        char cmd = '\0';
        double cx = 0, cy = 0, sx = 0, sy = 0;

        void SkipSep()
        {
            while (i < len && (char.IsWhiteSpace(d[i]) || d[i] == ','))
                i++;
        }

        bool HasNumber()
        {
            SkipSep();
            if (i >= len) return false;
            char c = d[i];
            return char.IsDigit(c) || c == '+' || c == '-' || c == '.';
        }

        double ReadNumber()
        {
            SkipSep();
            int start = i;
            if (i < len && (d[i] == '+' || d[i] == '-')) i++;
            while (i < len && char.IsDigit(d[i])) i++;
            if (i < len && d[i] == '.')
            {
                i++;
                while (i < len && char.IsDigit(d[i])) i++;
            }
            if (i < len && (d[i] == 'e' || d[i] == 'E'))
            {
                i++;
                if (i < len && (d[i] == '+' || d[i] == '-')) i++;
                while (i < len && char.IsDigit(d[i])) i++;
            }
            return double.Parse(d[start..i], CultureInfo.InvariantCulture);
        }

        int ReadFlag()
        {
            SkipSep();
            return d[i++] == '1' ? 1 : 0;
        }

        while (true)
        {
            SkipSep();
            if (i >= len) break;
            if (char.IsLetter(d[i]))
                cmd = d[i++];

            switch (cmd)
            {
                case 'M':
                case 'm':
                {
                    bool first = true;
                    while (HasNumber())
                    {
                        double x = ReadNumber(), y = ReadNumber();
                        if (cmd == 'm') { x += cx; y += cy; }
                        if (first)
                        {
                            path.StartFigure();
                            sx = cx = x; sy = cy = y;
                            first = false;
                        }
                        else
                        {
                            path.AddLine((float)cx, (float)cy, (float)x, (float)y);
                            cx = x; cy = y;
                        }
                    }
                    break;
                }
                case 'L':
                case 'l':
                    while (HasNumber())
                    {
                        double x = ReadNumber(), y = ReadNumber();
                        if (cmd == 'l') { x += cx; y += cy; }
                        path.AddLine((float)cx, (float)cy, (float)x, (float)y);
                        cx = x; cy = y;
                    }
                    break;
                case 'H':
                case 'h':
                    while (HasNumber())
                    {
                        double x = ReadNumber();
                        if (cmd == 'h') x += cx;
                        path.AddLine((float)cx, (float)cy, (float)x, (float)cy);
                        cx = x;
                    }
                    break;
                case 'V':
                case 'v':
                    while (HasNumber())
                    {
                        double y = ReadNumber();
                        if (cmd == 'v') y += cy;
                        path.AddLine((float)cx, (float)cy, (float)cx, (float)y);
                        cy = y;
                    }
                    break;
                case 'A':
                case 'a':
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
                case 'Z':
                case 'z':
                    path.CloseFigure();
                    cx = sx; cy = sy;
                    break;
            }
        }
        return path;
    }

    private static void AddSvgArc(
        GraphicsPath path,
        double x1, double y1,
        double rx, double ry,
        double angleDeg,
        bool largeArc,
        bool sweep,
        double x2, double y2)
    {
        if (Math.Abs(x1 - x2) < 1e-6 && Math.Abs(y1 - y2) < 1e-6)
            return;
        rx = Math.Abs(rx);
        ry = Math.Abs(ry);
        if (rx < 1e-6 || ry < 1e-6)
        {
            path.AddLine((float)x1, (float)y1, (float)x2, (float)y2);
            return;
        }

        double phi = angleDeg * Math.PI / 180d;
        double cosPhi = Math.Cos(phi), sinPhi = Math.Sin(phi);
        double dx2 = (x1 - x2) / 2d, dy2 = (y1 - y2) / 2d;
        double x1p = cosPhi * dx2 + sinPhi * dy2;
        double y1p = -sinPhi * dx2 + cosPhi * dy2;

        double lambda = (x1p * x1p) / (rx * rx) + (y1p * y1p) / (ry * ry);
        if (lambda > 1d)
        {
            double s = Math.Sqrt(lambda);
            rx *= s;
            ry *= s;
        }

        double rx2 = rx * rx, ry2 = ry * ry;
        double x1p2 = x1p * x1p, y1p2 = y1p * y1p;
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
            double val = Math.Clamp(dot / Math.Max(1e-12, mag), -1d, 1d);
            double ang = Math.Acos(val);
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

            double p1x = rx * cos1, p1y = ry * sin1;
            double p2x = rx * cos2, p2y = ry * sin2;
            double d1x = -rx * sin1, d1y = ry * cos1;
            double d2x = -rx * sin2, d2y = ry * cos2;

            double q1x = p1x + t * d1x, q1y = p1y + t * d1y;
            double q2x = p2x - t * d2x, q2y = p2y - t * d2y;

            PointF Map(double px, double py) => new(
                (float)(cosPhi * px - sinPhi * py + cx),
                (float)(sinPhi * px + cosPhi * py + cy));

            path.AddBezier(Map(p1x, p1y), Map(q1x, q1y), Map(q2x, q2y), Map(p2x, p2y));
            startAngle = endAngle;
        }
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
