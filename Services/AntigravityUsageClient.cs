using System.Diagnostics;
using System.Globalization;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CodexUsageMonitor.Models;

namespace CodexUsageMonitor.Services;

public enum AntigravityFailureKind
{
    None,
    NetworkUnreachable,
    AuthOrTimeout,
    Other
}

public readonly record struct AntigravityQueryResult(
    AntigravityUsageSnapshot Snapshot,
    AntigravityFailureKind FailureKind);

public sealed class AntigravityUsageClient : IDisposable
{
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
    private static readonly Regex AuthEmailLogRegex = new(
        @"OAuth:\s*authenticated successfully as\s+([A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,})",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly string[] ReachabilityProbeUrls =
    [
        "https://oauth2.googleapis.com/",
        "https://daily-cloudcode-pa.googleapis.com/"
    ];

    private readonly string _executable;
    private readonly HttpClient _probeClient;

    public AntigravityUsageClient(string? executable = null)
    {
        _executable = string.IsNullOrWhiteSpace(executable) ? "agy" : executable.Trim();
        _probeClient = new HttpClient(new HttpClientHandler
        {
            UseProxy = true,
            AllowAutoRedirect = false
        })
        {
            Timeout = TimeSpan.FromSeconds(4)
        };
    }

    public async Task<AntigravityUsageSnapshot> GetUsageAsync(CancellationToken cancellationToken) =>
        (await QueryUsageAsync(cancellationToken)).Snapshot;

    public async Task<AntigravityQueryResult> QueryUsageAsync(CancellationToken cancellationToken, bool detectEmail = false)
    {
        string? tempLogPath = null;
        try
        {
            // Fast HTTPS reachability pre-check BEFORE launching agy.exe.
            // When offline or proxy is down, agy's silent keyring refresh hits EOF and falls back
            // to launching the system browser for interactive OAuth. Skipping agy when Google endpoints
            // are unreachable prevents browser login tab spam and console window flashes.
            if (!await AreEndpointsReachableAsync(cancellationToken).ConfigureAwait(false))
            {
                const string offlineMsg = "Antigravity 网络/代理暂不可达，已跳过查询以避免弹出登录页。";
                return new AntigravityQueryResult(
                    new AntigravityUsageSnapshot(null, null, null, null, DateTimeOffset.Now, offlineMsg),
                    AntigravityFailureKind.NetworkUnreachable);
            }

            if (detectEmail)
                tempLogPath = Path.Combine(Path.GetTempPath(), $"aiusagemonitor-agy-{Guid.NewGuid():N}.log");

            string resolvedPath = ResolveExecutable(_executable);
            ProcessStartInfo startInfo = CreateStartInfo(resolvedPath, tempLogPath ?? "NUL");

            using var process = new Process { StartInfo = startInfo };
            if (!process.Start())
            {
                return new AntigravityQueryResult(
                    new AntigravityUsageSnapshot(null, null, null, null, DateTimeOffset.Now, "Failed to start agy CLI."),
                    AntigravityFailureKind.Other);
            }

            // Immediately close redirected stdin so agy treats this invocation as strictly non-interactive.
            try { process.StandardInput.Close(); } catch { }

            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
            Task<string> stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);

            try
            {
                await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                TryKill(process);
                throw;
            }

            string stdout = await stdoutTask.ConfigureAwait(false);
            string stderr = await stderrTask.ConfigureAwait(false);
            string? detectedEmail = tempLogPath is not null ? TryExtractEmailFromLog(tempLogPath) : null;

            if (process.ExitCode != 0)
            {
                string detail = !string.IsNullOrWhiteSpace(stderr)
                    ? stderr.Trim()
                    : !string.IsNullOrWhiteSpace(stdout)
                        ? stdout.Trim()
                        : $"agy CLI exited with code {process.ExitCode}.";

                AntigravityFailureKind kind = ClassifyError(detail);
                AppLog.Warning($"Antigravity CLI exited with code {process.ExitCode} ({kind}): {Truncate(detail, 240)}");
                return new AntigravityQueryResult(
                    new AntigravityUsageSnapshot(null, null, null, null, DateTimeOffset.Now, Truncate(detail, 180), detectedEmail),
                    kind);
            }

            AntigravityUsageSnapshot parsed = ParseOutput(stdout);
            if (!string.IsNullOrWhiteSpace(detectedEmail))
                parsed = parsed with { AccountEmail = detectedEmail };

            if (!string.IsNullOrWhiteSpace(parsed.Error) && !parsed.HasAnyQuota)
            {
                return new AntigravityQueryResult(parsed, ClassifyError(parsed.Error));
            }

            return new AntigravityQueryResult(parsed, AntigravityFailureKind.None);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // A timeout on agy usage is the primary signature of agy blocking on interactive OAuth login.
            const string timeoutMsg = "Antigravity 查询超时（可能登录已失效），已暂停自动轮询，请确认登录后右键刷新。";
            AppLog.Warning("Antigravity usage query timed out; tripping auth circuit breaker.");
            return new AntigravityQueryResult(
                new AntigravityUsageSnapshot(null, null, null, null, DateTimeOffset.Now, timeoutMsg),
                AntigravityFailureKind.AuthOrTimeout);
        }
        catch (Exception exception)
        {
            AppLog.Warning($"Antigravity usage query failed ({exception.GetType().Name}): {exception.Message}");
            return new AntigravityQueryResult(
                new AntigravityUsageSnapshot(null, null, null, null, DateTimeOffset.Now, exception.Message),
                ClassifyError(exception.Message));
        }
        finally
        {
            if (tempLogPath is not null)
            {
                try { if (File.Exists(tempLogPath)) File.Delete(tempLogPath); }
                catch { }
            }
        }
    }

