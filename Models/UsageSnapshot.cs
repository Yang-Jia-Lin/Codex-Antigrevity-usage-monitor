namespace CodexUsageMonitor.Models;

public sealed record QuotaWindow(double UsedPercent, int WindowDurationMinutes, DateTimeOffset? ResetsAt)
{
    public double RemainingPercent => Math.Clamp(100d - UsedPercent, 0d, 100d);
}

public sealed record AntigravityUsageSnapshot(
    QuotaWindow? GeminiFiveHour,
    QuotaWindow? GeminiWeekly,
    QuotaWindow? ClaudeFiveHour,
    QuotaWindow? ClaudeWeekly,
    DateTimeOffset UpdatedAt,
    string? Error = null)
{
    public static AntigravityUsageSnapshot Empty { get; } =
        new(null, null, null, null, DateTimeOffset.MinValue);

    public bool HasAnyQuota =>
        GeminiFiveHour is not null
        || GeminiWeekly is not null
        || ClaudeFiveHour is not null
        || ClaudeWeekly is not null;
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
    ClaudeCodeUsageSnapshot? ClaudeCode = null)
{
    public static UsageSnapshot Waiting { get; } =
        new(null, null, null, null, DateTimeOffset.MinValue, "正在加载用量…",
            Antigravity: AntigravityUsageSnapshot.Empty,
            ClaudeCode: ClaudeCodeUsageSnapshot.Empty);
}
