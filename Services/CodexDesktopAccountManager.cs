using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using CodexUsageMonitor.Models;

namespace CodexUsageMonitor.Services;

public sealed record CodexDesktopSlotInfo(
    bool HasSnapshot,
    string? Email,
    string? PlanType,
    DateTimeOffset? SavedAt);

public sealed record CodexDesktopVaultStatus(
    CodexDesktopSlotInfo Slot1,
    CodexDesktopSlotInfo Slot2,
    int? LastActiveSlot);

public sealed record CodexDesktopSwitchResult(
    bool Success,
    string Message,
    bool NeedsBind = false,
    bool Relaunched = false);

internal sealed class CodexDesktopAccountManager
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private static readonly string[] DesktopProcessNames =
    [
        "ChatGPT",
        "codex",
        "codex-code-mode-host"
    ];

    private readonly string _vaultDirectory;
    private readonly string _desktopCodexHome;
    private readonly object _lock = new();

    public CodexDesktopAccountManager(string? vaultDirectory = null, string? desktopCodexHome = null)
    {
        _vaultDirectory = string.IsNullOrWhiteSpace(vaultDirectory)
            ? Path.Combine(SettingsStore.SettingsDirectory, "codex-desktop-vault")
            : vaultDirectory.Trim();
        _desktopCodexHome = string.IsNullOrWhiteSpace(desktopCodexHome)
            ? CodexAccountConfig.DefaultSystemCodexHome()
            : desktopCodexHome.Trim();
    }

    public string DesktopCodexHome => _desktopCodexHome;
    public string DesktopAuthPath => Path.Combine(_desktopCodexHome, "auth.json");
    private string VaultMetadataPath => Path.Combine(_vaultDirectory, "vault.json");
    private string SlotAuthPath(int slot) => Path.Combine(_vaultDirectory, slot == 2 ? "slot2.auth.json" : "slot1.auth.json");

    public bool HasDesktopCredentials()
    {
        try { return File.Exists(DesktopAuthPath); }
        catch { return false; }
    }

    public CodexDesktopVaultStatus GetVaultStatus()
    {
        lock (_lock)
        {
            VaultMetadata meta = LoadMetadataLocked();
            var slot1 = new CodexDesktopSlotInfo(
                File.Exists(SlotAuthPath(1)),
                meta.Slot1Email,
                meta.Slot1PlanType,
                meta.Slot1SavedAt);
            var slot2 = new CodexDesktopSlotInfo(
                File.Exists(SlotAuthPath(2)),
                meta.Slot2Email,
                meta.Slot2PlanType,
                meta.Slot2SavedAt);
            return new CodexDesktopVaultStatus(slot1, slot2, meta.LastActiveSlot);
        }
    }

    public int? FindMatchingSlot(string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
            return null;
        string normalized = email.Trim();
        lock (_lock)
        {
            VaultMetadata meta = LoadMetadataLocked();
            if (!string.IsNullOrWhiteSpace(meta.Slot1Email)
                && string.Equals(normalized, meta.Slot1Email.Trim(), StringComparison.OrdinalIgnoreCase))
                return 1;
            if (!string.IsNullOrWhiteSpace(meta.Slot2Email)
                && string.Equals(normalized, meta.Slot2Email.Trim(), StringComparison.OrdinalIgnoreCase))
                return 2;
            return null;
        }
    }

    public CodexDesktopSwitchResult CaptureCurrentDesktopToSlot(int slot, string? email, string? planType)
    {
        if (slot is not (1 or 2))
            return new CodexDesktopSwitchResult(false, $"无效的桌面槽位：{slot}。");

        lock (_lock)
        {
            if (!File.Exists(DesktopAuthPath))
                return new CodexDesktopSwitchResult(false, "未检测到 ~/.codex/auth.json，请先登录 Codex 桌面端。");

            try
            {
                Directory.CreateDirectory(_vaultDirectory);
                CopyFileAtomic(DesktopAuthPath, SlotAuthPath(slot));

                VaultMetadata meta = LoadMetadataLocked();
                DateTimeOffset now = DateTimeOffset.Now;
                string? cleanEmail = string.IsNullOrWhiteSpace(email) ? null : email.Trim();
                string? cleanPlan = string.IsNullOrWhiteSpace(planType) ? null : planType.Trim();

                if (slot == 1)
                {
                    meta.Slot1Email = cleanEmail ?? meta.Slot1Email;
                    meta.Slot1PlanType = cleanPlan ?? meta.Slot1PlanType;
                    meta.Slot1SavedAt = now;
                }
                else
                {
                    meta.Slot2Email = cleanEmail ?? meta.Slot2Email;
                    meta.Slot2PlanType = cleanPlan ?? meta.Slot2PlanType;
                    meta.Slot2SavedAt = now;
                }
                meta.LastActiveSlot = slot;
                SaveMetadataLocked(meta);

                string label = cleanEmail ?? $"槽位 {slot}";
                AppLog.Info($"Saved Codex desktop auth snapshot to slot {slot}.");
                return new CodexDesktopSwitchResult(true, $"已将当前桌面端登录（{label}）保存到桌面槽位 {slot}。");
            }
            catch (Exception ex)
            {
                AppLog.Error($"Failed to capture desktop auth snapshot for slot {slot}.", ex);
                return new CodexDesktopSwitchResult(false, $"保存桌面端快照失败：{ex.Message}");
            }
        }
    }

    public void SaveBackCurrentDesktopIfKnown(string? currentDesktopEmail, string? currentDesktopPlan)
    {
        lock (_lock)
        {
            if (!File.Exists(DesktopAuthPath))
                return;

            VaultMetadata meta = LoadMetadataLocked();
            int? outgoingSlot = null;
            if (!string.IsNullOrWhiteSpace(currentDesktopEmail))
            {
                string norm = currentDesktopEmail.Trim();
                if (!string.IsNullOrWhiteSpace(meta.Slot1Email)
                    && string.Equals(norm, meta.Slot1Email.Trim(), StringComparison.OrdinalIgnoreCase))
                    outgoingSlot = 1;
                else if (!string.IsNullOrWhiteSpace(meta.Slot2Email)
                    && string.Equals(norm, meta.Slot2Email.Trim(), StringComparison.OrdinalIgnoreCase))
                    outgoingSlot = 2;
            }
            else if (meta.LastActiveSlot is 1 or 2 && File.Exists(SlotAuthPath(meta.LastActiveSlot.Value)))
            {
                outgoingSlot = meta.LastActiveSlot.Value;
            }

            if (outgoingSlot is not (1 or 2))
                return;

            try
            {
                Directory.CreateDirectory(_vaultDirectory);
                CopyFileAtomic(DesktopAuthPath, SlotAuthPath(outgoingSlot.Value));
                if (outgoingSlot == 1)
                {
                    if (!string.IsNullOrWhiteSpace(currentDesktopPlan))
                        meta.Slot1PlanType = currentDesktopPlan.Trim();
                    meta.Slot1SavedAt = DateTimeOffset.Now;
                }
                else
                {
                    if (!string.IsNullOrWhiteSpace(currentDesktopPlan))
                        meta.Slot2PlanType = currentDesktopPlan.Trim();
                    meta.Slot2SavedAt = DateTimeOffset.Now;
                }
                SaveMetadataLocked(meta);
                AppLog.Info($"Saved back rotated desktop auth snapshot to slot {outgoingSlot.Value}.");
            }
            catch (Exception ex)
            {
                AppLog.Warning($"Could not save back desktop auth snapshot for slot {outgoingSlot.Value}: {ex.Message}");
            }
        }
    }

    public CodexDesktopSwitchResult SwapAuthToSlot(int targetSlot, string? currentDesktopEmail, string? currentDesktopPlan)
    {
        if (targetSlot is not (1 or 2))
            return new CodexDesktopSwitchResult(false, $"无效的桌面槽位：{targetSlot}。");

        lock (_lock)
        {
            string targetSnapshot = SlotAuthPath(targetSlot);
            if (!File.Exists(targetSnapshot))
                return new CodexDesktopSwitchResult(false, $"桌面槽位 {targetSlot} 尚未绑定，请先登录并绑定。", NeedsBind: true);

            try
            {
                // Preserve any refresh token rotated by the Desktop App for the outgoing account
                SaveBackCurrentDesktopIfKnown(currentDesktopEmail, currentDesktopPlan);

                Directory.CreateDirectory(_desktopCodexHome);
                CopyFileAtomic(targetSnapshot, DesktopAuthPath);

                VaultMetadata meta = LoadMetadataLocked();
                meta.LastActiveSlot = targetSlot;
                SaveMetadataLocked(meta);

                string? targetEmail = targetSlot == 2 ? meta.Slot2Email : meta.Slot1Email;
                string label = !string.IsNullOrWhiteSpace(targetEmail) ? targetEmail : $"槽位 {targetSlot}";
                AppLog.Info($"Swapped Codex desktop auth to slot {targetSlot}.");
                return new CodexDesktopSwitchResult(true, $"已切换桌面端身份至 {label}。");
            }
            catch (Exception ex)
            {
                AppLog.Error($"Failed to swap desktop auth to slot {targetSlot}.", ex);
                return new CodexDesktopSwitchResult(false, $"切换桌面端凭证失败：{ex.Message}");
            }
        }
    }

    public async Task<CodexDesktopSwitchResult> SwitchDesktopToSlotAsync(
        int targetSlot,
        string? currentDesktopEmail,
        string? currentDesktopPlan,
        Action<string>? onStatus,
        CancellationToken cancellationToken)
    {
        CodexDesktopVaultStatus status = GetVaultStatus();
        CodexDesktopSlotInfo targetInfo = targetSlot == 2 ? status.Slot2 : status.Slot1;
        if (!targetInfo.HasSnapshot)
            return new CodexDesktopSwitchResult(false, $"桌面槽位 {targetSlot} 尚未绑定，请先登录并绑定。", NeedsBind: true);

        onStatus?.Invoke("正在优雅关闭 Codex 桌面端并等待数据落盘…");
        var (wasRunning, closedCount) = await CloseDesktopAppCleanlyAsync(cancellationToken).ConfigureAwait(false);
        AppLog.Info($"Codex desktop close step done (wasRunning={wasRunning}, closedCount={closedCount}).");

        onStatus?.Invoke("正在回存当前账号凭证并切换桌面端身份…");
        CodexDesktopSwitchResult swap = SwapAuthToSlot(targetSlot, currentDesktopEmail, currentDesktopPlan);
        if (!swap.Success)
            return swap;

        onStatus?.Invoke("正在重新启动 Codex 桌面端…");
        bool relaunched = LaunchDesktopApp();
        string suffix = relaunched ? "，桌面端已重新启动。" : "（请手动重新打开 Codex 桌面端）。";
        return new CodexDesktopSwitchResult(true, swap.Message.TrimEnd('。') + suffix, NeedsBind: false, Relaunched: relaunched);
    }

    internal static bool IsDesktopAppProcess(
        int pid,
        int parentPid,
        string processName,
        string? executablePath,
        int currentMonitorPid,
        IReadOnlySet<int> desktopChatGptPids)
    {
        if (pid == currentMonitorPid)
            return false;

        string name = NormalizeProcessName(processName);
        if (!DesktopProcessNames.Contains(name, StringComparer.OrdinalIgnoreCase))
            return false;

        bool isStoreOpenAiCodex = !string.IsNullOrWhiteSpace(executablePath)
            && executablePath.Contains(@"\WindowsApps\OpenAI.Codex", StringComparison.OrdinalIgnoreCase);

        // AIUsageMonitor never runs ChatGPT.exe as a monitor daemon.
        // Always include Store OpenAI.Codex ChatGPT.exe even if previously spawned by AIUsageMonitor.
        if (string.Equals(name, "ChatGPT", StringComparison.OrdinalIgnoreCase) && isStoreOpenAiCodex)
            return true;

        // Never touch AIUsageMonitor's own monitoring codex.exe child daemons.
        if (parentPid == currentMonitorPid)
            return false;

        if (isStoreOpenAiCodex)
            return true;

        return desktopChatGptPids.Contains(parentPid);
    }

    internal static IReadOnlyList<ProcessEntry> FindRunningDesktopAppProcesses(int currentMonitorPid)
    {
        List<ProcessEntry> snapshot = EnumerateProcessSnapshots();
        var desktopChatGptPids = new HashSet<int>();
        foreach (ProcessEntry entry in snapshot)
        {
            if (entry.Pid == currentMonitorPid)
                continue;
            if (string.Equals(NormalizeProcessName(entry.Name), "ChatGPT", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(entry.ExecutablePath)
                && entry.ExecutablePath.Contains(@"\WindowsApps\OpenAI.Codex", StringComparison.OrdinalIgnoreCase))
            {
                desktopChatGptPids.Add(entry.Pid);
            }
        }

        // Include nested ChatGPT child processes as desktop owners too
        bool added;
        do
        {
            added = false;
            foreach (ProcessEntry entry in snapshot)
            {
                if (entry.Pid == currentMonitorPid)
                    continue;
                if (string.Equals(NormalizeProcessName(entry.Name), "ChatGPT", StringComparison.OrdinalIgnoreCase)
                    && desktopChatGptPids.Contains(entry.ParentPid)
                    && desktopChatGptPids.Add(entry.Pid))
                {
                    added = true;
                }
            }
        } while (added);

        return snapshot
            .Where(entry => IsDesktopAppProcess(
                entry.Pid, entry.ParentPid, entry.Name, entry.ExecutablePath, currentMonitorPid, desktopChatGptPids))
            .ToList();
    }

    public async Task<(bool WasRunning, int ClosedCount)> CloseDesktopAppCleanlyAsync(CancellationToken cancellationToken)
    {
        int myPid = Environment.ProcessId;
        IReadOnlyList<ProcessEntry> initial = FindRunningDesktopAppProcesses(myPid);
        if (initial.Count == 0)
            return (false, 0);

        // Step A: Politely ask top-level ChatGPT windows to close so Electron & SQLite WAL flush cleanly
        foreach (ProcessEntry entry in initial.Where(e =>
                     string.Equals(NormalizeProcessName(e.Name), "ChatGPT", StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                using Process proc = Process.GetProcessById(entry.Pid);
                if (proc.MainWindowHandle != IntPtr.Zero)
                    proc.CloseMainWindow();
            }
            catch { }
        }

        // Step B: Wait up to 5 seconds for graceful shutdown
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline && !cancellationToken.IsCancellationRequested)
        {
            await Task.Delay(250, cancellationToken).ConfigureAwait(false);
            if (FindRunningDesktopAppProcesses(myPid).Count == 0)
                return (true, initial.Count);
        }

        // Step C: Force-terminate ONLY lingering Codex Desktop App processes
        IReadOnlyList<ProcessEntry> remaining = FindRunningDesktopAppProcesses(myPid);
        foreach (ProcessEntry entry in remaining)
        {
            try
            {
                using Process proc = Process.GetProcessById(entry.Pid);
                proc.Kill(entireProcessTree: false);
            }
            catch { }
        }

        // Poll up to 3 seconds until all desktop processes actually exit to prevent launch races
        if (remaining.Count > 0)
        {
            var exitDeadline = DateTime.UtcNow.AddSeconds(3);
            while (DateTime.UtcNow < exitDeadline && !cancellationToken.IsCancellationRequested)
            {
                await Task.Delay(200, cancellationToken).ConfigureAwait(false);
                if (FindRunningDesktopAppProcesses(myPid).Count == 0)
                    break;
            }
        }

        return (true, initial.Count);
    }

    public bool LaunchDesktopApp()
    {
        // Primary: official Windows Shell MSIX activation matching Start Menu and Toast Notifications
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = @"shell:AppsFolder\OpenAI.Codex_2p2nqsd0c76g0!App",
                UseShellExecute = true
            });
            AppLog.Info("Launched Codex Desktop App via shell:AppsFolder MSIX activation.");
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Warning($"Could not launch via shell:AppsFolder: {ex.Message}");
        }

        // Fallback: direct app execution alias
        try
        {
            string alias = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Microsoft", "WindowsApps", "chatgpt-desktop.exe");
            if (File.Exists(alias))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = alias,
                    UseShellExecute = true
                });
                AppLog.Info("Launched Codex Desktop App via chatgpt-desktop.exe alias fallback.");
                return true;
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("Failed to relaunch Codex Desktop App.", ex);
        }

        return false;
    }

    private VaultMetadata LoadMetadataLocked()
    {
        try
        {
            if (!File.Exists(VaultMetadataPath))
                return new VaultMetadata();
            string raw = File.ReadAllText(VaultMetadataPath);
            return JsonSerializer.Deserialize<VaultMetadata>(raw, JsonOptions) ?? new VaultMetadata();
        }
        catch (Exception ex)
        {
            AppLog.Warning($"Could not read Codex desktop vault metadata: {ex.Message}");
            return new VaultMetadata();
        }
    }

    private void SaveMetadataLocked(VaultMetadata metadata)
    {
        Directory.CreateDirectory(_vaultDirectory);
        string tmp = VaultMetadataPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(metadata, JsonOptions));
        File.Move(tmp, VaultMetadataPath, overwrite: true);
    }

    private static void CopyFileAtomic(string sourcePath, string destinationPath)
    {
        string? dir = Path.GetDirectoryName(destinationPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        string tmp = destinationPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.Copy(sourcePath, tmp, overwrite: true);
        File.Move(tmp, destinationPath, overwrite: true);
    }

    private static string NormalizeProcessName(string name) =>
        name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;

    internal sealed record ProcessEntry(int Pid, int ParentPid, string Name, string? ExecutablePath);

    private static List<ProcessEntry> EnumerateProcessSnapshots()
    {
        var list = new List<ProcessEntry>();
        IntPtr snap = CreateToolhelp32Snapshot(Th32csSnapProcess, 0);
        if (snap == IntPtr.Zero || snap == InvalidHandleValue)
            return list;

        try
        {
            var entry = new PROCESSENTRY32W { dwSize = (uint)Marshal.SizeOf<PROCESSENTRY32W>() };
            if (!Process32FirstW(snap, ref entry))
                return list;

            do
            {
                string name = entry.szExeFile ?? "";
                string normalized = NormalizeProcessName(name);
                string? exePath = null;
                if (DesktopProcessNames.Contains(normalized, StringComparer.OrdinalIgnoreCase))
                    exePath = TryQueryProcessPath((int)entry.th32ProcessID);
                list.Add(new ProcessEntry((int)entry.th32ProcessID, (int)entry.th32ParentProcessID, name, exePath));
            } while (Process32NextW(snap, ref entry));
        }
        finally
        {
            CloseHandle(snap);
        }
        return list;
    }

    private static string? TryQueryProcessPath(int pid)
    {
        IntPtr handle = OpenProcess(ProcessQueryLimitedInformation, false, (uint)pid);
        if (handle == IntPtr.Zero)
            return null;
        try
        {
            var sb = new StringBuilder(1024);
            int capacity = sb.Capacity;
            return QueryFullProcessImageNameW(handle, 0, sb, ref capacity) ? sb.ToString() : null;
        }
        catch
        {
            return null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private sealed class VaultMetadata
    {
        public string? Slot1Email { get; set; }
        public string? Slot1PlanType { get; set; }
        public DateTimeOffset? Slot1SavedAt { get; set; }
        public string? Slot2Email { get; set; }
        public string? Slot2PlanType { get; set; }
        public DateTimeOffset? Slot2SavedAt { get; set; }
        public int? LastActiveSlot { get; set; }
    }

    private const uint Th32csSnapProcess = 0x00000002;
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private static readonly IntPtr InvalidHandleValue = new(-1);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PROCESSENTRY32W
    {
        public uint dwSize;
        public uint cntUsage;
        public uint th32ProcessID;
        public IntPtr th32DefaultHeapID;
        public uint th32ModuleID;
        public uint cntThreads;
        public uint th32ParentProcessID;
        public int pcPriClassBase;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szExeFile;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint dwFlags, uint th32ProcessID);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32FirstW(IntPtr hSnapshot, ref PROCESSENTRY32W lppe);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32NextW(IntPtr hSnapshot, ref PROCESSENTRY32W lppe);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageNameW(IntPtr hProcess, uint dwFlags, StringBuilder lpExeName, ref int lpdwSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);
}
