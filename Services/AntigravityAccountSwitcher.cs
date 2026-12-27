using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using CodexUsageMonitor.Models;

namespace CodexUsageMonitor.Services;

public sealed record AccountSwitchResult(
    bool Success,
    string Message,
    bool DesktopAppRunning,
    bool NeedsCliUpdate = false);

internal sealed class AntigravityAccountSwitcher
{
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
    private static readonly Regex EmailRegex = new(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}", RegexOptions.Compiled);
    private static readonly Regex UrlRegex = new(@"https://[^\s""'<>]+", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private readonly string _executable;

    public AntigravityAccountSwitcher(string? executable = null)
    {
        _executable = string.IsNullOrWhiteSpace(executable) ? "agy" : executable.Trim();
    }

    public async Task<string?> TryGetActiveEmailViaStatusAsync(CancellationToken cancellationToken)
    {
        try
        {
            string resolved = AntigravityUsageClient.ResolveExecutable(_executable);
            ProcessStartInfo psi = CreateBaseStartInfo(resolved);
            psi.ArgumentList.Add("--log-file");
            psi.ArgumentList.Add("NUL");
            psi.ArgumentList.Add("login");
            psi.ArgumentList.Add("--status");

            using var process = new Process { StartInfo = psi };
            if (!process.Start())
                return null;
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
                return null;
            }

            if (process.ExitCode != 0)
                return null;

            string combined = (await stdoutTask.ConfigureAwait(false)) + "\n" + (await stderrTask.ConfigureAwait(false));
            Match m = EmailRegex.Match(combined);
            return m.Success ? m.Value : null;
        }
        catch
        {
            return null;
        }
    }

    public async Task<AccountSwitchResult> SwitchToAccountAsync(
        AntigravityAccountConfig target,
        Func<string, string?>? promptForAuthCode,
        CancellationToken cancellationToken)
    {
        string resolved = AntigravityUsageClient.ResolveExecutable(_executable);
        bool desktopRunning = IsDesktopAppRunning();

        // Step 1: Sign out via official `agy logout` (1.6+) or fallback check
        var (logoutExit, logoutOutput) = await RunSimpleAsync(resolved, ["--log-file", "NUL", "logout"], TimeSpan.FromSeconds(15), cancellationToken)
            .ConfigureAwait(false);

        if (logoutExit != 0 && logoutOutput.Contains("unexpected argument", StringComparison.OrdinalIgnoreCase))
        {
            // Installed agy is < 1.6.x (does not have standalone login/logout subcommands yet).
            return new AccountSwitchResult(
                Success: false,
                Message: "当前本机 agy CLI 版本较旧，暂不支持命令行一键登出/登录。请在终端运行一次 `agy update` 升级到新版后再点切换。",
                DesktopAppRunning: desktopRunning,
                NeedsCliUpdate: true);
        }

        // Step 2: Start official `agy login --no-browser` and capture the printed OAuth URL
        ProcessStartInfo loginPsi = CreateBaseStartInfo(resolved);
        loginPsi.ArgumentList.Add("--log-file");
        loginPsi.ArgumentList.Add("NUL");
        loginPsi.ArgumentList.Add("login");
        loginPsi.ArgumentList.Add("--no-browser");

        using var process = new Process { StartInfo = loginPsi };
        if (!process.Start())
            return new AccountSwitchResult(false, "无法启动 agy login 进程。", desktopRunning);

        var outputBuilder = new StringBuilder();
        bool browserOpened = false;
        bool promptedCode = false;
        object sync = new();

        void HandleLine(string? line)
        {
            if (string.IsNullOrWhiteSpace(line)) return;
            lock (sync)
            {
                outputBuilder.AppendLine(line);
                if (!browserOpened)
                {
                    Match urlMatch = UrlRegex.Match(line);
                    if (urlMatch.Success)
                    {
                        string url = urlMatch.Value.TrimEnd('.', ',', ')', ']');
                        browserOpened = true;
                        AppLog.Info($"Opening Antigravity OAuth URL in Chrome profile '{target.ChromeProfileDir}'.");
                        ChromeProfileDetector.OpenUrlInProfile(url, target.ChromeProfileDir);
                    }
                }
                if (!promptedCode && promptForAuthCode is not null
                    && (line.Contains("paste", StringComparison.OrdinalIgnoreCase)
                        || line.Contains("authorization code", StringComparison.OrdinalIgnoreCase)
                        || line.Contains("enter code", StringComparison.OrdinalIgnoreCase)))
                {
                    promptedCode = true;
                    _ = Task.Run(() =>
                    {
                        try
                        {
                            string? code = promptForAuthCode(target.DisplayName(1));
                            if (!string.IsNullOrWhiteSpace(code) && !process.HasExited)
                            {
                                process.StandardInput.WriteLine(code.Trim());
                                process.StandardInput.Flush();
                            }
                        }
                        catch { }
                    });
                }
            }
        }

        Task readOut = Task.Run(async () =>
        {
            while (await process.StandardOutput.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
                HandleLine(line);
        }, cancellationToken);

        Task readErr = Task.Run(async () =>
        {
            while (await process.StandardError.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
                HandleLine(line);
        }, cancellationToken);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(120));

        try
        {
            await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
            await Task.WhenAll(readOut, readErr).WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            TryKill(process);
            return new AccountSwitchResult(false, "等待浏览器授权超时（120秒），已取消切换。", desktopRunning);
        }
        catch
        {
            // Readers finished or closed.
        }

        desktopRunning = IsDesktopAppRunning();
        if (process.ExitCode == 0)
        {
            string msg = desktopRunning
                ? $"已切换到 {target.DisplayName(1)}。检测到 Antigravity 桌面版正在运行，如需同步请手头任务结束后重启桌面版。"
                : $"已成功切换到 {target.DisplayName(1)}，正在刷新最新额度。";
            return new AccountSwitchResult(true, msg, desktopRunning);
        }

        string errDetail = outputBuilder.ToString().Trim();
        if (errDetail.Length > 180) errDetail = errDetail[..180] + "…";
        return new AccountSwitchResult(
            false,
            string.IsNullOrWhiteSpace(errDetail) ? $"切换失败（退出码 {process.ExitCode}）。" : errDetail,
            desktopRunning);
    }

    private static async Task<(int ExitCode, string Output)> RunSimpleAsync(
        string resolvedExe,
        string[] args,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        ProcessStartInfo psi = CreateBaseStartInfo(resolvedExe);
        foreach (string a in args) psi.ArgumentList.Add(a);

        using var process = new Process { StartInfo = psi };
        if (!process.Start())
            return (-1, "Failed to start agy.");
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

    private static ProcessStartInfo CreateBaseStartInfo(string executablePath)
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
        psi.Environment["AGY_CLI_DISABLE_AUTO_UPDATE"] = "true";
        psi.Environment["NO_COLOR"] = "1";
        psi.Environment["TERM"] = "dumb";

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
        return psi;
    }

    public static bool IsDesktopAppRunning()
    {
        try { return Process.GetProcessesByName("Antigravity").Length > 0; }
        catch { return false; }
    }

    private static void TryKill(Process process)
    {
        try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
        catch { }
    }
}
