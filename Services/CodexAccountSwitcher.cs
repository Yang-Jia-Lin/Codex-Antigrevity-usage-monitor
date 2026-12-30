using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using CodexUsageMonitor.Models;

namespace CodexUsageMonitor.Services;

public sealed record CodexSwitchResult(
    bool Success,
    string Message,
    bool DesktopAppRunning,
    string? AuthUrl = null);

internal sealed class CodexAccountSwitcher
{
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
    private static readonly Regex CompleteUrlRegex = new(@"https://[^\s""'<>]+(?=\s)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex FallbackUrlRegex = new(@"https://[^\s""'<>]+", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private readonly string _executable;

    public CodexAccountSwitcher(string? executable = null)
    {
        _executable = string.IsNullOrWhiteSpace(executable) ? "codex" : executable.Trim();
    }

    public async Task<CodexSwitchResult> SwitchToAccountAsync(
        CodexAccountConfig target,
        int slot,
        string? codexHome,
        Action<string>? onStatus,
        Action<string>? onAuthUrl,
        CancellationToken cancellationToken)
    {
        string resolved = CodexAppServerClient.ResolveExecutable(_executable);
        bool desktopRunning = IsDefaultSystemHome(codexHome) && IsDesktopAppRunning();
        string displayName = target.DisplayName(slot);
        string homeDesc = string.IsNullOrWhiteSpace(codexHome) ? "~/.codex" : Path.GetFileName(codexHome.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));

        if (!string.IsNullOrWhiteSpace(codexHome))
        {
            try { Directory.CreateDirectory(codexHome); } catch { }
        }

        // Step 1: Official `codex logout` scoped to this slot's CODEX_HOME only
        onStatus?.Invoke($"正在清理 Codex 账号 {slot}（{homeDesc}）旧登录态…");
        var (logoutExit, logoutOutput) = await RunSimpleAsync(
            resolved,
            ["logout"],
            codexHome,
            TimeSpan.FromSeconds(15),
            cancellationToken).ConfigureAwait(false);

        if (cancellationToken.IsCancellationRequested)
            return new CodexSwitchResult(false, "已取消登录。", desktopRunning);

        if (logoutExit != 0 && !logoutOutput.Contains("not logged in", StringComparison.OrdinalIgnoreCase))
            AppLog.Warning($"codex logout ({homeDesc}) exited with code {logoutExit}: {logoutOutput.Trim()}");

        // Step 2: Official standard `codex login` (opens system default browser) scoped to CODEX_HOME
        onStatus?.Invoke($"正在启动浏览器登录账号 {slot}（{homeDesc}），请在页面完成授权…");
        ProcessStartInfo loginPsi = CreateBaseStartInfo(resolved, ["login"], codexHome);

        using var process = new Process { StartInfo = loginPsi };
        if (!process.Start())
            return new CodexSwitchResult(false, "无法启动 codex login 进程。", desktopRunning);
        try { process.StandardInput.Close(); } catch { }

        var outputBuilder = new StringBuilder();
        bool urlNotified = false;
        string? capturedAuthUrl = null;
        object sync = new();

        void NotifyAuthUrlOnce(string url)
        {
            string trimmed = url.TrimEnd('.', ',', ')', ']');
            bool notify = false;
            lock (sync)
            {
                if (!urlNotified && !string.IsNullOrWhiteSpace(trimmed))
                {
                    urlNotified = true;
                    capturedAuthUrl = trimmed;
                    notify = true;
                }
            }
            if (notify)
            {
                AppLog.Info("Captured Codex OAuth URL from codex login.");
                onAuthUrl?.Invoke(trimmed);
            }
        }

        void InspectBufferedText(string text, bool isEof)
        {
            if (string.IsNullOrEmpty(text)) return;
            lock (sync)
            {
                if (urlNotified) return;
            }
            Match m = isEof ? FallbackUrlRegex.Match(text) : CompleteUrlRegex.Match(text);
            if (m.Success)
                NotifyAuthUrlOnce(m.Value);
        }

        async Task ReadStreamChunkedAsync(StreamReader reader, CancellationToken ct)
        {
            var buffer = new char[1024];
            var streamAccum = new StringBuilder();
            while (!ct.IsCancellationRequested)
            {
                int read;
                try
                {
                    read = await reader.ReadAsync(buffer.AsMemory(0, buffer.Length), ct).ConfigureAwait(false);
                }
                catch
                {
                    break;
                }
                if (read <= 0)
                {
                    InspectBufferedText(streamAccum.ToString(), isEof: true);
                    break;
                }

                string chunk = new(buffer, 0, read);
                lock (sync)
                {
                    outputBuilder.Append(chunk);
                    if (outputBuilder.Length > 16_384)
                        outputBuilder.Remove(0, outputBuilder.Length - 8_192);
                }
                streamAccum.Append(chunk);
                if (streamAccum.Length > 8_192)
                    streamAccum.Remove(0, streamAccum.Length - 4_096);

                InspectBufferedText(streamAccum.ToString(), isEof: false);
            }
        }

        using var switchCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        switchCts.CancelAfter(TimeSpan.FromSeconds(180));
        CancellationToken switchToken = switchCts.Token;

        Task readOut = ReadStreamChunkedAsync(process.StandardOutput, switchToken);
        Task readErr = ReadStreamChunkedAsync(process.StandardError, switchToken);

        try
        {
            await process.WaitForExitAsync(switchToken).ConfigureAwait(false);
            await Task.WhenAll(readOut, readErr).WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            switchCts.Cancel();
            TryKill(process);
            bool userCancelled = cancellationToken.IsCancellationRequested;
            return new CodexSwitchResult(
                false,
                userCancelled ? "已取消切换账号。" : "等待浏览器授权超时（180秒），已取消切换。",
                desktopRunning,
                capturedAuthUrl);
        }
        catch
        {
            // Readers finished or closed.
        }

        desktopRunning = IsDefaultSystemHome(codexHome) && IsDesktopAppRunning();
        if (process.ExitCode == 0)
        {
            string msg = desktopRunning
                ? $"Codex「{displayName}」({homeDesc}) 登录成功。检测到 Codex 桌面版正在运行，如需同步主号请手头任务结束后重启桌面版。"
                : $"Codex「{displayName}」({homeDesc}) 登录成功（与桌面端相互独立），正在启动后台实时刷新。";
            return new CodexSwitchResult(true, msg, desktopRunning, capturedAuthUrl);
        }

        string rawOutput;
        lock (sync)
        {
            rawOutput = outputBuilder.ToString();
        }
        return new CodexSwitchResult(false, ExtractErrorSummary(rawOutput, process.ExitCode), desktopRunning, capturedAuthUrl);
    }

