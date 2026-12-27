using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using CodexUsageMonitor.Models;

namespace CodexUsageMonitor.Services;

public sealed record AccountSwitchResult(
    bool Success,
    string Message,
    bool DesktopAppRunning,
    bool NeedsCliUpdate = false,
    string? SignedInEmail = null);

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
        Action<string>? onStatus,
        Action<string>? onAuthUrl,
        Func<string, CancellationToken, Task<string?>>? waitForAuthCode,
        CancellationToken cancellationToken)
    {
        string resolved = AntigravityUsageClient.ResolveExecutable(_executable);
        bool desktopRunning = IsDesktopAppRunning();
        string displayName = target.DisplayName(1);

        // Step 1: Sign out via official `agy logout` (1.6+)
        onStatus?.Invoke("正在退出当前 Antigravity CLI 登录…");
        var (logoutExit, logoutOutput) = await RunSimpleAsync(
            resolved,
            ["--log-file", "NUL", "logout"],
            TimeSpan.FromSeconds(15),
            cancellationToken).ConfigureAwait(false);

        if (cancellationToken.IsCancellationRequested)
            return new AccountSwitchResult(false, "已取消切换账号。", desktopRunning);

        if (logoutExit != 0 && logoutOutput.Contains("unexpected argument", StringComparison.OrdinalIgnoreCase))
        {
            return new AccountSwitchResult(
                Success: false,
                Message: "当前本机 agy CLI 版本较旧，暂不支持命令行一键登出/登录。请在终端运行一次 `agy update` 升级到新版后再点切换。",
                DesktopAppRunning: desktopRunning,
                NeedsCliUpdate: true);
        }

        // Step 2: Start official `agy login --no-browser` and capture the printed OAuth URL
        onStatus?.Invoke("正在获取 Google 登录链接…");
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
        object sync = new();

        void InspectBufferedText(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            string? urlToOpen = null;
            lock (sync)
            {
                if (!browserOpened)
                {
                    Match urlMatch = UrlRegex.Match(text);
                    if (urlMatch.Success)
                    {
                        urlToOpen = urlMatch.Value.TrimEnd('.', ',', ')', ']');
                        browserOpened = true;
                    }
                }
            }

            if (urlToOpen is not null)
            {
                AppLog.Info($"Opening Antigravity OAuth URL in Chrome profile '{target.ChromeProfileDir}'.");
                onAuthUrl?.Invoke(urlToOpen);
                ChromeProfileDetector.OpenUrlInProfile(urlToOpen, target.ChromeProfileDir);
                onStatus?.Invoke("已在绑定 Chrome 窗口打开登录页，请授权后粘贴授权码…");
            }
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
                    break;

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

                // Inspect full accumulated text so URLs split across chunks are caught cleanly,
                // and un-terminated prompts (no trailing '\n') never block.
                InspectBufferedText(streamAccum.ToString());
            }
        }

        using var switchCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        switchCts.CancelAfter(TimeSpan.FromSeconds(180));
        CancellationToken switchToken = switchCts.Token;

        Task readOut = ReadStreamChunkedAsync(process.StandardOutput, switchToken);
        Task readErr = ReadStreamChunkedAsync(process.StandardError, switchToken);

        Task codeLoopTask = Task.CompletedTask;
        if (waitForAuthCode is not null)
        {
            codeLoopTask = Task.Run(async () =>
            {
                while (!switchToken.IsCancellationRequested && !process.HasExited)
                {
                    string? code;
                    try
                    {
                        code = await waitForAuthCode(displayName, switchToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                    if (code is null)
                        break;

                    string trimmed = code.Trim();
                    if (trimmed.Length == 0 || process.HasExited)
                        continue;

                    onStatus?.Invoke("正在验证授权码…");
                    try
                    {
                        await process.StandardInput.WriteAsync(trimmed + "\n").ConfigureAwait(false);
                        await process.StandardInput.FlushAsync(switchToken).ConfigureAwait(false);
                    }
                    catch
                    {
                        break;
                    }
                }
            }, CancellationToken.None);
        }

        try
        {
            await process.WaitForExitAsync(switchToken).ConfigureAwait(false);
            switchCts.Cancel(); // Stop waiting for further auth codes if process finished on its own.
            await Task.WhenAll(readOut, readErr).WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            switchCts.Cancel();
            TryKill(process);
            bool userCancelled = cancellationToken.IsCancellationRequested;
            return new AccountSwitchResult(
                false,
                userCancelled ? "已取消切换账号。" : "等待浏览器授权超时（180秒），已取消切换。",
                desktopRunning);
        }
        catch
        {
            // Readers finished or closed.
        }
        finally
        {
            switchCts.Cancel();
            try { await codeLoopTask.WaitAsync(TimeSpan.FromMilliseconds(300)).ConfigureAwait(false); } catch { }
        }

        desktopRunning = IsDesktopAppRunning();
        if (process.ExitCode == 0)
        {
            onStatus?.Invoke("登录成功，正在确认当前活跃邮箱…");
            string? signedInEmail = await TryGetActiveEmailViaStatusAsync(CancellationToken.None).ConfigureAwait(false);
            string shownName = !string.IsNullOrWhiteSpace(signedInEmail) ? $"{displayName}（{signedInEmail}）" : displayName;
            string msg = desktopRunning
                ? $"已切换到 {shownName}。检测到 Antigravity 桌面版正在运行，如需同步请手头任务结束后重启桌面版。"
                : $"已成功切换到 {shownName}，正在刷新最新额度。";
            return new AccountSwitchResult(true, msg, desktopRunning, SignedInEmail: signedInEmail);
        }

        string errDetail;
        lock (sync)
        {
            errDetail = outputBuilder.ToString().Trim();
        }
        if (errDetail.Length > 200) errDetail = errDetail[..200] + "…";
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
        psi.Environment["AGY_CLI_NONINTERACTIVE_HEADLESS"] = "true";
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
