using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DoubaoAudio;

internal sealed class SpeechRunner(string executable, string expectedHash, TimeSpan? deadline = null)
{
    internal const string Version = "0.1.76";
    internal const string BinaryHash = "12d9a9a3519f46b3554a6ead98249d5e209ef4a565e97a82e22695e06e63e8b7";
    internal static SpeechRunner Installed => new(Path.Combine(AppContext.BaseDirectory, "tools", "speech-cli.exe"), BinaryHash);

    internal bool IsReady()
    {
        if (!File.Exists(executable)) return false;
        using var file = File.OpenRead(executable);
        return Convert.ToHexString(SHA256.HashData(file)).Equals(expectedHash, StringComparison.OrdinalIgnoreCase);
    }

    private ProcessStartInfo CreateProcessStartInfo()
    {
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true
        };
        var inherited = new[] { "SystemRoot", "WINDIR", "TEMP", "TMP", "USERPROFILE", "LOCALAPPDATA", "APPDATA" }
            .ToDictionary(name => name, Environment.GetEnvironmentVariable);
        start.Environment.Clear();
        foreach (var entry in inherited)
            if (entry.Value is not null) start.Environment[entry.Key] = entry.Value;
        return start;
    }

    internal ProcessStartInfo CreateAuthStartInfo(string command)
    {
        var start = CreateProcessStartInfo();
        start.ArgumentList.Add("auth");
        start.ArgumentList.Add(command);
        return start;
    }

    internal ProcessStartInfo CreateStartInfo(string promptFile, string outputFile, string format, string key,
        string? referencesFile = null, string model = GenerateRequest.DefaultModel)
    {
        var credential = model switch
        {
            GenerateRequest.DefaultModel => "VOLCENGINE_ARK_API_KEY",
            GenerateRequest.LegacyModel => "VOLCENGINE_SPEECH_API_KEY",
            _ => throw new AppError("invalid_request", "不支持的模型。")
        };
        var start = CreateProcessStartInfo();
        start.WorkingDirectory = Path.GetDirectoryName(promptFile)!;
        start.Environment[credential] = key;
        foreach (var arg in new[] { "audio", "create", "--model", model,
            "--prompt-file", promptFile, "--output", outputFile, "--format", format,
            "--auth", "api-key", "--timeout", "5m" })
            start.ArgumentList.Add(arg);
        if (referencesFile is not null)
        {
            start.ArgumentList.Add("--references-file");
            start.ArgumentList.Add(referencesFile);
        }
        return start;
    }

    internal async Task EnsureMediaLogin(GenerateRequest request, CancellationToken cancellation)
    {
        if (request.References?.Any(item => item.VideoFile is not null) == true
            && !await new MediaLogin(this).IsSignedIn(cancellation))
            throw new AppError("media_login_required", "火山引擎未登录或登录已过期，请在配置窗口登录后继续上传本地视频。");
    }

    internal async Task Generate(GenerateRequest request, KeyStore keys, CancellationToken cancellation, string? workspace = null,
        bool mediaLoginChecked = false)
    {
        request.Validate();
        using var references = new ReferenceFiles(request.References ?? []);
        request.Validate(checkOutput: false);
        if (!mediaLoginChecked) await EnsureMediaLogin(request, cancellation);
        if (!IsReady()) throw new AppError("backend_unavailable", "官方执行器缺失或校验失败，请重新解压完整发布包。");
        var key = keys.ForModel(request.EffectiveModel).Read();
        cancellation.ThrowIfCancellationRequested();
        var staging = workspace is null ? Directory.CreateTempSubdirectory("doubao-audio-").FullName
            : Directory.CreateDirectory(workspace).FullName;
        var keepAudio = false;
        try
        {
            var promptFile = Path.Combine(staging, "prompt.txt");
            var generatedFile = Path.Combine(staging, "audio." + request.Format);
            await File.WriteAllTextAsync(promptFile, request.Prompt, new UTF8Encoding(false), cancellation);
            string? referencesFile = null;
            if (request.References is { Length: > 0 })
            {
                referencesFile = Path.Combine(staging, "references.json");
                await using var mediaFile = File.Create(referencesFile);
                await JsonSerializer.SerializeAsync(mediaFile, request.References.Select(item => item.ForSubmission(request.UsesSpeech)),
                    MediaReference.SubmissionJson, cancellation);
            }
            var start = CreateStartInfo(promptFile, generatedFile, request.Format, key, referencesFile, request.EffectiveModel);
            key = string.Empty;
            using var process = new Process { StartInfo = start };
            try
            {
                if (!process.Start()) throw new AppError("start_failed", "无法启动音频执行器。");
            }
            finally
            {
                start.Environment.Remove("VOLCENGINE_ARK_API_KEY");
                start.Environment.Remove("VOLCENGINE_SPEECH_API_KEY");
            }
            process.StandardInput.Close();
            // Retain only a fixed classification; upstream text may contain credentials.
            var stdout = ServiceFailure.ReadAsync(process.StandardOutput);
            var stderr = ServiceFailure.ReadAsync(process.StandardError);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            timeout.CancelAfter(deadline ?? TimeSpan.FromMinutes(6));
            try { await process.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException)
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync(CancellationToken.None);
                await Task.WhenAll(stdout, stderr);
                throw new AppError(cancellation.IsCancellationRequested ? "cancelled" : "outcome_unknown",
                    "调用已取消或超时，云端结果与计费状态可能未确定；任务将按长期补做规则保留进度或限次补做。");
            }
            await Task.WhenAll(stdout, stderr);
            if (process.ExitCode != 0)
            {
                var failures = new[] { await stdout, await stderr };
                var code = failures.Contains("service_rejected") ? "service_rejected"
                    : failures.Contains("transient_failure") ? "transient_failure" : "generation_failed";
                throw new AppError(code, code == "service_rejected"
                    ? "服务端拒绝请求，请检查参数、权限、额度或内容；任务已暂停，不自动重发。"
                    : "执行器未确认完成；任务将保留产物并按长期补做规则处理，可能重复计费。");
            }
            if (!File.Exists(generatedFile))
                throw new AppError("generation_failed", "执行器没有返回音频文件，结果尚未确认。");
            AudioArtifact.Verify(generatedFile, request.Format);
            // Move without overwrite also protects a destination created while the API was running.
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(request.Output)!);
                if (workspace is null) File.Move(generatedFile, request.Output, overwrite: false);
                else AudioArtifact.Recover(generatedFile, request);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                keepAudio = true;
                throw new AppError("save_failed", "音频已生成，但未能写入目标位置。可从以下路径取回，不要重新生成：" + generatedFile);
            }
        }
        finally
        {
            try
            {
                if (keepAudio || workspace is not null)
                {
                    File.Delete(Path.Combine(staging, "prompt.txt"));
                    File.Delete(Path.Combine(staging, "references.json"));
                }
                else Directory.Delete(staging, recursive: true);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
