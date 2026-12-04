using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.Runtime.InteropServices;
using CodexUsageMonitor.Models;
using CodexUsageMonitor.Services;

namespace CodexUsageMonitor.UI;

internal sealed class ProviderHoverPopup : Form
{
    private Bitmap? _bitmap;
    private uint _bitmapDpi;

    public ProviderHoverPopup()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            const int wsExLayered = 0x00080000;
            const int wsExToolWindow = 0x00000080;
            const int wsExNoActivate = 0x08000000;
            const int wsExTransparent = 0x00000020;
            CreateParams parameters = base.CreateParams;
            parameters.ExStyle |= wsExLayered | wsExToolWindow | wsExNoActivate | wsExTransparent;
            return parameters;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _bitmap?.Dispose();
            _bitmap = null;
        }
        base.Dispose(disposing);
    }

    public void ShowForProvider(
        CompactBarRenderer.ProviderKind provider,
        Rectangle targetScreenRect,
        Rectangle screenBounds,
        AppSettings settings,
        UsageSnapshot snapshot,
        CodexActivityState activityState,
        float dpiScale,
        uint dpi)
    {
        using Bitmap rendered = RenderCard(provider, settings, snapshot, activityState, dpiScale, dpi);
        Size size = rendered.Size;

        int desiredX = targetScreenRect.Left + (targetScreenRect.Width - size.Width) / 2;
        int minX = screenBounds.Left + S(4, dpiScale);
        int maxX = Math.Max(minX, screenBounds.Right - size.Width - S(4, dpiScale));
        int x = Math.Clamp(desiredX, minX, maxX);

        int gap = S(6, dpiScale);
        int aboveY = targetScreenRect.Top - size.Height - gap;
        int y = aboveY >= screenBounds.Top + S(4, dpiScale)
            ? aboveY
            : targetScreenRect.Bottom + gap;

        if (!Visible)
            Show();

        PresentBitmap(rendered, new Point(x, y), dpi);
    }

    public void Dismiss()
    {
        if (Visible)
            Hide();
    }

    internal static Bitmap RenderCard(
        CompactBarRenderer.ProviderKind provider,
        AppSettings settings,
        UsageSnapshot snapshot,
        CodexActivityState activityState,
        float scale,
        uint dpi)
    {
        bool light = CompactBarTheme.IsLight(settings.ThemeVariant);
        Color bgColor = light
            ? Color.FromArgb(245, 250, 251, 253)
            : Color.FromArgb(242, 24, 27, 32);
        Color borderColor = light
            ? Color.FromArgb(42, 15, 23, 42)
            : Color.FromArgb(46, 255, 255, 255);
        Color primaryText = light
            ? Color.FromArgb(255, 18, 22, 28)
            : Color.FromArgb(255, 243, 245, 248);
        Color secondaryText = light
            ? Color.FromArgb(175, 45, 55, 72)
            : Color.FromArgb(175, 200, 208, 220);
        Color dividerColor = light
            ? Color.FromArgb(26, 15, 23, 42)
            : Color.FromArgb(26, 255, 255, 255);

        (string providerName, string? badgeText, Color badgeDotColor,
         QuotaWindow? fiveHour, MetricSettings fiveHourSettings,
         QuotaWindow? weekly, MetricSettings weeklySettings) = ResolveProviderData(provider, settings, snapshot, activityState);

        string fiveHourPct = FormatPercent(fiveHour, settings.PercentageMode);
        string weeklyPct = FormatPercent(weekly, settings.PercentageMode);
        string fiveHourReset = FormatDetailedReset(fiveHour, settings.Language);
        string weeklyReset = FormatDetailedReset(weekly, settings.Language);

        using var headerFont = new Font("Segoe UI", 9.5f, FontStyle.Bold, GraphicsUnit.Point);
        using var badgeFont = new Font("Segoe UI", 8.25f, FontStyle.Regular, GraphicsUnit.Point);
        using var rowLabelFont = new Font("Segoe UI", 8.75f, FontStyle.Bold, GraphicsUnit.Point);
        using var rowPctFont = new Font("Segoe UI", 9f, FontStyle.Bold, GraphicsUnit.Point);
        using var rowResetFont = new Font("Segoe UI", 8.5f, FontStyle.Regular, GraphicsUnit.Point);

        int padX = S(12, scale);
        int padY = S(9, scale);
        int iconSize = S(15, scale);
        int dotSize = S(6, scale);
        int headerHeight = S(20, scale);
        int dividerMargin = S(6, scale);
        int rowHeight = S(20, scale);
        int rowGap = S(2, scale);

        int width;
        int labelColW, pctColW, resetColW;
        using (var measureBmp = new Bitmap(1, 1))
        {
            measureBmp.SetResolution(dpi, dpi);
            using var mg = Graphics.FromImage(measureBmp);
            mg.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

            int headerLeftW = iconSize + S(6, scale) + Measure(mg, providerName, headerFont);
            int headerRightW = string.IsNullOrEmpty(badgeText)
                ? 0
                : S(14, scale) + (badgeDotColor != Color.Empty ? dotSize + S(5, scale) : 0) + Measure(mg, badgeText, badgeFont);
            int headerW = headerLeftW + headerRightW;

            labelColW = Math.Max(Measure(mg, "5H", rowLabelFont), Measure(mg, "WK", rowLabelFont));
            pctColW = Math.Max(Measure(mg, "100%", rowPctFont),
                Math.Max(Measure(mg, fiveHourPct, rowPctFont), Measure(mg, weeklyPct, rowPctFont)));
            resetColW = Math.Max(Measure(mg, fiveHourReset, rowResetFont), Measure(mg, weeklyReset, rowResetFont));

            int rowW = dotSize + S(6, scale) + labelColW + S(8, scale) + pctColW + S(14, scale) + resetColW;
            width = Math.Max(S(200, scale), Math.Max(headerW, rowW) + padX * 2);
        }

        int height = padY + headerHeight + dividerMargin + 1 + dividerMargin + rowHeight * 2 + rowGap + padY;

        var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        bitmap.SetResolution(dpi, dpi);

        using Graphics g = Graphics.FromImage(bitmap);
        g.Clear(Color.Transparent);
        g.SmoothingMode = SmoothingMode.HighQuality;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.TextContrast = 0;

        var cardRect = new Rectangle(0, 0, width - 1, height - 1);
        using (GraphicsPath cardPath = Rounded(cardRect, S(9, scale)))
        {
            using var bgBrush = new SolidBrush(bgColor);
            g.FillPath(bgBrush, cardPath);
            using var borderPen = new Pen(borderColor, Math.Max(1f, scale));
            g.DrawPath(borderPen, cardPath);
        }

        // Header
        int y = padY;
        var iconRect = new Rectangle(padX, y + (headerHeight - iconSize) / 2, iconSize, iconSize);
        CompactBarRenderer.DrawProviderIcon(g, provider, iconRect, light, scale);

        var nameRect = new Rectangle(iconRect.Right + S(6, scale), y, width - iconRect.Right - padX, headerHeight);
        DrawText(g, providerName, headerFont, nameRect, primaryText, StringAlignment.Near);

        if (!string.IsNullOrEmpty(badgeText))
        {
            int badgeTextW = Measure(g, badgeText, badgeFont);
            int badgeX = width - padX - badgeTextW;
            var badgeRect = new Rectangle(badgeX, y, badgeTextW + S(2, scale), headerHeight);
            DrawText(g, badgeText, badgeFont, badgeRect, secondaryText, StringAlignment.Far);

            if (badgeDotColor != Color.Empty)
            {
                var dotRect = new Rectangle(badgeX - dotSize - S(5, scale), y + (headerHeight - dotSize) / 2, dotSize, dotSize);
                using var dotBrush = new SolidBrush(badgeDotColor);
                g.FillEllipse(dotBrush, dotRect);
            }
        }

        // Divider
        y += headerHeight + dividerMargin;
        using (var sepPen = new Pen(dividerColor, Math.Max(1f, scale)))
            g.DrawLine(sepPen, padX, y, width - padX, y);
        y += 1 + dividerMargin;

        // Rows
        void DrawMetricRow(int rowY, string label, string pct, string reset, MetricSettings metricSettings, Color fallbackDot)
        {
            Color dotColor = HexColor.ParseOrDefault(metricSettings.FillColor, fallbackDot);
            var dotRect = new Rectangle(padX, rowY + (rowHeight - dotSize) / 2, dotSize, dotSize);
            using (var dotBrush = new SolidBrush(Color.FromArgb(255, dotColor.R, dotColor.G, dotColor.B)))
                g.FillEllipse(dotBrush, dotRect);

            int labelX = dotRect.Right + S(6, scale);
            DrawText(g, label, rowLabelFont, new Rectangle(labelX, rowY, labelColW + S(2, scale), rowHeight), secondaryText, StringAlignment.Near);

            int pctX = labelX + labelColW + S(8, scale);
            DrawText(g, pct, rowPctFont, new Rectangle(pctX, rowY, pctColW + S(2, scale), rowHeight), primaryText, StringAlignment.Far);

            int resetX = pctX + pctColW + S(12, scale);
            int resetW = Math.Max(1, width - padX - resetX);
            DrawText(g, reset, rowResetFont, new Rectangle(resetX, rowY, resetW, rowHeight), secondaryText, StringAlignment.Far);
        }

        DrawMetricRow(y, "5H", fiveHourPct, fiveHourReset, fiveHourSettings, Color.FromArgb(98, 214, 167));
        DrawMetricRow(y + rowHeight + rowGap, "WK", weeklyPct, weeklyReset, weeklySettings, Color.FromArgb(119, 168, 255));

        return bitmap;
    }

    private static (
        string Name,
        string? BadgeText,
        Color BadgeDot,
        QuotaWindow? FiveHour,
        MetricSettings FiveHourSettings,
        QuotaWindow? Weekly,
        MetricSettings WeeklySettings)
        ResolveProviderData(
            CompactBarRenderer.ProviderKind provider,
            AppSettings settings,
            UsageSnapshot snapshot,
            CodexActivityState activityState)
    {
        AntigravityUsageSnapshot? agy = snapshot.Antigravity;
        switch (provider)
        {
            case CompactBarRenderer.ProviderKind.Gemini:
                return ("Gemini", "Antigravity", Color.Empty,
                    agy?.GeminiFiveHour, settings.GeminiFiveHour,
                    agy?.GeminiWeekly, settings.GeminiWeekly);
            case CompactBarRenderer.ProviderKind.Claude:
                return ("Claude", "Antigravity", Color.Empty,
                    agy?.ClaudeFiveHour, settings.ClaudeFiveHour,
                    agy?.ClaudeWeekly, settings.ClaudeWeekly);
            default:
                string stateKey = activityState switch
                {
                    CodexActivityState.Working => "ActivityWorking",
                    CodexActivityState.Completed => "ActivityCompleted",
                    CodexActivityState.Interrupted => "ActivityInterrupted",
                    _ => "ActivityUnknown"
                };
                Color dot = CompactBarRenderer.ActivityColor(settings, activityState, activityPulseBright: true);
                return ("ChatGPT", Localization.Text(settings.Language, stateKey), dot,
                    snapshot.FiveHour, settings.FiveHour,
                    snapshot.Weekly, settings.Weekly);
        }
    }

    private static string FormatPercent(QuotaWindow? window, PercentageMode mode)
    {
        if (window is null) return "--%";
        double pct = mode == PercentageMode.Remaining ? window.RemainingPercent : window.UsedPercent;
        return $"{Math.Round(pct):0}%";
    }

    private static string FormatDetailedReset(QuotaWindow? window, AppLanguage language)
    {
        if (window is null)
            return Localization.Text(language, "Unavailable");
        if (window.ResetsAt is null)
        {
            return window.RemainingPercent >= 99.5
                ? language switch
                {
                    AppLanguage.ChineseSimplified => "满额未计时",
                    AppLanguage.ChineseTraditional => "滿額未計時",
                    AppLanguage.Japanese => "未使用 (100%)",
                    AppLanguage.Korean => "미사용 (100%)",
                    _ => "Full · ready"
                }
                : Localization.Text(language, "ResetUnknown");
        }
        return Localization.Format(
            language,
            "ResetAt",
            window.ResetsAt.Value.ToLocalTime().ToString("MM-dd HH:mm", CultureInfo.InvariantCulture));
    }

    private void PresentBitmap(Bitmap source, Point location, uint dpi)
    {
        if (_bitmap is null || _bitmap.Size != source.Size || _bitmapDpi != dpi)
        {
            _bitmap?.Dispose();
            _bitmap = new Bitmap(source.Width, source.Height, PixelFormat.Format32bppArgb);
            _bitmap.SetResolution(dpi, dpi);
            _bitmapDpi = dpi;
        }

        using (Graphics g = Graphics.FromImage(_bitmap))
        {
            g.Clear(Color.Transparent);
            g.DrawImageUnscaled(source, 0, 0);
        }

        IntPtr screenDc = GetDC(IntPtr.Zero);
        IntPtr memoryDc = CreateCompatibleDC(screenDc);
        IntPtr bitmapHandle = _bitmap.GetHbitmap(Color.FromArgb(0));
        IntPtr oldBitmap = SelectObject(memoryDc, bitmapHandle);
        try
        {
            var dest = new NativePoint(location.X, location.Y);
            var src = new NativePoint(0, 0);
            var sz = new NativeSize(_bitmap.Width, _bitmap.Height);
            var blend = new BlendFunction
            {
                BlendOp = 0,
                SourceConstantAlpha = 255,
                AlphaFormat = 1
            };
            UpdateLayeredWindow(Handle, screenDc, ref dest, ref sz, memoryDc, ref src, 0, ref blend, 2);
            SetWindowPos(Handle, new IntPtr(-1), location.X, location.Y, _bitmap.Width, _bitmap.Height, 0x0010 | 0x0040);
        }
        finally
        {
            SelectObject(memoryDc, oldBitmap);
            DeleteObject(bitmapHandle);
            DeleteDC(memoryDc);
            ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    private static int Measure(Graphics g, string text, Font font)
    {
        using var format = (StringFormat)StringFormat.GenericTypographic.Clone();
        format.FormatFlags |= StringFormatFlags.NoWrap;
        return Math.Max(1, (int)Math.Ceiling(g.MeasureString(text, font, PointF.Empty, format).Width));
    }

    private static void DrawText(Graphics g, string text, Font font, Rectangle bounds, Color color, StringAlignment align)
    {
        using var brush = new SolidBrush(color);
        using var format = (StringFormat)StringFormat.GenericTypographic.Clone();
        format.Alignment = align;
        format.LineAlignment = StringAlignment.Center;
        format.FormatFlags |= StringFormatFlags.NoWrap;
        g.DrawString(text, font, brush, bounds, format);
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

    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr window, IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr value);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr value);
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UpdateLayeredWindow(IntPtr window, IntPtr destDc, ref NativePoint dest, ref NativeSize size,
        IntPtr srcDc, ref NativePoint src, int colorKey, ref BlendFunction blend, uint flags);
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int w, int h, uint flags);

    [StructLayout(LayoutKind.Sequential)] private struct NativePoint(int x, int y) { public int X = x; public int Y = y; }
    [StructLayout(LayoutKind.Sequential)] private struct NativeSize(int w, int h) { public int Width = w; public int Height = h; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct BlendFunction { public byte BlendOp; public byte BlendFlags; public byte SourceConstantAlpha; public byte AlphaFormat; }
}
