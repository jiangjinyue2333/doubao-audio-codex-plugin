using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using DoubaoAudio;
using Plugin = DoubaoAudio.Program;

namespace DoubaoAudio.Tests;

internal static partial class Program
{
    private static string AuthState => Path.Combine(AppContext.BaseDirectory, "fake-auth-state.txt");
    private static SpeechRunner TestRunner() => new(Environment.ProcessPath!,
        Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Environment.ProcessPath!))));

    private static void ResetAuth(string? mode = null)
    {
        foreach (var suffix in new[] { "", ".status", ".login" }) File.Delete(AuthState + suffix);
        if (mode is not null) File.WriteAllText(AuthState, mode);
    }

    private static int AuthCount(string command) => File.Exists(AuthState + "." + command)
        ? int.Parse(File.ReadAllText(AuthState + "." + command)) : 0;

    private static int FakeAuth(string[] args)
    {
        if (args.Length != 2 || args[1] is not ("status" or "login")
            || Environment.GetEnvironmentVariable("VOLCENGINE_ARK_API_KEY") is not null) return 90;
        File.WriteAllText(AuthState + "." + args[1], (AuthCount(args[1]) + 1).ToString());
        var mode = File.Exists(AuthState) ? File.ReadAllText(AuthState) : "ready";
        if (args[1] == "login")
        {
            Console.Error.WriteLine(FakeKey);
            if (mode == "login-fail") return 17;
            if (mode == "login-wait") Thread.Sleep(15000);
            File.WriteAllText(AuthState, "ready");
        }
        if (mode == "status-fail") return 17;
        if (mode == "malformed") Console.WriteLine(FakeKey);
        else Console.WriteLine(JsonSerializer.Serialize(new { logged_in = mode != "missing", token = FakeKey,
            expires_at = (mode == "expired" ? DateTimeOffset.UtcNow.AddHours(-1) : DateTimeOffset.UtcNow.AddHours(1)).ToString("O") }));
        return 0;
    }

    private static void LoginProcessTests(string directory)
    {
        var runner = TestRunner();
        var login = new MediaLogin(runner);
        var start = runner.CreateAuthStartInfo("login");
        Check(!MediaLogin.ParseStatus("{\"logged_in\":true,\"expired\":true}"), "Explicit expiration ignored");
        Check(start.CreateNoWindow && !start.UseShellExecute && !start.Environment.ContainsKey("VOLCENGINE_ARK_API_KEY"), "Login exposed the API key");
        foreach (var mode in new[] { "missing", "expired", "ready" })
        {
            ResetAuth(mode);
            Check(login.IsSignedIn(default).GetAwaiter().GetResult() == (mode == "ready"), "Wrong login state");
            Check(AuthCount("login") == 0, "Status started login");
        }
        foreach (var mode in new[] { "malformed", "status-fail" })
        {
            ResetAuth(mode);
            Reject(() => login.IsSignedIn(default).GetAwaiter().GetResult(), "media_status_failed");
        }
        ResetAuth("missing");
        login.SignIn(default).GetAwaiter().GetResult();
        Check(AuthCount("login") == 1 && login.IsSignedIn(default).GetAwaiter().GetResult(), "Login not verified");
        ResetAuth("login-fail");
        Reject(() => login.SignIn(default).GetAwaiter().GetResult(), "media_login_failed");
        ResetAuth("login-wait");
        using (var cancellation = new CancellationTokenSource(600))
        {
            try { login.SignIn(cancellation.Token).GetAwaiter().GetResult(); throw new Exception("Login ignored cancellation"); }
            catch (OperationCanceledException) { }
        }
        Check(File.ReadAllText(AuthState) == "login-wait", "Cancelled login completed late");
        ResetAuth("missing");
        var job = Job(directory, "REFERENCES");
        var audio = References(directory)[0];
        var request = job.Segments[0] with { References = [audio] };
        ExpectReferences(request.Prompt.Split('|', 2)[1], [audio]);
        job.Runner.Generate(request, job.Keys, default).GetAwaiter().GetResult();
        Check(AuthCount("status") == 0 && AuthCount("login") == 0, "Local audio unnecessarily required cloud login");
        ResetAuth();
    }

    private static void LoginRecoveryTests(string directory)
    {
        var job = Job(directory, "GOOD", "REFERENCES");
        var references = References(directory);
        job.Segments[1] = job.Segments[1] with { References = references };
        ExpectReferences(job.Segments[1].Prompt.Split('|', 2)[1], references);
        File.WriteAllText(job.Path, JsonSerializer.Serialize(new JobRequest(job.Segments), GenerateRequest.Json));
        ResetAuth("expired");
        var prompts = 0;
        using var output = new StringWriter();
        Check(Plugin.Run(["job", "--request", job.Path], job.Keys, job.Runner, output, default,
            () => { prompts++; return false; }) == 2, "Cancelled login claimed completion");
        var progress = JsonSerializer.Deserialize<JobProgress>(File.ReadAllText(job.Path + ".progress.json"), GenerateRequest.Json)!;
        Check(prompts == 1 && progress.Paused && progress.MediaLoginRequired && progress.Segments[1].Attempts == 0
            && job.Segments.Select(Count).SequenceEqual(new[] { 1, 0 }), "Login pause submitted or consumed attempts");
        output.GetStringBuilder().Clear();
        Check(Plugin.Run(["job", "--request", job.Path], job.Keys, job.Runner, output, default, () =>
        {
            prompts++;
            new MediaLogin(job.Runner).SignIn(default).GetAwaiter().GetResult();
            return true;
        }) == 0, "Successful re-login did not resume");
        Check(prompts == 2 && job.Segments.Select(Count).SequenceEqual(new[] { 1, 1 }) && !output.ToString().Contains(FakeKey),
            "Re-login regenerated completed output or leaked data");
        var cancelled = Job(directory, "REFERENCES");
        var request = cancelled.Segments[0] with { References = references };
        ResetAuth("missing");
        Check(Plugin.Run(["generate", "--request", SaveRequest(directory, request)], cancelled.Keys, cancelled.Runner,
            output, default, () => false) == 2 && Count(request) == 0, "Cancelled single generation submitted");
        File.WriteAllText(cancelled.Path, JsonSerializer.Serialize(new JobRequest([request]), GenerateRequest.Json));
        prompts = 0;
        Check(Plugin.Run(["job", "--request", cancelled.Path], cancelled.Keys, cancelled.Runner, output, default,
            () => { prompts++; return true; }) == 2 && prompts == 1 && Count(request) == 0, "Stale login looped or submitted");
        ResetAuth("malformed");
        Check(Plugin.Run(["resume", "--request", cancelled.Path], cancelled.Keys, cancelled.Runner, output, default,
            () => { throw new Exception("Unknown status guessed to be expired"); }) == 1 && Count(request) == 0, "Unknown login status submitted");
        progress = JsonSerializer.Deserialize<JobProgress>(File.ReadAllText(cancelled.Path + ".progress.json"), GenerateRequest.Json)!;
        progress.Segments[0].Attempts = 2;
        progress.Segments[0].State = "failed";
        progress.Segments[0].Code = "transient_failure";
        progress.Paused = false;
        progress.MediaLoginRequired = false;
        File.WriteAllText(cancelled.Path + ".progress.json", JsonSerializer.Serialize(progress, GenerateRequest.Json));
        ResetAuth("missing");
        var blocked = AudioJob.Run(cancelled.Path, cancelled.Keys, cancelled.Runner, new(), default, TimeSpan.Zero).GetAwaiter().GetResult();
        Check(blocked.NeedsMediaLogin && blocked.ExtraAttempts == 1 && Count(request) == 0, "Login changed the existing budget");
        new MediaLogin(cancelled.Runner).SignIn(default).GetAwaiter().GetResult();
        ExpectReferences(request.Prompt.Split('|', 2)[1], references);
        var resumed = AudioJob.Run(cancelled.Path, cancelled.Keys, cancelled.Runner, new(), default, TimeSpan.Zero, resume: true).GetAwaiter().GetResult();
        Check(resumed.Status == "completed" && resumed.ExtraAttempts == 2 && Count(request) == 1, "Re-login reset prior attempts");
        ResetAuth();
    }

    private static void PumpUntil(Func<bool> done)
    {
        var watch = Stopwatch.StartNew();
        while (!done())
        {
            if (watch.Elapsed > TimeSpan.FromSeconds(10)) throw new Exception("UI operation timed out");
            Application.DoEvents();
            Thread.Sleep(10);
        }
        Application.DoEvents();
    }

    private static void LoginFormTests(string directory)
    {
        ResetAuth("missing");
        using var form = new SettingsForm(new KeyStore(Path.Combine(directory, "login-ui")), TestRunner(), requireLogin: true);
        form.Show();
        Application.DoEvents();
        Check(form.LoginStatus.Focused && !form.ContinueButton.Enabled && AuthCount("status") == 0 && AuthCount("login") == 0,
            "Opening form queried credentials or focused the wrong control");
        form.LoginButton.Focus();
        Application.DoEvents();
        Check(AuthCount("login") == 0, "Focus started login");
        form.LoginButton.PerformClick();
        PumpUntil(() => form.LoginTask!.IsCompleted);
        Check(form.ContinueButton.Enabled && form.LoginStatus.Text.Contains("登录完成") && !form.LoginStatus.Text.Contains(FakeKey),
            "Login result missing or raw diagnostics exposed");
        Check(form.ContinueButton.Parent!.ClientRectangle.Contains(form.ContinueButton.Bounds), "Continue button clipped");
        form.ContinueButton.PerformClick();
        Check(form.ResumeRequested, "Continue did not preserve explicit resume intent");
        ResetAuth("login-wait");
        using var waiting = new SettingsForm(new KeyStore(Path.Combine(directory, "waiting-ui")), TestRunner(), requireLogin: true);
        waiting.Show();
        waiting.LoginButton.PerformClick();
        PumpUntil(() => AuthCount("login") == 1);
        Check(waiting.LoginButton.AccessibleName == "取消登录", "Cancel action unavailable");
        waiting.Close();
        PumpUntil(() => waiting.IsDisposed);
        Check(!waiting.ResumeRequested && File.ReadAllText(AuthState) == "login-wait", "Closing resumed or allowed late login");
        ResetAuth();
    }

    private static int SettingsSmoke()
    {
        var directory = Directory.CreateTempSubdirectory("doubao-ui-smoke-").FullName;
        try
        {
            ResetAuth("missing");
            using var form = new SettingsForm(new KeyStore(directory), TestRunner(), requireLogin: true);
            Application.Run(form);
            return 0;
        }
        finally { ResetAuth(); Directory.Delete(directory, recursive: true); }
    }
}