    private static string? TryExtractEmailFromLog(string logPath)
    {
        try
        {
            if (!File.Exists(logPath)) return null;
            string content = File.ReadAllText(logPath);
            Match m = AuthEmailLogRegex.Match(content);
            return m.Success ? m.Groups[1].Value.Trim() : null;
        }
        catch
        {
            return null;
        }
    }

    private async Task<bool> AreEndpointsReachableAsync(CancellationToken cancellationToken)
    {
        using var probeCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        probeCts.CancelAfter(TimeSpan.FromSeconds(4));

        Task<bool>[] checks = ReachabilityProbeUrls
            .Select(url => ProbeHostAsync(url, probeCts.Token))
            .ToArray();

        bool[] results = await Task.WhenAll(checks).ConfigureAwait(false);
        return results.All(ok => ok);
    }

    private async Task<bool> ProbeHostAsync(string url, CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Head, url);
            using HttpResponseMessage response = await _probeClient
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            // Any HTTP status code (including 404/405) proves TCP + TLS + proxy succeeded.
            return (int)response.StatusCode >= 100;
        }
        catch
        {
            return false;
        }
    }

    private static AntigravityFailureKind ClassifyError(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
            return AntigravityFailureKind.Other;

        string lower = message.ToLowerInvariant();
        if (lower.Contains("not logged in")
            || lower.Contains("unauthenticated")
            || lower.Contains("unauthorized")
            || lower.Contains("oauth")
            || lower.Contains("sign in")
            || lower.Contains("login")
            || lower.Contains("invalid_grant")
            || lower.Contains("token expired"))
        {
            return AntigravityFailureKind.AuthOrTimeout;
        }

        if (lower.Contains("eof")
            || lower.Contains("tls handshake")
            || lower.Contains("timeout")
            || lower.Contains("no such host")
            || lower.Contains("connection refused")
            || lower.Contains("connection reset")
            || lower.Contains("network")
            || lower.Contains("proxy"))
        {
            return AntigravityFailureKind.NetworkUnreachable;
        }

        return AntigravityFailureKind.Other;
    }

    private static string Truncate(string text, int maxLen) =>
        text.Length <= maxLen ? text : text[..maxLen] + "…";

    internal static AntigravityUsageSnapshot ParseOutput(string stdout)
    {
        if (string.IsNullOrWhiteSpace(stdout))
            return new AntigravityUsageSnapshot(null, null, null, null, DateTimeOffset.Now, "Empty output from agy CLI.");

        int jsonStart = stdout.IndexOf('{');
        int jsonEnd = stdout.LastIndexOf('}');
        if (jsonStart < 0 || jsonEnd <= jsonStart)
            return new AntigravityUsageSnapshot(null, null, null, null, DateTimeOffset.Now, "Invalid JSON output from agy CLI.");

        string json = stdout[jsonStart..(jsonEnd + 1)];
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;

        if (root.TryGetProperty("status", out JsonElement statusElement)
            && !string.Equals(statusElement.GetString(), "SUCCESS", StringComparison.OrdinalIgnoreCase))
        {
            string message = root.TryGetProperty("response", out JsonElement responseElement)
                             && !string.IsNullOrWhiteSpace(responseElement.GetString())
                ? responseElement.GetString()!
                : "Antigravity usage query returned a non-success status.";
            return new AntigravityUsageSnapshot(null, null, null, null, DateTimeOffset.Now, message);
        }

        QuotaWindow? gemini5h = null;
        QuotaWindow? geminiWeekly = null;
        QuotaWindow? claude5h = null;
        QuotaWindow? claudeWeekly = null;

        if (root.TryGetProperty("command", out JsonElement command)
            && command.TryGetProperty("data", out JsonElement data)
            && data.TryGetProperty("groups", out JsonElement groups)
            && groups.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement group in groups.EnumerateArray())
            {
                string groupName = group.TryGetProperty("name", out JsonElement nameElement)
                    ? nameElement.GetString() ?? ""
                    : "";

                if (!group.TryGetProperty("buckets", out JsonElement buckets)
                    || buckets.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                foreach (JsonElement bucket in buckets.EnumerateArray())
                {
                    string id = bucket.TryGetProperty("id", out JsonElement idEl)
                        ? idEl.GetString() ?? ""
                        : "";
                    string window = bucket.TryGetProperty("window", out JsonElement winEl)
                        ? winEl.GetString() ?? ""
                        : "";

                    if (!bucket.TryGetProperty("remaining_fraction", out JsonElement fracEl)
                        || fracEl.ValueKind != JsonValueKind.Number
                        || !fracEl.TryGetDouble(out double remainingFraction))
                    {
                        continue;
                    }

                    bool isWeekly = string.Equals(window, "weekly", StringComparison.OrdinalIgnoreCase)
                                    || id.EndsWith("-weekly", StringComparison.OrdinalIgnoreCase);
                    bool isFiveHour = string.Equals(window, "5h", StringComparison.OrdinalIgnoreCase)
                                      || id.EndsWith("-5h", StringComparison.OrdinalIgnoreCase);
                    if (!isWeekly && !isFiveHour)
                        continue;

                    DateTimeOffset? resetsAt = ParseResetTime(bucket);
                    double remainingPercent = Math.Clamp(remainingFraction * 100d, 0d, 100d);
                    double usedPercent = Math.Clamp(100d - remainingPercent, 0d, 100d);
                    int durationMinutes = isWeekly ? 7 * 24 * 60 : 5 * 60;
                    var quotaWindow = new QuotaWindow(usedPercent, durationMinutes, resetsAt);

                    bool isGemini = id.StartsWith("gemini", StringComparison.OrdinalIgnoreCase)
                                    || groupName.Contains("gemini", StringComparison.OrdinalIgnoreCase);
                    bool isClaude = id.StartsWith("3p", StringComparison.OrdinalIgnoreCase)
                                    || id.StartsWith("claude", StringComparison.OrdinalIgnoreCase)
                                    || groupName.Contains("claude", StringComparison.OrdinalIgnoreCase);

                    if (isGemini)
                    {
                        if (isFiveHour) gemini5h = quotaWindow;
                        else if (isWeekly) geminiWeekly = quotaWindow;
                    }
                    else if (isClaude)
                    {
                        if (isFiveHour) claude5h = quotaWindow;
                        else if (isWeekly) claudeWeekly = quotaWindow;
                    }
                }
            }
        }

        string? error = gemini5h is null && geminiWeekly is null && claude5h is null && claudeWeekly is null
            ? "No Gemini or Claude quota buckets found in agy output."
            : null;

        return new AntigravityUsageSnapshot(
            gemini5h,
            geminiWeekly,
            claude5h,
            claudeWeekly,
            DateTimeOffset.Now,
            error);
    }

    private static DateTimeOffset? ParseResetTime(JsonElement bucket)
    {
        if (!bucket.TryGetProperty("reset_time", out JsonElement resetEl)
            || resetEl.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        string? raw = resetEl.GetString();
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        if (!DateTimeOffset.TryParse(
                raw,
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind,
                out DateTimeOffset parsed))
        {
            return null;
        }

        // agy returns Unix epoch (1970-01-01T00:00:00Z) when a quota window is full/unused.
        return parsed.UtcDateTime.Year <= 1970 ? null : parsed.ToLocalTime();
    }

    internal static string ResolveExecutable(string configured)
    {
        string trimmed = string.IsNullOrWhiteSpace(configured) ? "agy" : configured.Trim();
        if (Path.IsPathRooted(trimmed) && File.Exists(trimmed))
            return trimmed;

        string? pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrWhiteSpace(pathEnv))
        {
            string[] candidates = trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                                  || trimmed.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase)
                ? [trimmed]
                : [trimmed + ".exe", trimmed + ".cmd", trimmed];

            foreach (string dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                string cleanDir = dir.Trim().Trim('"');
                if (string.IsNullOrWhiteSpace(cleanDir))
                    continue;
                foreach (string candidate in candidates)
                {
                    try
                    {
                        string full = Path.Combine(cleanDir, candidate);
                        if (File.Exists(full))
                            return full;
                    }
                    catch
                    {
                        // Ignore malformed PATH entries.
                    }
                }
            }
        }

        string defaultLocalPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "agy",
            "bin",
            "agy.exe");
        if (File.Exists(defaultLocalPath))
            return defaultLocalPath;

        return trimmed;
    }

    private static ProcessStartInfo CreateStartInfo(string executablePath, string logFilePath)
    {
        var startInfo = new ProcessStartInfo
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Utf8NoBom,
            StandardErrorEncoding = Utf8NoBom
        };

        startInfo.Environment["CI"] = "1";
        startInfo.Environment["NO_COLOR"] = "1";
        startInfo.Environment["TERM"] = "dumb";
        startInfo.Environment["BROWSER"] = "false";
        startInfo.Environment["AGY_CLI_DISABLE_AUTO_UPDATE"] = "true";
        startInfo.Environment["AGY_CLI_NONINTERACTIVE_HEADLESS"] = "true";

        if (executablePath.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase)
            || executablePath.EndsWith(".bat", StringComparison.OrdinalIgnoreCase))
        {
            startInfo.FileName = Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe";
            startInfo.ArgumentList.Add("/d");
            startInfo.ArgumentList.Add("/c");
            startInfo.ArgumentList.Add(executablePath);
        }
        else
        {
            startInfo.FileName = executablePath;
        }

        // Use dedicated `usage --json` subcommand and discard per-run CLI log files (`--log-file NUL`)
        // unless email detection requested a short-lived temp log file (deleted immediately after).
        startInfo.ArgumentList.Add("--log-file");
        startInfo.ArgumentList.Add(logFilePath);
        startInfo.ArgumentList.Add("usage");
        startInfo.ArgumentList.Add("--json");
        return startInfo;
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch
        {
            // Best-effort cleanup.
        }
    }

    public void Dispose()
    {
        _probeClient.Dispose();
    }
}
