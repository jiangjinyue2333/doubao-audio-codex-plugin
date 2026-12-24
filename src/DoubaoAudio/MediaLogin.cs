using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace DoubaoAudio;

internal sealed class MediaLogin(SpeechRunner runner)
{
    internal async Task<bool> IsSignedIn(CancellationToken cancellation)
    {
        var (exitCode, output) = await Run("status", TimeSpan.FromSeconds(15), cancellation);
        if (exitCode != 0) throw new AppError("media_status_failed", "无法检查火山引擎登录状态，请稍后重试。");
        return ParseStatus(output);
    }

    internal static bool ParseStatus(string output)
    {
        try
        {
            using var document = JsonDocument.Parse(output);
            if (!document.RootElement.TryGetProperty("logged_in", out var loggedIn)
                || loggedIn.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) throw new JsonException();
            if (!loggedIn.GetBoolean()) return false;
            if (document.RootElement.TryGetProperty("expired", out var expired))
            {
                if (expired.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) throw new JsonException();
                if (expired.GetBoolean()) return false;
            }
            if (document.RootElement.TryGetProperty("expires_at", out var expires))
            {
                if (expires.ValueKind != JsonValueKind.String || !DateTimeOffset.TryParse(expires.GetString(),
                    CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time)) throw new JsonException();
                return time > DateTimeOffset.UtcNow;
            }
            return true;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        { throw new AppError("media_status_failed", "无法确认火山引擎登录状态，请在配置窗口重新登录。"); }
    }

    internal async Task SignIn(CancellationToken cancellation)
    {
        var (exitCode, _) = await Run("login", TimeSpan.FromMinutes(5), cancellation);
        if (exitCode != 0 || !await IsSignedIn(cancellation))
            throw new AppError("media_login_failed", "登录未完成，请重新点击登录，并在官方页面完成授权。");
    }

    private async Task<(int ExitCode, string Output)> Run(string command, TimeSpan deadline, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        if (!runner.IsReady()) throw new AppError("backend_unavailable", "官方执行器缺失或校验失败，请重新解压完整发布包。");
        using var process = new Process { StartInfo = runner.CreateAuthStartInfo(command) };
        if (!process.Start()) throw new AppError("media_login_failed", "无法启动官方登录工具。");
        process.StandardInput.Close();
        var stdout = ServiceFailure.ReadTextAsync(process.StandardOutput);
        var stderr = ServiceFailure.ReadAsync(process.StandardError);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(deadline);
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException)
        {
            // The official login may launch the user's browser; cancel only the login listener.
            if (!process.HasExited) process.Kill();
            await process.WaitForExitAsync(CancellationToken.None);
            await Task.WhenAll(stdout, stderr);
            cancellation.ThrowIfCancellationRequested();
            throw new AppError("media_login_timeout", "等待官方登录工具超时，请重新尝试。");
        }
        await Task.WhenAll(stdout, stderr);
        cancellation.ThrowIfCancellationRequested();
        return (process.ExitCode, await stdout);
    }
}
