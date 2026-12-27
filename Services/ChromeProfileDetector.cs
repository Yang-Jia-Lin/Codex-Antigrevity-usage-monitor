using System.Diagnostics;
using System.Text.Json;

namespace CodexUsageMonitor.Services;

public sealed record ChromeProfileInfo(string Directory, string DisplayName, string Email)
{
    public string FriendlyLabel =>
        string.IsNullOrWhiteSpace(Email)
            ? $"{DisplayName} ({Directory})"
            : $"{DisplayName} · {Email} ({Directory})";
}

internal static class ChromeProfileDetector
{
    public static IReadOnlyList<ChromeProfileInfo> DetectProfiles()
    {
        var results = new List<ChromeProfileInfo>();
        try
        {
            string localState = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Google", "Chrome", "User Data", "Local State");
            if (!File.Exists(localState))
                return results;

            using var stream = new FileStream(localState, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using JsonDocument doc = JsonDocument.Parse(stream);
            if (!doc.RootElement.TryGetProperty("profile", out JsonElement profileEl)
                || !profileEl.TryGetProperty("info_cache", out JsonElement cacheEl)
                || cacheEl.ValueKind != JsonValueKind.Object)
            {
                return results;
            }

            foreach (JsonProperty entry in cacheEl.EnumerateObject())
            {
                string dir = entry.Name;
                string name = entry.Value.TryGetProperty("name", out JsonElement nameEl)
                    ? nameEl.GetString() ?? dir
                    : dir;
                string email = entry.Value.TryGetProperty("user_name", out JsonElement userEl)
                    ? userEl.GetString() ?? ""
                    : "";
                results.Add(new ChromeProfileInfo(dir, name, email));
            }
        }
        catch (Exception ex)
        {
            AppLog.Warning($"Could not read Chrome profiles: {ex.Message}");
        }

        return results;
    }

    public static string? FindChromeExecutable()
    {
        string[] candidates =
        [
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Google", "Chrome", "Application", "chrome.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Google", "Chrome", "Application", "chrome.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Google", "Chrome", "Application", "chrome.exe")
        ];
        return candidates.FirstOrDefault(File.Exists);
    }

    public static bool OpenUrlInProfile(string url, string? profileDir)
    {
        try
        {
            string? chrome = FindChromeExecutable();
            if (!string.IsNullOrWhiteSpace(chrome) && !string.IsNullOrWhiteSpace(profileDir))
            {
                var psi = new ProcessStartInfo
                {
                    FileName = chrome,
                    UseShellExecute = false
                };
                psi.ArgumentList.Add($"--profile-directory={profileDir.Trim()}");
                psi.ArgumentList.Add(url);
                Process.Start(psi);
                return true;
            }

            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Warning($"Failed to launch Chrome for OAuth URL: {ex.Message}");
            return false;
        }
    }
}
