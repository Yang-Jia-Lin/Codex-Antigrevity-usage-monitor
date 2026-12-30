using System.Text.Json;
using CodexUsageMonitor.Models;

namespace CodexUsageMonitor.Services;

internal sealed class CodexCacheStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly string _cachePath;
    private readonly object _lock = new();
    private Dictionary<string, CachedEntry> _entries = new(StringComparer.OrdinalIgnoreCase);

    public CodexCacheStore(string? directory = null)
    {
        string dir = directory ?? SettingsStore.SettingsDirectory;
        _cachePath = Path.Combine(dir, "codex-cache.json");
        Load();
    }

    public CodexAccountUsageSnapshot? GetCached(string? email, string fallbackSlotKey, DateTimeOffset now)
    {
        lock (_lock)
        {
            CachedEntry? entry = null;
            if (!string.IsNullOrWhiteSpace(email))
                _entries.TryGetValue(NormalizeKey(email), out entry);
            if (entry is null && !string.IsNullOrWhiteSpace(fallbackSlotKey))
                _entries.TryGetValue(fallbackSlotKey, out entry);
            if (entry is null)
                return null;

            return entry.ToSnapshot().ProjectCachedAt(now);
        }
    }

    public void SaveSnapshot(string? email, string slotKey, CodexAccountUsageSnapshot snapshot)
    {
        if (!snapshot.HasAnyQuota)
            return;

        var entry = CachedEntry.FromSnapshot(snapshot, email);
        lock (_lock)
        {
            if (!string.IsNullOrWhiteSpace(email))
                _entries[NormalizeKey(email)] = entry;
            if (!string.IsNullOrWhiteSpace(slotKey))
                _entries[slotKey] = entry;
            PersistLocked();
        }
    }

    private void Load()
    {
        lock (_lock)
        {
            try
            {
                if (!File.Exists(_cachePath))
                    return;
                string raw = File.ReadAllText(_cachePath);
                var parsed = JsonSerializer.Deserialize<Dictionary<string, CachedEntry>>(raw, JsonOptions);
                if (parsed is not null)
                    _entries = new Dictionary<string, CachedEntry>(parsed, StringComparer.OrdinalIgnoreCase);
            }
            catch (Exception ex)
            {
                AppLog.Warning($"Could not load Codex quota cache: {ex.Message}");
            }
        }
    }

    private void PersistLocked()
    {
        try
        {
            string? dir = Path.GetDirectoryName(_cachePath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            string tmp = _cachePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_entries, JsonOptions));
            File.Move(tmp, _cachePath, overwrite: true);
        }
        catch (Exception ex)
        {
            AppLog.Warning($"Could not save Codex quota cache: {ex.Message}");
        }
    }

    private static string NormalizeKey(string email) => email.Trim().ToLowerInvariant();

    private sealed class CachedEntry
    {
        public string? AccountEmail { get; set; }
        public string? PlanType { get; set; }
        public DateTimeOffset UpdatedAt { get; set; }
        public QuotaWindow? FiveHour { get; set; }
        public QuotaWindow? Weekly { get; set; }

        public static CachedEntry FromSnapshot(CodexAccountUsageSnapshot s, string? email) => new()
        {
            AccountEmail = string.IsNullOrWhiteSpace(email) ? s.AccountEmail : email.Trim(),
            PlanType = s.PlanType,
            UpdatedAt = s.UpdatedAt,
            FiveHour = s.FiveHour,
            Weekly = s.Weekly
        };

        public CodexAccountUsageSnapshot ToSnapshot() => new(
            FiveHour,
            Weekly,
            UpdatedAt,
            Error: null,
            AccountEmail: AccountEmail,
            PlanType: PlanType,
            IsCached: true);
    }
}
