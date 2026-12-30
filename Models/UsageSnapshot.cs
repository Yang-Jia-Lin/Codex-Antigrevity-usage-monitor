namespace CodexUsageMonitor.Models;

public sealed record QuotaWindow(double UsedPercent, int WindowDurationMinutes, DateTimeOffset? ResetsAt, bool IsProjectedReset = false)
{
    public double RemainingPercent => Math.Clamp(100d - UsedPercent, 0d, 100d);

    public bool IsResetPassed(DateTimeOffset now) =>
        ResetsAt is { } resetsAt && now >= resetsAt;

    public QuotaWindow ProjectAt(DateTimeOffset now) =>
        IsResetPassed(now) ? new QuotaWindow(0d, WindowDurationMinutes, null, IsProjectedReset: true) : this;
}

public sealed record AntigravityUsageSnapshot(
    QuotaWindow? GeminiFiveHour,
    QuotaWindow? GeminiWeekly,
    QuotaWindow? ClaudeFiveHour,
    QuotaWindow? ClaudeWeekly,
    DateTimeOffset UpdatedAt,
    string? Error = null,
    string? AccountEmail = null,
    bool IsCached = false)
{
    public static AntigravityUsageSnapshot Empty { get; } =
        new(null, null, null, null, DateTimeOffset.MinValue);

    public bool HasAnyQuota =>
        GeminiFiveHour is not null
        || GeminiWeekly is not null
        || ClaudeFiveHour is not null
        || ClaudeWeekly is not null;

    public AntigravityUsageSnapshot ProjectCachedAt(DateTimeOffset now) =>
        IsCached
            ? this with
            {
                GeminiFiveHour = GeminiFiveHour?.ProjectAt(now),
                GeminiWeekly = GeminiWeekly?.ProjectAt(now),
                ClaudeFiveHour = ClaudeFiveHour?.ProjectAt(now),
                ClaudeWeekly = ClaudeWeekly?.ProjectAt(now)
            }
            : this;
}

public sealed record ClaudeCodeUsageSnapshot(
    QuotaWindow? FiveHour,
    QuotaWindow? Weekly,
    DateTimeOffset UpdatedAt,
    string? Error = null,
    bool IsSignedIn = false)
{
    public static ClaudeCodeUsageSnapshot Empty { get; } =
        new(null, null, DateTimeOffset.MinValue, null, false);

    public bool HasAnyQuota => FiveHour is not null || Weekly is not null;
}

public sealed record CodexAccountUsageSnapshot(
    QuotaWindow? FiveHour,
    QuotaWindow? Weekly,
    DateTimeOffset UpdatedAt,
    string? Error = null,
    string? AccountEmail = null,
    string? PlanType = null,
    bool IsCached = false)
{
    public static CodexAccountUsageSnapshot Empty { get; } =
        new(null, null, DateTimeOffset.MinValue);

    public bool HasAnyQuota => FiveHour is not null || Weekly is not null;

    public CodexAccountUsageSnapshot ProjectCachedAt(DateTimeOffset now) =>
        IsCached
            ? this with
            {
                FiveHour = FiveHour?.ProjectAt(now),
                Weekly = Weekly?.ProjectAt(now)
            }
            : this;
}

public sealed record UsageSnapshot(
    QuotaWindow? FiveHour,
    QuotaWindow? Weekly,
    long? TodayTokens,
    long? LifetimeTokens,
    DateTimeOffset UpdatedAt,
    string? Error = null,
    DateOnly? LastTokenUsageDate = null,
    string? TokenUsageStatus = null,
    AntigravityUsageSnapshot? Antigravity = null,
    ClaudeCodeUsageSnapshot? ClaudeCode = null,
    AntigravityUsageSnapshot? AntigravitySecondary = null,
    string? ActiveAntigravityEmail = null,
    CodexAccountUsageSnapshot? CodexPrimary = null,
    CodexAccountUsageSnapshot? CodexSecondary = null,
    string? ActiveCodexEmail = null,
    string? ActiveCodexPlanType = null,
    string? SecondaryCodexEmail = null,
    string? SecondaryCodexPlanType = null)
{
    public static UsageSnapshot Waiting { get; } =
        new(null, null, null, null, DateTimeOffset.MinValue, "正在加载用量…",
            Antigravity: AntigravityUsageSnapshot.Empty,
            ClaudeCode: ClaudeCodeUsageSnapshot.Empty,
            AntigravitySecondary: AntigravityUsageSnapshot.Empty,
            CodexPrimary: CodexAccountUsageSnapshot.Empty,
            CodexSecondary: CodexAccountUsageSnapshot.Empty);
}
