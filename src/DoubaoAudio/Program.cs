using System.Text;
using System.Text.Json;

namespace DoubaoAudio;

internal sealed class AppError(string code, string message) : Exception(message)
{
    internal string Code { get; } = code;
}

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        using var cancellation = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancellation.Cancel(); };
        return Run(args, new KeyStore(KeyStore.DefaultDirectory), SpeechRunner.Installed,
            Console.Out, cancellation.Token);
    }

    internal static int Run(string[] args, KeyStore keys, SpeechRunner runner, TextWriter output, CancellationToken cancellation,
        Func<bool>? requestMediaLogin = null)
    {
        try
        {
            if (args is ["job" or "resume", "--request", _, "--key-from", _])
            {
                keys = keys.UsingKeyFrom(args[4]);
                args = args[..3];
            }
            if (args is ["--version"])
                Write(output, new { version = "0.4.2", backend = SpeechRunner.Version });
            else if (args is ["status"])
                Write(output, new { configured = keys.Exists, backend_ready = runner.IsReady(), model = GenerateRequest.DefaultModel,
                    models = new[] {
                        new { version = "1.5", model = GenerateRequest.DefaultModel, configured = keys.ForModel(GenerateRequest.DefaultModel).Exists },
                        new { version = "1.0", model = GenerateRequest.LegacyModel, configured = keys.ForModel(GenerateRequest.LegacyModel).Exists }
                    },
                    retry_unknown = RetryPolicy.Load(keys).RetryUnknown,
                    max_extra_per_segment = RetryPolicy.MaximumAttempts - 1, max_extra_per_job = RetryPolicy.MaximumExtraAttempts });
            else if (args is ["retry-policy", "--unknown", "retry" or "pause"])
            {
                var policy = new RetryPolicy(args[2] == "retry");
                policy.Save(keys);
                Write(output, new { status = "saved", retry_unknown = policy.RetryUnknown,
                    max_extra_per_segment = RetryPolicy.MaximumAttempts - 1, max_extra_per_job = RetryPolicy.MaximumExtraAttempts });
            }
            else if (args is ["job" or "resume", "--request", var jobFile])
            {
                var result = AudioJob.Run(jobFile, keys, runner, RetryPolicy.Load(keys), cancellation,
                    resume: args[0] == "resume").GetAwaiter().GetResult();
                if (result.NeedsMediaLogin && !cancellation.IsCancellationRequested
                    && (requestMediaLogin?.Invoke() ?? ShowSettings(keys, runner, cancellation, requireLogin: true)))
                    result = AudioJob.Run(jobFile, keys, runner, RetryPolicy.Load(keys), cancellation, resume: true).GetAwaiter().GetResult();
                Write(output, result);
                return result.Status == "completed" ? 0 : 2;
            }
            else if (args is ["configure"] or ["configure", "--model", _])
            {
                var model = GenerateRequest.ResolveModel(args.Length == 3 ? args[2] : null);
                var selectedKeys = keys.ForModel(model);
                ShowSettings(selectedKeys, runner, cancellation);
                Write(output, new { configured = selectedKeys.Exists, model });
            }
            else if (args is ["generate", "--request", var requestFile])
            {
                var request = GenerateRequest.Load(requestFile);
                try { runner.Generate(request, keys, cancellation).GetAwaiter().GetResult(); }
                catch (AppError ex) when (ex.Code == "media_login_required")
                {
                    if (cancellation.IsCancellationRequested
                        || !(requestMediaLogin?.Invoke() ?? ShowSettings(keys, runner, cancellation, requireLogin: true)))
                        throw new OperationCanceledException();
                    runner.Generate(request, keys, cancellation).GetAwaiter().GetResult();
                }
                Write(output, new { status = "completed", output = request.Output, model = request.EffectiveModel });
            }
            else throw new AppError("usage", "用法：doubao-audio status | configure [--model 1.5|1.0] | job --request <JSON> [--key-from 1.5|1.0] | resume --request <JSON> [--key-from 1.5|1.0] | retry-policy --unknown retry|pause | generate --request <JSON> | --version");
            return 0;
        }
        catch (AppError error)
        {
            Write(output, new { status = "error", code = error.Code, message = error.Message });
            return 1;
        }
        catch (OperationCanceledException)
        {
            Write(output, new { status = "cancelled", code = "cancelled", message = "已停止新增提交，进度保留；云端已收到的请求可能仍计费。" });
            return 2;
        }
        catch (Exception)
        {
            Write(output, new { status = "error", code = "local_failure",
                message = "本机操作失败。请检查文件路径与权限；如已发起生成，不要自动重试。" });
            return 1;
        }
    }

    private static void Write(TextWriter output, object result) => output.WriteLine(JsonSerializer.Serialize(result, GenerateRequest.Json));

    private static bool ShowSettings(KeyStore keys, SpeechRunner runner, CancellationToken cancellation, bool requireLogin = false)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        using var form = new SettingsForm(keys, runner, requireLogin);
        using var registration = cancellation.Register(() =>
        {
            try { if (form.IsHandleCreated && !form.IsDisposed) form.BeginInvoke((Action)form.Close); }
            catch (InvalidOperationException) { }
        });
        if (!cancellation.IsCancellationRequested) Application.Run(form);
        return form.ResumeRequested && !cancellation.IsCancellationRequested;
    }
}
