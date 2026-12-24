using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DoubaoAudio;
using Plugin = DoubaoAudio.Program;

namespace DoubaoAudio.Tests;

internal static partial class Program
{
    private const string FakeKey = "test-only-not-a-real-ark-key-123456";
    private static int passed;

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.FirstOrDefault() == "audio") return FakeChild(args);
        if (args.FirstOrDefault() == "auth") return FakeAuth(args);
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        if (args is ["settings-smoke"]) return SettingsSmoke();
        ResetAuth();
        var directory = Directory.CreateTempSubdirectory("doubao-tests-").FullName;
        try
        {
            Run("DPAPI round trip and corruption", () => KeyTests(directory));
            Run("Request trust boundary", () => RequestTests(directory));
            Run("Child secret isolation and no raw output", () => RunnerTests(directory));
            Run("Persistent retry policy and job request boundary", () => JobPolicyTests(directory));
            Run("Retry missing segments and reuse completed outputs", () => JobCompletionTests(directory));
            Run("Per-segment and whole-job retry limits survive resume", () => JobLimitTests(directory));
            Run("Unknown outcomes follow the saved policy", () => JobUnknownTests(directory));
            Run("Cancellation and permanent errors stop new submissions", () => JobStopTests(directory));
            Run("Recover saved audio without another generation", () => JobRecoveryTests(directory));
            Run("Reference paths, URLs, limits and nested JSON boundary", () => ReferenceValidationTests(directory));
            Run("Reference audio, video and combined inputs reach the child", () => ReferenceRunnerTests(directory));
            Run("Reference retry, cleanup and changed source rejection", () => ReferenceJobTests(directory));
            Run("Legacy text job progress survives optional references", () => LegacyJobReferenceCompatibilityTests(directory));
            Run("Official login isolation, expiry, cancellation and failure", () => LoginProcessTests(directory));
            Run("Expired login prompts once and resumes without resetting counts", () => LoginRecoveryTests(directory));
            Run("Login window explicit actions, results and close cancellation", () => LoginFormTests(directory));
            Run("LayoutTests", () => LayoutTests(directory));
            Console.WriteLine($"PASS: {passed} test groups; no service requests made.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally { ResetAuth(); Directory.Delete(directory, recursive: true); }
    }

    private static void Run(string name, Action test)
    {
        test();
        passed++;
        Console.WriteLine("PASS " + name);
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void Reject(Action action, string code)
    {
        try { action(); }
        catch (AppError ex) when (ex.Code == code) { return; }
        throw new InvalidOperationException("Expected rejection: " + code);
    }

    private static void KeyTests(string directory)
    {
        var keys = new KeyStore(Path.Combine(directory, "keys"));
        Reject(() => keys.Read(), "not_configured");
        keys.Save(FakeKey);
        Check(keys.Read() == FakeKey, "DPAPI round trip failed");
        Check(!Encoding.UTF8.GetString(File.ReadAllBytes(keys.KeyPath)).Contains(FakeKey), "Plaintext persisted");
        keys.Save(FakeKey + "-replacement");
        Check(keys.Read() == FakeKey + "-replacement", "Atomic replacement failed");
        Reject(() => keys.Save("bad\nvalue"), "invalid_key");
        File.WriteAllBytes(keys.KeyPath, [1, 2, 3]);
        Reject(() => keys.Read(), "key_unavailable");
        keys.Delete();
        Check(!keys.Exists, "Local deletion failed");
    }

    private static GenerateRequest Request(string directory, string prompt = "GOOD") =>
        new("sound-effect", prompt, Path.Combine(directory, Guid.NewGuid() + ".wav"));

    private static string SaveRequest(string directory, GenerateRequest request)
    {
        var file = Path.Combine(directory, Guid.NewGuid() + ".json");
        File.WriteAllText(file, JsonSerializer.Serialize(request, GenerateRequest.Json));
        return file;
    }

    private static void RequestTests(string directory)
    {
        var good = Request(directory);
        Check(GenerateRequest.Load(SaveRequest(directory, good)) == good, "Valid request changed");
        Reject(() => (good with { Kind = "search" }).Validate(), "invalid_request");
        Reject(() => (good with { Prompt = "" }).Validate(), "invalid_request");
        (good with { Prompt = new string('文', 10000) }).Validate();
        Reject(() => (good with { Prompt = new string('文', 10001) }).Validate(), "invalid_request");
        Reject(() => (good with { Output = "relative.wav" }).Validate(), "invalid_output");
        Reject(() => (good with { Output = "\\\\server\\share\\audio.wav" }).Validate(), "invalid_output");
        Reject(() => (good with { Output = "C:\\out.wav:secret.wav" }).Validate(), "invalid_output");
        Reject(() => (good with { Format = "mp3" }).Validate(), "invalid_output");
        File.WriteAllText(good.Output, "existing");
        Reject(() => good.Validate(), "output_exists");
        var json = SaveRequest(directory, Request(directory));
        var content = File.ReadAllText(json);
        File.WriteAllText(json, content[..^1] + ",\"apiKey\":\"test\"}");
        Reject(() => GenerateRequest.Load(json), "invalid_request");
        File.WriteAllText(json, content[..^1] + ",\"kind\":\"speech\"}");
        Reject(() => GenerateRequest.Load(json), "invalid_request");
    }

    private static void RunnerTests(string directory)
    {
        var keys = new KeyStore(Path.Combine(directory, "runner-keys"));
        keys.Save(FakeKey);
        var executable = Environment.ProcessPath!;
        var hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(executable)));
        var runner = new SpeechRunner(executable, hash);
        var info = runner.CreateStartInfo(Path.Combine(directory, "prompt.txt"), Path.Combine(directory, "audio.wav"), "wav", FakeKey);
        Check(!info.UseShellExecute && info.CreateNoWindow, "Unsafe process launch");
        Check(!info.ArgumentList.Any(a => a.Contains(FakeKey)), "Secret in argv");
        Check(info.Environment["VOLCENGINE_ARK_API_KEY"] == FakeKey, "Child missing credential");
        Check(info.ArgumentList.Contains(GenerateRequest.Model), "Wrong model");
        Check(!info.ArgumentList.Contains("--force"), "Overwrite enabled");
        var good = Request(directory);
        using var output = new StringWriter();
        Check(Plugin.Run(["generate", "--request", SaveRequest(directory, good)], keys, runner, output, default) == 0, "Generation failed");
        Check(File.Exists(good.Output), "Result absent");
        Check(!output.ToString().Contains(FakeKey), "Raw stdout or stderr leaked");
        var failed = Request(directory, "FAIL");
        output.GetStringBuilder().Clear();
        Check(Plugin.Run(["generate", "--request", SaveRequest(directory, failed)], keys, runner, output, default) == 1, "Failure accepted");
        Check(!File.Exists(failed.Output) && !output.ToString().Contains(FakeKey), "Failure leaked data");
        Reject(() => new SpeechRunner(executable, "00").Generate(Request(directory), keys, default).GetAwaiter().GetResult(), "backend_unavailable");
        var slow = new SpeechRunner(executable, hash, TimeSpan.FromMilliseconds(200));
        Reject(() => slow.Generate(Request(directory, "WAIT"), keys, default).GetAwaiter().GetResult(), "outcome_unknown");
        var destination = Path.Combine(directory, "occupied.wav");
        var collision = Request(directory, "COLLISION|" + destination) with { Output = destination };
        try { runner.Generate(collision, keys, default).GetAwaiter().GetResult(); throw new Exception("Overwrite race accepted"); }
        catch (AppError ex) when (ex.Code == "save_failed")
        {
            Check(File.ReadAllText(destination) == "keep", "Overwrote existing destination");
            var recovered = ex.Message.Split('：')[^1];
            Check(File.Exists(recovered), "Generated audio lost after save failure");
            Directory.Delete(Path.GetDirectoryName(recovered)!, recursive: true);
        }
        Check(Environment.GetEnvironmentVariable("VOLCENGINE_ARK_API_KEY") != FakeKey, "Parent environment mutated");
    }

    private static void LayoutTests(string directory)
    {
        var keys = new KeyStore(Path.Combine(directory, "ui-keys"));
        keys.Save(FakeKey);
        using var form = new SettingsForm(keys);
        _ = form.Handle;
        form.PerformLayout();
        Check(form.AutoScaleMode == AutoScaleMode.Dpi, "DPI scaling disabled");
        Check(form.KeyInput.UseSystemPasswordChar && form.KeyInput.Text == "", "Saved key exposed in UI");
        Check(form.KeyInput.AccessibleName == "方舟 API 密钥", "Input label missing");
        Check(form.SaveButton.TabIndex < form.RemoveButton.TabIndex && form.RemoveButton.TabIndex < form.CloseButton.TabIndex, "Bad tab order");
        Check(form.CancelButton == form.CloseButton && !form.SaveButton.Enabled, "Cancel or save state invalid");
        Check(Math.Abs(form.ClientSize.Width * 96.0 / form.DeviceDpi - 560) < 3, "Logical form width changed at current DPI");
        Check(form.LoginButton.AccessibleName == "登录火山引擎" && form.LoginStatus.AccessibleName == "登录状态"
            && form.LoginStatus.ReadOnly && form.LoginStatus.TabIndex < form.LoginButton.TabIndex, "Login keyboard flow invalid");
        foreach (var button in new[] { form.SaveButton, form.RemoveButton, form.CloseButton, form.LoginButton })
        {
            Check(button.Parent!.ClientRectangle.Contains(button.Bounds), "Button clipped");
            var measured = TextRenderer.MeasureText(button.Text, button.Font);
            Check(button.Width >= measured.Width && button.Height >= measured.Height, "Button text clipped");
        }
        Console.WriteLine("Layout DPI: " + form.DeviceDpi);
    }

    private static int FakeChild(string[] args)
    {
        string Value(string option) => args[Array.IndexOf(args, option) + 1];
        var key = Environment.GetEnvironmentVariable("VOLCENGINE_ARK_API_KEY");
        Console.WriteLine(key);
        Console.Error.WriteLine(key);
        if (key != FakeKey || args.Contains(FakeKey)) return 88;
        var prompt = File.ReadAllText(Value("--prompt-file"));
        var parts = prompt.Split('|', 2);
        var mode = parts[0];
        var attempt = 1;
        if (parts.Length == 2 && mode != "COLLISION")
        {
            attempt = File.Exists(parts[1]) ? int.Parse(File.ReadAllText(parts[1])) + 1 : 1;
            File.WriteAllText(parts[1], attempt.ToString());
        }
        if (mode is "REFERENCES" or "REFERENCEFLAKY" && !CheckChildReferences(args, parts[1])) return 89;
        if (mode is "FLAKY" or "REFERENCEFLAKY" && attempt == 1)
        {
            Console.Error.WriteLine(JsonSerializer.Serialize(new { error = new { code = "RateLimitExceeded.EndpointRPMExceeded", message = FakeKey } }));
            return 17;
        }
        if (mode == "PERMANENT")
        {
            Console.Error.WriteLine(JsonSerializer.Serialize(new { error = new { code = "AccessDenied", message = FakeKey } }));
            return 17;
        }
        if (mode == "FAIL") return 17;
        if (mode == "WAIT") Thread.Sleep(15000);
        if (mode == "BAD") { File.WriteAllText(Value("--output"), "not an audio file"); return 0; }
        if (prompt.StartsWith("COLLISION|")) File.WriteAllText(prompt[10..], "keep");
        WriteWav(Value("--output"));
        return mode == "EXITWITHFILE" ? 17 : 0;
    }

    private static void WriteWav(string path)
    {
        using var file = new BinaryWriter(File.Create(path));
        file.Write("RIFF"u8); file.Write(44); file.Write("WAVEfmt "u8); file.Write(16);
        file.Write((short)1); file.Write((short)1); file.Write(8000); file.Write(16000);
        file.Write((short)2); file.Write((short)16); file.Write("data"u8); file.Write(8); file.Write(0L);
    }
}
