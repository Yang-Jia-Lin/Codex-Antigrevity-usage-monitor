using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using CodexUsageMonitor.Models;

namespace CodexUsageMonitor.Services;

public sealed class ClaudeCodeUsageClient : IDisposable
{
    private const string UsageEndpoint = "https://api.anthropic.com/api/oauth/usage";
    private readonly HttpClient _httpClient;

    public ClaudeCodeUsageClient()
    {
        _httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
    }

    public async Task<ClaudeCodeUsageSnapshot> GetUsageAsync(CancellationToken cancellationToken)
    {
        try
        {
            string? token = TryReadLocalAccessToken();
            if (string.IsNullOrWhiteSpace(token))
            {
                return new ClaudeCodeUsageSnapshot(
                    null, null, DateTimeOffset.Now, "Not signed in to Claude Code.", IsSignedIn: false);
            }

            using var request = new HttpRequestMessage(HttpMethod.Get, UsageEndpoint);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            request.Headers.TryAddWithoutValidation("anthropic-beta", "oauth-2025-04-20");
            request.Headers.UserAgent.ParseAdd("AIUsageMonitor/1.0");

            using HttpResponseMessage response = await _httpClient.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return new ClaudeCodeUsageSnapshot(
                    null, null, DateTimeOffset.Now,
                    $"Claude Code API HTTP {(int)response.StatusCode}.",
                    IsSignedIn: true);
            }

            string json = await response.Content.ReadAsStringAsync(cancellationToken);
            return ParseUsageJson(json);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new ClaudeCodeUsageSnapshot(null, null, DateTimeOffset.Now, "Claude Code query timed out.", IsSignedIn: true);
        }
        catch (Exception exception)
        {
            AppLog.Warning($"Claude Code usage query failed ({exception.GetType().Name}): {exception.Message}");
            return new ClaudeCodeUsageSnapshot(null, null, DateTimeOffset.Now, exception.Message, IsSignedIn: false);
        }
    }

    internal static ClaudeCodeUsageSnapshot ParseUsageJson(string json)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;

        QuotaWindow? fiveHour = ParseWindow(root, "five_hour", 300);
        QuotaWindow? weekly = ParseWindow(root, "seven_day", 10080);

        return new ClaudeCodeUsageSnapshot(
            fiveHour,
            weekly,
            DateTimeOffset.Now,
            fiveHour is null && weekly is null ? "No Claude Code quota fields returned." : null,
            IsSignedIn: true);
    }

    private static QuotaWindow? ParseWindow(JsonElement root, string propertyName, int durationMinutes)
    {
        if (!root.TryGetProperty(propertyName, out JsonElement el) || el.ValueKind != JsonValueKind.Object)
            return null;

        if (!el.TryGetProperty("utilization", out JsonElement utilEl)
            || utilEl.ValueKind != JsonValueKind.Number
            || !utilEl.TryGetDouble(out double usedPercent))
        {
            return null;
        }

        DateTimeOffset? resetsAt = null;
        if (el.TryGetProperty("resets_at", out JsonElement resetEl)
            && resetEl.ValueKind == JsonValueKind.String
            && DateTimeOffset.TryParse(resetEl.GetString(), CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind, out DateTimeOffset parsed)
            && parsed.UtcDateTime.Year > 1970)
        {
            resetsAt = parsed.ToLocalTime();
        }

        return new QuotaWindow(Math.Clamp(usedPercent, 0d, 100d), durationMinutes, resetsAt);
    }

    private static string? TryReadLocalAccessToken()
    {
        try
        {
            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string credPath = Path.Combine(profile, ".claude", ".credentials.json");
            if (!File.Exists(credPath))
                return null;

            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(credPath));
            JsonElement root = doc.RootElement;
            if (root.TryGetProperty("claudeAiOauth", out JsonElement oauth)
                && oauth.TryGetProperty("accessToken", out JsonElement tokenEl)
                && tokenEl.ValueKind == JsonValueKind.String)
            {
                return tokenEl.GetString();
            }
        }
        catch
        {
            // Ignore unreadable credential files.
        }
        return null;
    }

    public void Dispose() => _httpClient.Dispose();
}