    public async Task<CodexSwitchResult> LogoutAccountAsync(
        CodexAccountConfig target,
        int slot,
        string? codexHome,
        CancellationToken cancellationToken)
    {
        string resolved = CodexAppServerClient.ResolveExecutable(_executable);
        string displayName = target.DisplayName(slot);
        string homeDesc = string.IsNullOrWhiteSpace(codexHome) ? "~/.codex" : Path.GetFileName(codexHome.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        var (exitCode, output) = await RunSimpleAsync(
            resolved,
            ["logout"],
            codexHome,
            TimeSpan.FromSeconds(15),
            cancellationToken).ConfigureAwait(false);

        if (exitCode == 0 || output.Contains("not logged in", StringComparison.OrdinalIgnoreCase))
            return new CodexSwitchResult(true, $"已退出 Codex「{displayName}」({homeDesc}) 登录。", IsDefaultSystemHome(codexHome) && IsDesktopAppRunning());

        return new CodexSwitchResult(false, ExtractErrorSummary(output, exitCode), IsDefaultSystemHome(codexHome) && IsDesktopAppRunning());
    }

    private static bool IsDefaultSystemHome(string? codexHome)
    {
        if (string.IsNullOrWhiteSpace(codexHome))
            return true;
        try
        {
            string configured = Path.GetFullPath(codexHome.Trim()).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string systemDefault = Path.GetFullPath(CodexAccountConfig.DefaultSystemCodexHome()).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return string.Equals(configured, systemDefault, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static string ExtractErrorSummary(string rawOutput, int exitCode)
    {
        var meaningful = rawOutput
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim())
            .Where(line => line.Length > 0)
            .Where(line => !line.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            .Where(line => !line.Contains("open the following url", StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (meaningful.Count == 0)
            return $"登录未完成或授权已取消/过期（退出码 {exitCode}）。";

        string joined = string.Join(Environment.NewLine, meaningful.TakeLast(3));
        return joined.Length > 300 ? joined[^300..] : joined;
    }

    private static async Task<(int ExitCode, string Output)> RunSimpleAsync(
        string resolvedExe,
        string[] args,
        string? codexHome,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        ProcessStartInfo psi = CreateBaseStartInfo(resolvedExe, args, codexHome);
        using var process = new Process { StartInfo = psi };
        if (!process.Start())
            return (-1, "Failed to start codex.");
        try { process.StandardInput.Close(); } catch { }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(timeout);

        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync(cts.Token);
        Task<string> stderrTask = process.StandardError.ReadToEndAsync(cts.Token);
        try
        {
            await process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
            string combined = (await stdoutTask.ConfigureAwait(false)) + "\n" + (await stderrTask.ConfigureAwait(false));
            return (process.ExitCode, combined);
        }
        catch (OperationCanceledException)
        {
            TryKill(process);
            return (-1, "Timed out.");
        }
    }

    private static ProcessStartInfo CreateBaseStartInfo(string executablePath, string[] args, string? codexHome = null)
    {
        var psi = new ProcessStartInfo
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = Utf8NoBom,
            StandardOutputEncoding = Utf8NoBom,
            StandardErrorEncoding = Utf8NoBom
        };
        psi.Environment["NO_COLOR"] = "1";
        psi.Environment["TERM"] = "dumb";
        if (!string.IsNullOrWhiteSpace(codexHome))
        {
            try { Directory.CreateDirectory(codexHome); } catch { }
            psi.Environment["CODEX_HOME"] = codexHome.Trim();
        }

        if (executablePath.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase)
            || executablePath.EndsWith(".bat", StringComparison.OrdinalIgnoreCase))
        {
            psi.FileName = Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe";
            psi.ArgumentList.Add("/d");
            psi.ArgumentList.Add("/c");
            psi.ArgumentList.Add(executablePath);
        }
        else
        {
            psi.FileName = executablePath;
        }
        foreach (string a in args) psi.ArgumentList.Add(a);
        return psi;
    }

    public static bool IsDesktopAppRunning()
    {
        try { return Process.GetProcessesByName("Codex").Length > 0; }
        catch { return false; }
    }

    private static void TryKill(Process process)
    {
        try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
        catch { }
    }
}
