using System.Text;
using System.Text.Json;

namespace CodexUsageMonitor.Services;

internal sealed class AntigravityActivityMonitor
{
    private static readonly TimeSpan RecentFileMaxAge = TimeSpan.FromHours(12);
    private static readonly TimeSpan RunningMaxAge = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan UserPromptMaxAge = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan GenericToolMaxAge = TimeSpan.FromMinutes(5);
    private const int TailBytes = 16 * 1024;

    private readonly string _brainRoot;
    private readonly SemaphoreSlim _sampleLock = new(1, 1);

    public AntigravityActivityMonitor(string? brainRoot = null)
    {
        _brainRoot = brainRoot ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".gemini",
            "antigravity",
            "brain");
    }

    public CodexActivityState CurrentState { get; private set; } = CodexActivityState.Unknown;

    public async Task<CodexActivityState> SampleAsync(
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        if (!await _sampleLock.WaitAsync(0, cancellationToken).ConfigureAwait(false))
            return CurrentState;

        try
        {
            CodexActivityState sampled = await Task.Run(() => SampleCore(now, cancellationToken), cancellationToken)
                .ConfigureAwait(false);
            CurrentState = sampled;
            return sampled;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return CurrentState;
        }
        catch
        {
            return CurrentState;
        }
        finally
        {
            _sampleLock.Release();
        }
    }

    internal CodexActivityState SampleCore(DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(_brainRoot))
            return CodexActivityState.Unknown;

        var candidates = new List<(string Path, DateTime LastWriteUtc)>(8);
        DateTime cutoffUtc = now.UtcDateTime - RecentFileMaxAge;
        try
        {
            foreach (string convDir in Directory.EnumerateDirectories(_brainRoot))
            {
                cancellationToken.ThrowIfCancellationRequested();
                string logPath = Path.Combine(convDir, ".system_generated", "logs", "transcript.jsonl");
                try
                {
                    var info = new FileInfo(logPath);
                    if (info.Exists && info.LastWriteTimeUtc >= cutoffUtc && info.Length > 0)
                        candidates.Add((logPath, info.LastWriteTimeUtc));
                }
                catch { }
            }
        }
        catch
        {
            return CodexActivityState.Unknown;
        }

        if (candidates.Count == 0)
            return CodexActivityState.Unknown;

        var top3 = candidates
            .OrderByDescending(c => c.LastWriteUtc)
            .Take(3)
            .ToArray();

        CodexActivityState? latestTerminal = null;
        DateTimeOffset latestTerminalAt = DateTimeOffset.MinValue;

        foreach (var (path, lastWriteUtc) in top3)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string? lastLine = ReadLastNonEmptyLine(path);
            if (string.IsNullOrWhiteSpace(lastLine))
                continue;

            var (state, ts) = ClassifyLine(lastLine, new DateTimeOffset(lastWriteUtc, TimeSpan.Zero), now);
            if (state == CodexActivityState.Working)
                return CodexActivityState.Working;

            if (state is CodexActivityState.Completed or CodexActivityState.Interrupted && ts >= latestTerminalAt)
            {
                latestTerminal = state;
                latestTerminalAt = ts;
            }
        }

        return latestTerminal ?? CodexActivityState.Unknown;
    }

    private static (CodexActivityState State, DateTimeOffset Timestamp) ClassifyLine(
        string jsonLine,
        DateTimeOffset fileLastWrite,
        DateTimeOffset now)
    {
        try
        {
            using var doc = JsonDocument.Parse(jsonLine);
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return (CodexActivityState.Unknown, fileLastWrite);

            string source = GetString(root, "source");
            string type = GetString(root, "type");
            string status = GetString(root, "status");
            DateTimeOffset ts = fileLastWrite;
            if (root.TryGetProperty("created_at", out JsonElement createdProp)
                && createdProp.ValueKind == JsonValueKind.String
                && DateTimeOffset.TryParse(createdProp.GetString(), out DateTimeOffset parsedTs))
            {
                ts = parsedTs;
            }

            TimeSpan age = now - ts;
            if (string.Equals(status, "RUNNING", StringComparison.OrdinalIgnoreCase) && age <= RunningMaxAge)
                return (CodexActivityState.Working, ts);

            if (string.Equals(source, "USER", StringComparison.OrdinalIgnoreCase) && age <= UserPromptMaxAge)
                return (CodexActivityState.Working, ts);

            if (string.Equals(type, "GENERIC", StringComparison.OrdinalIgnoreCase) && age <= GenericToolMaxAge)
                return (CodexActivityState.Working, ts);

            if (string.Equals(type, "PLANNER_RESPONSE", StringComparison.OrdinalIgnoreCase))
            {
                if (string.Equals(status, "CANCELLED", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(status, "ERROR", StringComparison.OrdinalIgnoreCase))
                {
                    return (CodexActivityState.Interrupted, ts);
                }

                if (root.TryGetProperty("tool_calls", out JsonElement toolCalls)
                    && toolCalls.ValueKind == JsonValueKind.Array
                    && toolCalls.GetArrayLength() > 0)
                {
                    bool waitingForUser = false;
                    foreach (JsonElement tc in toolCalls.EnumerateArray())
                    {
                        if (tc.ValueKind == JsonValueKind.Object)
                        {
                            string name = GetString(tc, "name");
                            if (string.Equals(name, "ask_question", StringComparison.OrdinalIgnoreCase))
                            {
                                waitingForUser = true;
                                break;
                            }
                        }
                    }
                    if (waitingForUser)
                        return (CodexActivityState.Completed, ts);
                    return age <= RunningMaxAge
                        ? (CodexActivityState.Working, ts)
                        : (CodexActivityState.Completed, ts);
                }

                return (CodexActivityState.Completed, ts);
            }

            return (CodexActivityState.Unknown, ts);
        }
        catch
        {
            return (CodexActivityState.Unknown, fileLastWrite);
        }
    }

    private static string GetString(JsonElement obj, string propertyName) =>
        obj.TryGetProperty(propertyName, out JsonElement prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString() ?? ""
            : "";

    private static string? ReadLastNonEmptyLine(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            long len = fs.Length;
            if (len == 0)
                return null;
            int toRead = (int)Math.Min(len, TailBytes);
            fs.Seek(len - toRead, SeekOrigin.Begin);
            var buf = new byte[toRead];
            int total = 0;
            while (total < toRead)
            {
                int n = fs.Read(buf, total, toRead - total);
                if (n <= 0) break;
                total += n;
            }
            string text = Encoding.UTF8.GetString(buf, 0, total);
            string[] lines = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
            for (int i = lines.Length - 1; i >= 0; i--)
            {
                string trimmed = lines[i].Trim();
                if (trimmed.StartsWith('{') && trimmed.EndsWith('}'))
                    return trimmed;
            }
            return null;
        }
        catch
        {
            return null;
        }
    }
}
