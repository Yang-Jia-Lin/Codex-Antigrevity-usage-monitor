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
        SystemUsageSnapshot systemUsage,
        CodexActivityState activityState,
        float dpiScale,
        uint dpi)
    {
        using Bitmap rendered = RenderCard(provider, settings, snapshot, systemUsage, activityState, dpiScale, dpi);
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
        SystemUsageSnapshot systemUsage,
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

        CardModel model = BuildCardModel(provider, settings, snapshot, systemUsage, activityState);
        bool zh = settings.Language is AppLanguage.ChineseSimplified or AppLanguage.ChineseTraditional;
        string fontFamily = zh ? "Microsoft YaHei UI" : "Segoe UI";

        using var headerFont = new Font(fontFamily, 9.5f, FontStyle.Bold, GraphicsUnit.Point);
        using var subtitleFont = new Font(fontFamily, 7.8f, FontStyle.Regular, GraphicsUnit.Point);
        using var badgeFont = new Font(fontFamily, 8.25f, FontStyle.Regular, GraphicsUnit.Point);
        using var rowLabelFont = new Font("Segoe UI", 8.75f, FontStyle.Bold, GraphicsUnit.Point);
        using var rowPctFont = new Font("Segoe UI", 9f, FontStyle.Bold, GraphicsUnit.Point);
        using var rowRightFont = new Font(fontFamily, 8.25f, FontStyle.Regular, GraphicsUnit.Point);

        int padX = S(12, scale);
        int padY = S(9, scale);
        int iconSize = S(15, scale);
        int dotSize = S(6, scale);
        int headerHeight = S(20, scale);
        int subtitleHeight = string.IsNullOrEmpty(model.Subtitle) ? 0 : S(15, scale);
        int dividerMargin = S(6, scale);
        int rowHeight = S(20, scale);
        int rowGap = S(2, scale);

        int width, labelColW, pctColW;
        using (var measureBmp = new Bitmap(1, 1))
        {
            measureBmp.SetResolution(dpi, dpi);
            using var mg = Graphics.FromImage(measureBmp);
            mg.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

            int headerLeftW = iconSize + S(6, scale) + Measure(mg, model.Title, headerFont);
            int headerRightW = string.IsNullOrEmpty(model.BadgeText)
                ? 0
                : S(14, scale) + (model.BadgeDot != Color.Empty ? dotSize + S(5, scale) : 0) + Measure(mg, model.BadgeText, badgeFont);
            int headerW = headerLeftW + headerRightW;
            int subW = string.IsNullOrEmpty(model.Subtitle) ? 0 : Measure(mg, model.Subtitle, subtitleFont);

            labelColW = Math.Max(Measure(mg, model.Row1Label, rowLabelFont), Measure(mg, model.Row2Label, rowLabelFont));
            pctColW = Math.Max(Measure(mg, "100%", rowPctFont),
                Math.Max(Measure(mg, model.Row1Value, rowPctFont), Measure(mg, model.Row2Value, rowPctFont)));
            int rightColW = Math.Max(Measure(mg, model.Row1Detail, rowRightFont), Measure(mg, model.Row2Detail, rowRightFont));

            int rowW = dotSize + S(6, scale) + labelColW + S(8, scale) + pctColW + S(14, scale) + rightColW;
            width = Math.Max(S(210, scale), Math.Max(Math.Max(headerW, subW), rowW) + padX * 2);
        }

        int height = padY + headerHeight + subtitleHeight + dividerMargin + 1 + dividerMargin + rowHeight * 2 + rowGap + padY;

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

        int y = padY;
        var iconRect = new Rectangle(padX, y + (headerHeight - iconSize) / 2, iconSize, iconSize);
        bool showBadge = provider is CompactBarRenderer.ProviderKind.ChatGpt or CompactBarRenderer.ProviderKind.ChatGpt2
            ? settings.HasTwoCodexAccountsEnabled()
            : settings.HasTwoAntigravityAccountsEnabled();
        CompactBarRenderer.DrawProviderIcon(g, provider, iconRect, light, scale, showSlotBadge: showBadge);

        var nameRect = new Rectangle(iconRect.Right + S(6, scale), y, width - iconRect.Right - padX, headerHeight);
        DrawText(g, model.Title, headerFont, nameRect, primaryText, StringAlignment.Near);

        if (!string.IsNullOrEmpty(model.BadgeText))
        {
            int badgeTextW = Measure(g, model.BadgeText, badgeFont);
            int badgeX = width - padX - badgeTextW;
            var badgeRect = new Rectangle(badgeX, y, badgeTextW + S(2, scale), headerHeight);
            DrawText(g, model.BadgeText, badgeFont, badgeRect, secondaryText, StringAlignment.Far);

            if (model.BadgeDot != Color.Empty)
            {
                var dotRect = new Rectangle(badgeX - dotSize - S(5, scale), y + (headerHeight - dotSize) / 2, dotSize, dotSize);
                using var dotBrush = new SolidBrush(model.BadgeDot);
                g.FillEllipse(dotBrush, dotRect);
            }
        }

        y += headerHeight;
        if (!string.IsNullOrEmpty(model.Subtitle))
        {
            DrawText(g, model.Subtitle, subtitleFont, new Rectangle(padX, y, width - padX * 2, subtitleHeight),
                Color.FromArgb(145, secondaryText.R, secondaryText.G, secondaryText.B), StringAlignment.Near);
            y += subtitleHeight;
        }

        y += dividerMargin;
        using (var sepPen = new Pen(dividerColor, Math.Max(1f, scale)))
            g.DrawLine(sepPen, padX, y, width - padX, y);
        y += 1 + dividerMargin;

        void DrawMetricRow(int rowY, string label, string val, string detail, Color dotColor)
        {
            var dotRect = new Rectangle(padX, rowY + (rowHeight - dotSize) / 2, dotSize, dotSize);
            using (var dotBrush = new SolidBrush(Color.FromArgb(255, dotColor.R, dotColor.G, dotColor.B)))
                g.FillEllipse(dotBrush, dotRect);

            int labelX = dotRect.Right + S(6, scale);
            DrawText(g, label, rowLabelFont, new Rectangle(labelX, rowY, labelColW + S(2, scale), rowHeight), secondaryText, StringAlignment.Near);

            int pctX = labelX + labelColW + S(8, scale);
            DrawText(g, val, rowPctFont, new Rectangle(pctX, rowY, pctColW + S(2, scale), rowHeight), primaryText, StringAlignment.Far);

            int resetX = pctX + pctColW + S(12, scale);
            int resetW = Math.Max(1, width - padX - resetX);
            DrawText(g, detail, rowRightFont, new Rectangle(resetX, rowY, resetW, rowHeight), secondaryText, StringAlignment.Far);
        }

        DrawMetricRow(y, model.Row1Label, model.Row1Value, model.Row1Detail, model.Row1Dot);
        DrawMetricRow(y + rowHeight + rowGap, model.Row2Label, model.Row2Value, model.Row2Detail, model.Row2Dot);

        return bitmap;
    }

    private sealed record CardModel(
        string Title, string? Subtitle, string? BadgeText, Color BadgeDot,
        string Row1Label, string Row1Value, string Row1Detail, Color Row1Dot,
        string Row2Label, string Row2Value, string Row2Detail, Color Row2Dot);

    private static CardModel BuildCardModel(
        CompactBarRenderer.ProviderKind provider,
        AppSettings settings,
        UsageSnapshot snapshot,
        SystemUsageSnapshot systemUsage,
        CodexActivityState activityState)
    {
        bool zh = settings.Language is AppLanguage.ChineseSimplified or AppLanguage.ChineseTraditional;
        Color Dot(MetricSettings ms, Color fb) => HexColor.ParseOrDefault(ms.FillColor, fb);
        DateTimeOffset now = DateTimeOffset.Now;

        CardModel BuildAgyCard(string family, int slot, AntigravityAccountConfig acct, AntigravityUsageSnapshot? rawSnap,
            QuotaWindow? w5h, QuotaWindow? wWk, MetricSettings m5h, Color fb5h, MetricSettings mWk, Color fbWk)
        {
            bool dual = settings.HasTwoAntigravityAccountsEnabled();
            string title = dual ? $"{family} · {acct.DisplayName(slot)}" : family;
            string? email = !string.IsNullOrWhiteSpace(rawSnap?.AccountEmail)
                ? rawSnap!.AccountEmail
                : !string.IsNullOrWhiteSpace(acct.Email) ? acct.Email.Trim() : null;
            string? subtitle = dual || !string.IsNullOrWhiteSpace(email) ? email : null;

            bool isCached = rawSnap is null or { IsCached: true };
            string badgeText;
            Color badgeDot;
            if (!isCached && rawSnap is { HasAnyQuota: true })
            {
                badgeText = zh ? "实时" : "Live";
                badgeDot = Color.FromArgb(74, 222, 128);
            }
            else if (rawSnap is { HasAnyQuota: true })
            {
                string age = FormatAge(rawSnap.UpdatedAt, now, zh);
                badgeText = zh ? $"缓存 · {age}" : $"Cached · {age}";
                badgeDot = Color.FromArgb(148, 163, 184);
            }
            else
            {
                badgeText = zh ? "待切换获取" : "Switch to fetch";
                badgeDot = Color.FromArgb(148, 163, 184);
            }

            string FormatAgyReset(QuotaWindow? rawWindow)
            {
                if (rawWindow is null) return isCached && rawSnap is not { HasAnyQuota: true }
                    ? (zh ? "切换至此号后自动同步" : "Switch to sync")
                    : Localization.Text(settings.Language, "Unavailable");
                if (isCached && (rawWindow.IsProjectedReset || rawWindow.IsResetPassed(now)))
                    return zh ? "✓ 已回血 (100%)" : "✓ Reset (100%)";
                return FormatDetailedReset(rawWindow, settings.Language);
            }

            QuotaWindow? p5h = isCached ? w5h?.ProjectAt(now) : w5h;
            QuotaWindow? pWk = isCached ? wWk?.ProjectAt(now) : wWk;
            return new CardModel(title, subtitle, badgeText, badgeDot,
                "5H", FormatPercent(p5h, settings.PercentageMode), FormatAgyReset(w5h), Dot(m5h, fb5h),
                "WK", FormatPercent(pWk, settings.PercentageMode), FormatAgyReset(wWk), Dot(mWk, fbWk));
        }

        CardModel BuildCodexCard(int slot, CodexAccountConfig acct, CodexAccountUsageSnapshot? rawSnap,
            QuotaWindow? fallback5h, QuotaWindow? fallbackWk, MetricSettings m5h, Color fb5h, MetricSettings mWk, Color fbWk)
        {
            bool dual = settings.HasTwoCodexAccountsEnabled();
            string title = dual ? $"ChatGPT · {acct.DisplayName(slot)}" : "ChatGPT";
            string? fallbackEmail = slot == 1 ? snapshot.ActiveCodexEmail : snapshot.SecondaryCodexEmail;
            string? fallbackPlan = slot == 1 ? snapshot.ActiveCodexPlanType : snapshot.SecondaryCodexPlanType;
            string? email = !string.IsNullOrWhiteSpace(rawSnap?.AccountEmail)
                ? rawSnap!.AccountEmail
                : !string.IsNullOrWhiteSpace(fallbackEmail)
                    ? fallbackEmail
                    : (!string.IsNullOrWhiteSpace(acct.Email) ? acct.Email.Trim() : null);
            string? plan = !string.IsNullOrWhiteSpace(rawSnap?.PlanType) ? rawSnap!.PlanType : fallbackPlan;
            string? planDisplay = string.IsNullOrWhiteSpace(plan)
                ? null
                : char.ToUpperInvariant(plan[0]) + plan[1..];
            string? subtitle = (email, planDisplay) switch
            {
                ({ Length: > 0 } e, { Length: > 0 } p) => $"{e} · {p}",
                ({ Length: > 0 } e, _) => e,
                (_, { Length: > 0 } p) => p,
                _ => dual ? (slot == 2 ? "~/.codex-2" : "~/.codex-1") : null
            };

            QuotaWindow? w5h = rawSnap is not null ? rawSnap.FiveHour : fallback5h;
            QuotaWindow? wWk = rawSnap is not null ? rawSnap.Weekly : fallbackWk;
            bool isCached = rawSnap is { IsCached: true };
            bool hasQuota = rawSnap?.HasAnyQuota == true || (slot == 1 && (w5h is not null || wWk is not null));
            bool notSignedIn = !hasQuota && !string.IsNullOrWhiteSpace(rawSnap?.Error) && rawSnap!.Error!.Contains("尚未登录", StringComparison.Ordinal);
            bool isDuplicateEmail = dual
                && !string.IsNullOrWhiteSpace(snapshot.ActiveCodexEmail)
                && !string.IsNullOrWhiteSpace(snapshot.SecondaryCodexEmail)
                && string.Equals(snapshot.ActiveCodexEmail.Trim(), snapshot.SecondaryCodexEmail.Trim(), StringComparison.OrdinalIgnoreCase);

            string badgeText;
            Color badgeDot;
            if (isDuplicateEmail && !isCached && hasQuota)
            {
                badgeText = zh ? "⚠ 重复账号" : "⚠ Duplicate";
                badgeDot = Color.FromArgb(251, 191, 36);
            }
            else if (!dual && !isCached)
            {
                string stateKey = activityState switch
                {
                    CodexActivityState.Working => "ActivityWorking",
                    CodexActivityState.Completed => "ActivityCompleted",
                    CodexActivityState.Interrupted => "ActivityInterrupted",
                    _ => "ActivityUnknown"
                };
                badgeText = Localization.Text(settings.Language, stateKey);
                badgeDot = CompactBarRenderer.ActivityColor(settings, activityState, activityPulseBright: true);
            }
            else if (!isCached && hasQuota)
            {
                badgeText = zh ? "实时" : "Live";
                badgeDot = Color.FromArgb(74, 222, 128);
            }
            else if (isCached && hasQuota)
            {
                string age = FormatAge(rawSnap?.UpdatedAt ?? snapshot.UpdatedAt, now, zh);
                badgeText = zh ? $"缓存 · {age}" : $"Cached · {age}";
                badgeDot = Color.FromArgb(148, 163, 184);
            }
            else
            {
                badgeText = zh ? "未登录" : "Signed out";
                badgeDot = Color.FromArgb(148, 163, 184);
            }

            string FormatCodexReset(QuotaWindow? rawWindow)
            {
                if (rawWindow is null)
                {
                    if (notSignedIn)
                        return zh ? $"请在「设置 → 账号」登录账号 {slot}" : $"Sign in Account {slot} in Settings";
                    return Localization.Text(settings.Language, "Unavailable");
                }
                if (isCached && (rawWindow.IsProjectedReset || rawWindow.IsResetPassed(now)))
                    return zh ? "✓ 已回血 (100%)" : "✓ Reset (100%)";
                return FormatDetailedReset(rawWindow, settings.Language);
            }

            QuotaWindow? p5h = isCached ? w5h?.ProjectAt(now) : w5h;
            QuotaWindow? pWk = isCached ? wWk?.ProjectAt(now) : wWk;
            return new CardModel(title, subtitle, badgeText, badgeDot,
                "5H", FormatPercent(p5h, settings.PercentageMode), FormatCodexReset(w5h), Dot(m5h, fb5h),
                "WK", FormatPercent(pWk, settings.PercentageMode), FormatCodexReset(wWk), Dot(mWk, fbWk));
        }

        switch (provider)
        {
            case CompactBarRenderer.ProviderKind.ChatGpt2:
                return BuildCodexCard(2, settings.CodexAccount2, snapshot.CodexSecondary,
                    null, null,
                    settings.Codex2FiveHour, Color.FromArgb(45, 212, 191),
                    settings.Codex2Weekly, Color.FromArgb(96, 165, 250));
            case CompactBarRenderer.ProviderKind.Gemini:
                return BuildAgyCard("Gemini", 1, settings.AntigravityAccount1, snapshot.Antigravity,
                    snapshot.Antigravity?.GeminiFiveHour, snapshot.Antigravity?.GeminiWeekly,
                    settings.GeminiFiveHour, Color.FromArgb(90, 169, 255),
                    settings.GeminiWeekly, Color.FromArgb(166, 139, 255));
            case CompactBarRenderer.ProviderKind.Claude:
                return BuildAgyCard("Claude", 1, settings.AntigravityAccount1, snapshot.Antigravity,
                    snapshot.Antigravity?.ClaudeFiveHour, snapshot.Antigravity?.ClaudeWeekly,
                    settings.ClaudeFiveHour, Color.FromArgb(229, 142, 101),
                    settings.ClaudeWeekly, Color.FromArgb(242, 198, 109));
            case CompactBarRenderer.ProviderKind.Gemini2:
                return BuildAgyCard("Gemini", 2, settings.AntigravityAccount2, snapshot.AntigravitySecondary,
                    snapshot.AntigravitySecondary?.GeminiFiveHour, snapshot.AntigravitySecondary?.GeminiWeekly,
                    settings.Gemini2FiveHour, Color.FromArgb(56, 189, 248),
                    settings.Gemini2Weekly, Color.FromArgb(129, 140, 248));
            case CompactBarRenderer.ProviderKind.Claude2:
                return BuildAgyCard("Claude", 2, settings.AntigravityAccount2, snapshot.AntigravitySecondary,
                    snapshot.AntigravitySecondary?.ClaudeFiveHour, snapshot.AntigravitySecondary?.ClaudeWeekly,
                    settings.Claude2FiveHour, Color.FromArgb(251, 113, 133),
                    settings.Claude2Weekly, Color.FromArgb(251, 191, 36));
            case CompactBarRenderer.ProviderKind.ClaudeCode:
            {
                ClaudeCodeUsageSnapshot? cc = snapshot.ClaudeCode;
                string badge = cc is { IsSignedIn: true } ? "CLI" : (zh ? "未登录" : "Not signed in");
                string fallbackDetail = cc is { IsSignedIn: false } ? (zh ? "未检测到登录" : "No local login") : Localization.Text(settings.Language, "Unavailable");
                return new CardModel("Claude Code", null, badge, Color.Empty,
                    "5H", FormatPercent(cc?.FiveHour, settings.PercentageMode), cc?.FiveHour is null ? fallbackDetail : FormatDetailedReset(cc.FiveHour, settings.Language), Dot(settings.ClaudeCodeFiveHour, Color.FromArgb(223, 124, 91)),
                    "WK", FormatPercent(cc?.Weekly, settings.PercentageMode), cc?.Weekly is null ? fallbackDetail : FormatDetailedReset(cc.Weekly, settings.Language), Dot(settings.ClaudeCodeWeekly, Color.FromArgb(201, 146, 246)));
            }
            case CompactBarRenderer.ProviderKind.System:
            {
                string sysTitle = zh ? "系统资源" : "System";
                string live = zh ? "实时" : "Live";
                string cpuPct = systemUsage.CpuPercent is null ? "--%" : $"{Math.Round(systemUsage.CpuPercent.Value):0}%";
                string ramPct = systemUsage.MemoryPercent is null ? "--%" : $"{Math.Round(systemUsage.MemoryPercent.Value):0}%";
                return new CardModel(sysTitle, null, live, Color.Empty,
                    "CPU", cpuPct, zh ? "处理器占用" : "Processor", Dot(settings.Cpu, Color.FromArgb(76, 201, 176)),
                    "RAM", ramPct, zh ? "内存占用" : "Memory", Dot(settings.Memory, Color.FromArgb(245, 169, 98)));
            }
            default:
                return BuildCodexCard(1, settings.CodexAccount1, snapshot.CodexPrimary,
                    snapshot.FiveHour, snapshot.Weekly,
                    settings.FiveHour, Color.FromArgb(98, 214, 167),
                    settings.Weekly, Color.FromArgb(119, 168, 255));
        }
    }

    private static string FormatAge(DateTimeOffset updatedAt, DateTimeOffset now, bool zh)
    {
        if (updatedAt <= DateTimeOffset.MinValue) return zh ? "未知" : "unknown";
        TimeSpan age = now - updatedAt;
        if (age.TotalMinutes < 1) return zh ? "刚刚" : "just now";
        if (age.TotalHours < 1) return zh ? $"{(int)age.TotalMinutes}分钟前" : $"{(int)age.TotalMinutes}m ago";
        if (age.TotalDays < 1) return zh ? $"{(int)age.TotalHours}小时前" : $"{(int)age.TotalHours}h ago";
        return zh ? $"{(int)age.TotalDays}天前" : $"{(int)age.TotalDays}d ago";
    }

    private static string FormatPercent(QuotaWindow? window, PercentageMode mode)
    {
        if (window is null) return "--%";
        double pct = mode == PercentageMode.Remaining ? window.RemainingPercent : window.UsedPercent;
        return $"{Math.Round(pct):0}%";
    }

    private static string FormatDetailedReset(QuotaWindow? window, AppLanguage language)
    {
        if (window is null) return Localization.Text(language, "Unavailable");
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
        return Localization.Format(language, "ResetAt",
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
            var blend = new BlendFunction { BlendOp = 0, SourceConstantAlpha = 255, AlphaFormat = 1 };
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
