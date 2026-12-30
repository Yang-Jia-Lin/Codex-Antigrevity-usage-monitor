using System.Text.Json;
using System.Text.Json.Serialization;
using CodexUsageMonitor.Models;

namespace CodexUsageMonitor.Services;

public enum SettingsLoadStatus
{
    Loaded,
    CreatedDefaults,
    RecoveredFromBackup,
    DefaultsAfterCorruption
}

public sealed record SettingsLoadResult(
    AppSettings Settings,
    SettingsLoadStatus Status,
    string? Detail = null);

public static class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new PanelIdJsonConverter(), new JsonStringEnumConverter() }
    };

    public static string SettingsDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AIUsageMonitor");

    public static string SettingsPath => Path.Combine(SettingsDirectory, "settings.json");

    public static string BackupPath => Path.Combine(SettingsDirectory, "settings.json.bak");

    public static AppSettings Load() => LoadWithResult().Settings;

    public static SettingsLoadResult LoadWithResult() =>
        LoadFromDirectory(SettingsDirectory);

    internal static SettingsLoadResult LoadFromDirectory(string directory)
    {
        string settingsPath = Path.Combine(directory, "settings.json");
        string backupPath = Path.Combine(directory, "settings.json.bak");

        if (!File.Exists(settingsPath))
        {
            bool backupExists = File.Exists(backupPath);
            if (TryRead(backupPath, out AppSettings? backupSettings, out Exception? backupError))
            {
                string? restoreError = TryRestoreBackup(backupPath, settingsPath);
                return new SettingsLoadResult(
                    backupSettings!,
                    SettingsLoadStatus.RecoveredFromBackup,
                    restoreError);
            }

            return new SettingsLoadResult(
                new AppSettings(),
                backupExists
                    ? SettingsLoadStatus.DefaultsAfterCorruption
                    : SettingsLoadStatus.CreatedDefaults,
                backupError?.Message);
        }

        if (TryRead(settingsPath, out AppSettings? settings, out Exception? settingsError))
            return new SettingsLoadResult(settings!, SettingsLoadStatus.Loaded);

        if (TryRead(backupPath, out AppSettings? recovered, out Exception? backupReadError))
        {
            string? restoreError = TryRestoreBackup(backupPath, settingsPath);
            string detail = string.Join(
                Environment.NewLine,
                new[] { settingsError?.Message, restoreError }
                    .Where(value => !string.IsNullOrWhiteSpace(value)));
            return new SettingsLoadResult(
                recovered!,
                SettingsLoadStatus.RecoveredFromBackup,
                string.IsNullOrWhiteSpace(detail) ? null : detail);
        }

        string failureDetail = string.Join(
            Environment.NewLine,
            new[] { settingsError?.Message, backupReadError?.Message }
                .Where(value => !string.IsNullOrWhiteSpace(value)));
        return new SettingsLoadResult(
            new AppSettings(),
            SettingsLoadStatus.DefaultsAfterCorruption,
            string.IsNullOrWhiteSpace(failureDetail) ? null : failureDetail);
    }

    public static void Save(AppSettings settings) =>
        SaveToDirectory(settings, SettingsDirectory);

    internal static void SaveToDirectory(AppSettings settings, string directory)
    {
        Directory.CreateDirectory(directory);
        settings.SettingsVersion = AppSettings.CurrentSettingsVersion;
        settings.PanelOrder = AppSettings.NormalizePanelOrder(settings.PanelOrder);
        settings.GroupOrder = AppSettings.NormalizeGroupOrder(settings.GroupOrder);
        settings.ItemOrder = AppSettings.NormalizeItemOrder(settings.ItemOrder);
        settings.CompactBarStyle = AppSettings.NormalizeStyle(settings.CompactBarStyle);
        settings.NormalizeActivityPanel();

        string settingsPath = Path.Combine(directory, "settings.json");
        string backupPath = Path.Combine(directory, "settings.json.bak");
        string token = Guid.NewGuid().ToString("N");
        string temporaryPath = Path.Combine(directory, $"settings.{token}.tmp");
        string replacementBackupPath = Path.Combine(directory, $"settings.{token}.bak.tmp");

        try
        {
            byte[] json = JsonSerializer.SerializeToUtf8Bytes(settings, JsonOptions);
            using (var stream = new FileStream(
                       temporaryPath,
                       FileMode.CreateNew,
                       FileAccess.Write,
                       FileShare.None,
                       bufferSize: 4096,
                       FileOptions.WriteThrough))
            {
                stream.Write(json);
                stream.Flush(flushToDisk: true);
            }

            if (!TryRead(temporaryPath, out _, out Exception? validationError))
                throw new InvalidDataException(
                    "The temporary settings file could not be validated.",
                    validationError);

            if (!File.Exists(settingsPath))
            {
                File.Move(temporaryPath, settingsPath);
                return;
            }

            if (TryRead(settingsPath, out _, out _))
            {
                File.Replace(
                    temporaryPath,
                    settingsPath,
                    replacementBackupPath,
                    ignoreMetadataErrors: true);
                File.Move(replacementBackupPath, backupPath, overwrite: true);
                return;
            }

            PreserveCorruptFile(settingsPath);
            File.Move(temporaryPath, settingsPath, overwrite: true);
        }
        finally
        {
            TryDelete(temporaryPath);
            TryDelete(replacementBackupPath);
        }
    }

    private static bool TryRead(
        string path,
        out AppSettings? settings,
        out Exception? error)
    {
        settings = null;
        error = null;
        if (!File.Exists(path))
            return false;

        try
        {
            settings = JsonSerializer.Deserialize<AppSettings>(
                           File.ReadAllText(path),
                           JsonOptions)
                       ?? throw new InvalidDataException("The settings file is empty.");
            Normalize(settings);
            return true;
        }
        catch (Exception exception)
        {
            error = exception;
            return false;
        }
    }

    private static void Normalize(AppSettings settings)
    {
        int storedVersion = settings.SettingsVersion;
        if (settings.SettingsVersion > AppSettings.CurrentSettingsVersion)
        {
            throw new NotSupportedException(
                $"Settings version {settings.SettingsVersion} is newer than supported version "
                + $"{AppSettings.CurrentSettingsVersion}.");
        }

        if (storedVersion < 3)
            settings.TransparentBackground = HasZeroAlpha(settings.BackgroundColor);
        if (storedVersion < 4 && settings.ActivityPanelPosition == 3)
            settings.ActivityPanelPosition = AppSettings.GridColumnCount;
        settings.SettingsVersion = AppSettings.CurrentSettingsVersion;
        settings.PanelOrder = AppSettings.NormalizePanelOrder(settings.PanelOrder);
        settings.GroupOrder = AppSettings.NormalizeGroupOrder(settings.GroupOrder);
        settings.ItemOrder = AppSettings.NormalizeItemOrder(settings.ItemOrder);
        settings.CompactBarStyle = AppSettings.NormalizeStyle(settings.CompactBarStyle);
        settings.NormalizeActivityPanel();
        settings.QuotaNotificationPercent = Math.Clamp(settings.QuotaNotificationPercent, 1, 99);
        settings.FiveHourNotificationPercent = settings.NotificationPercent(PanelId.FiveHour);
        settings.WeeklyNotificationPercent = settings.NotificationPercent(PanelId.Weekly);
        settings.FiveHourAlert ??= new();
        settings.WeeklyAlert ??= new();
        if (string.IsNullOrWhiteSpace(settings.AgyExecutable))
            settings.AgyExecutable = "agy";
        if (storedVersion < 5)
        {
            settings.EnableCodex = true;
            settings.EnableAntigravity = true;
            settings.ShowAntigravityGemini = true;
            settings.ShowAntigravityClaude = true;
            settings.EnableClaudeCode = false;
            settings.EnableSystemMetrics = false;
            settings.LayoutMode = BarLayoutMode.TwoRowGrouped;
            settings.GlobalPresentation = settings.FiveHour?.Presentation ?? MetricPresentation.PercentAndBar;
        }
        settings.CodexAccount1 ??= new CodexAccountConfig { Label = "主号", Enabled = true };
        settings.CodexAccount1.Enabled = true;
        settings.CodexAccount2 ??= new CodexAccountConfig { Label = "小号", Enabled = false };
        if (storedVersion < 7)
        {
            var gList = settings.GroupOrder.Where(g => g != DisplayGroupId.Codex2).ToList();
            int codexIdx = gList.IndexOf(DisplayGroupId.Codex);
            gList.Insert(codexIdx >= 0 ? codexIdx + 1 : 0, DisplayGroupId.Codex2);
            int gemIdx = gList.IndexOf(DisplayGroupId.Gemini);
            if (gemIdx >= 0 && gList.Remove(DisplayGroupId.Gemini2))
                gList.Insert(gemIdx + 1, DisplayGroupId.Gemini2);
            settings.GroupOrder = gList.ToArray();

            var iList = settings.ItemOrder.Where(i => i is not (DisplayItemId.Codex2FiveHour or DisplayItemId.Codex2Weekly)).ToList();
            int codexWIdx = iList.IndexOf(DisplayItemId.CodexWeekly);
            int insertAt = codexWIdx >= 0 ? codexWIdx + 1 : 0;
            iList.Insert(insertAt, DisplayItemId.Codex2FiveHour);
            iList.Insert(insertAt + 1, DisplayItemId.Codex2Weekly);
            settings.ItemOrder = iList.ToArray();
        }
        settings.AntigravityAccount1 ??= new AntigravityAccountConfig
        {
            Label = "账号 1",
            Enabled = true,
            ShowGemini = settings.ShowAntigravityGemini,
            ShowClaude = settings.ShowAntigravityClaude
        };
        settings.AntigravityAccount2 ??= new AntigravityAccountConfig
        {
            Label = "账号 2",
            Enabled = false,
            ShowGemini = true,
            ShowClaude = false
        };
        if (storedVersion < 6)
        {
            settings.AntigravityAccount1.Enabled = true;
            settings.AntigravityAccount1.ShowGemini = settings.ShowAntigravityGemini;
            settings.AntigravityAccount1.ShowClaude = settings.ShowAntigravityClaude;
        }
        else
        {
            settings.ShowAntigravityGemini = settings.AntigravityAccount1.ShowGemini;
            settings.ShowAntigravityClaude = settings.AntigravityAccount1.ShowClaude;
        }
        NormalizeAppearance(settings);
        settings.CompactBarScalePercent = Math.Clamp(settings.CompactBarScalePercent, 50, 200);
        settings.FiveHour ??= new MetricSettings();
        settings.Weekly ??= new MetricSettings { FillColor = "#77A8FF" };
        settings.Codex2FiveHour ??= new MetricSettings { FillColor = "#2DD4BF" };
        settings.Codex2Weekly ??= new MetricSettings { FillColor = "#60A5FA" };
        settings.GeminiFiveHour ??= new MetricSettings { FillColor = "#5AA9FF" };
        settings.GeminiWeekly ??= new MetricSettings { FillColor = "#A68BFF" };
        settings.ClaudeFiveHour ??= new MetricSettings { FillColor = "#E58E65" };
        settings.ClaudeWeekly ??= new MetricSettings { FillColor = "#F2C66D" };
        settings.Gemini2FiveHour ??= new MetricSettings { FillColor = "#38BDF8" };
        settings.Gemini2Weekly ??= new MetricSettings { FillColor = "#818CF8" };
        settings.Claude2FiveHour ??= new MetricSettings { FillColor = "#FB7185" };
        settings.Claude2Weekly ??= new MetricSettings { FillColor = "#FBBF24" };
        settings.ClaudeCodeFiveHour ??= new MetricSettings { FillColor = "#DF7C5B" };
        settings.ClaudeCodeWeekly ??= new MetricSettings { FillColor = "#C992F6" };
        settings.Cpu ??= new MetricSettings { FillColor = "#4CC9B0" };
        settings.Memory ??= new MetricSettings { FillColor = "#F5A962" };
        NormalizePreset(settings.Preset1, storedVersion);
        NormalizePreset(settings.Preset2, storedVersion);
        NormalizePreset(settings.Preset3, storedVersion);
    }

    private static void NormalizePreset(CompactBarPreset? preset, int storedVersion)
    {
        if (preset is null)
            return;
        if (storedVersion < 3)
            preset.TransparentBackground = HasZeroAlpha(preset.BackgroundColor);
        if (storedVersion < 4 && preset.ActivityPanelPosition == 3)
            preset.ActivityPanelPosition = AppSettings.GridColumnCount;
        preset.Style = AppSettings.NormalizeStyle(preset.Style);
        preset.PanelOrder = AppSettings.NormalizePanelOrder(preset.PanelOrder);
        preset.ActivityPanelPosition = AppSettings.NormalizeActivityPanelPosition(
            preset.Style, preset.ActivityPanelPosition);
        preset.ActivityDotPositionPercent = Math.Clamp(preset.ActivityDotPositionPercent, 0, 100);
        NormalizeAppearance(preset);
        preset.ScalePercent = Math.Clamp(preset.ScalePercent, 50, 200);
        preset.FiveHour ??= new MetricSettings();
        preset.Weekly ??= new MetricSettings { FillColor = "#77A8FF" };
        preset.GeminiFiveHour ??= new MetricSettings { FillColor = "#5AA9FF" };
        preset.GeminiWeekly ??= new MetricSettings { FillColor = "#A68BFF" };
        preset.ClaudeFiveHour ??= new MetricSettings { FillColor = "#E58E65" };
        preset.ClaudeWeekly ??= new MetricSettings { FillColor = "#F2C66D" };
    }

    private static bool HasZeroAlpha(string? color) =>
        color?.Length == 9 && color.StartsWith("#00", StringComparison.OrdinalIgnoreCase);

    private static void NormalizeAppearance(AppSettings settings)
    {
        if (!Enum.IsDefined(settings.CodexPalette))
            settings.CodexPalette = CodexPalette.Codex;
        if (settings.ThemeVariant == ThemeVariant.CodexDark)
        {
            settings.CodexPalette = CodexPalette.Codex;
            settings.ThemeVariant = ThemeVariant.Dark;
        }
        else if (settings.ThemeVariant == ThemeVariant.CodexLight)
        {
            settings.CodexPalette = CodexPalette.Codex;
            settings.ThemeVariant = ThemeVariant.Light;
        }
        else if (settings.ThemeVariant is not ThemeVariant.Dark and not ThemeVariant.Light)
        {
            settings.ThemeVariant = ThemeVariant.Dark;
        }

        if (!CompactBarPaletteCatalog.Supports(settings.CodexPalette, settings.ThemeVariant))
            settings.ThemeVariant = CompactBarPaletteCatalog.DefaultVariant(settings.CodexPalette);
    }

    private static void NormalizeAppearance(CompactBarPreset preset)
    {
        if (!Enum.IsDefined(preset.CodexPalette))
            preset.CodexPalette = CodexPalette.Codex;
        if (preset.ThemeVariant == ThemeVariant.CodexDark)
        {
            preset.CodexPalette = CodexPalette.Codex;
            preset.ThemeVariant = ThemeVariant.Dark;
        }
        else if (preset.ThemeVariant == ThemeVariant.CodexLight)
        {
            preset.CodexPalette = CodexPalette.Codex;
            preset.ThemeVariant = ThemeVariant.Light;
        }
        else if (preset.ThemeVariant is not ThemeVariant.Dark and not ThemeVariant.Light)
        {
            preset.ThemeVariant = ThemeVariant.Dark;
        }

        if (!CompactBarPaletteCatalog.Supports(preset.CodexPalette, preset.ThemeVariant))
            preset.ThemeVariant = CompactBarPaletteCatalog.DefaultVariant(preset.CodexPalette);
    }

    private static string? TryRestoreBackup(string backupPath, string settingsPath)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(settingsPath)!);
            string temporaryPath = settingsPath + "." + Guid.NewGuid().ToString("N") + ".restore.tmp";
            try
            {
                File.Copy(backupPath, temporaryPath);
                if (!TryRead(temporaryPath, out _, out Exception? validationError))
                    throw new InvalidDataException("The settings backup is invalid.", validationError);
                File.Move(temporaryPath, settingsPath, overwrite: true);
            }
            finally
            {
                TryDelete(temporaryPath);
            }
            return null;
        }
        catch (Exception exception)
        {
            return exception.Message;
        }
    }

    private static void PreserveCorruptFile(string path)
    {
        string preservedPath = path + ".corrupt-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss")
                               + "-" + Guid.NewGuid().ToString("N")[..8];
        File.Move(path, preservedPath);
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // Cleanup is best effort; the validated primary or backup remains authoritative.
        }
    }
}
