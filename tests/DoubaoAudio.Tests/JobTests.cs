using System.Security.Cryptography;
using System.Text.Json;
using DoubaoAudio;
using Plugin = DoubaoAudio.Program;

namespace DoubaoAudio.Tests;

internal static partial class Program
{
    private static (string Path, GenerateRequest[] Segments, KeyStore Keys, SpeechRunner Runner) Job(string root, params string[] modes)
    {
        var directory = Directory.CreateDirectory(Path.Combine(root, Guid.NewGuid().ToString("N"))).FullName;
        var segments = modes.Select((mode, index) => new GenerateRequest("speech", mode + "|" + Path.Combine(directory, index + ".count"),
            Path.Combine(directory, index + ".wav"))).ToArray();
        var path = Path.Combine(directory, "job.json");
        File.WriteAllText(path, JsonSerializer.Serialize(new JobRequest(segments), GenerateRequest.Json));
        var keys = new KeyStore(Path.Combine(directory, "keys"));
        keys.Save(FakeKey);
        var executable = Environment.ProcessPath!;
        return (path, segments, keys, new SpeechRunner(executable, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(executable)))));
    }

    private static int Count(GenerateRequest segment)
    {
        var path = segment.Prompt.Split('|', 2)[1];
        return File.Exists(path) ? int.Parse(File.ReadAllText(path)) : 0;
    }

    private static void JobPolicyTests(string directory)
    {
        var job = Job(directory, "GOOD");
        Check(!RetryPolicy.Load(job.Keys).RetryUnknown, "Default policy widened consent");
        using var output = new StringWriter();
        Check(Plugin.Run(["retry-policy", "--unknown", "retry"], job.Keys, job.Runner, output, default) == 0, "Policy save failed");
        Check(RetryPolicy.Load(job.Keys).RetryUnknown, "Policy did not persist");
        Check(Plugin.Run(["status"], job.Keys, job.Runner, output, default) == 0 && Count(job.Segments[0]) == 0, "Status generated audio");
        Check(Plugin.Run(["retry-policy", "--unknown", "pause"], job.Keys, job.Runner, output, default) == 0
            && !RetryPolicy.Load(job.Keys).RetryUnknown, "Policy revocation failed");
        File.WriteAllText(RetryPolicy.FilePath(job.Keys), "{\"retryUnknown\":true,\"retryUnknown\":false}");
        Reject(() => RetryPolicy.Load(job.Keys), "invalid_policy");
        File.WriteAllText(job.Path, "{\"segments\":[]}");
        Reject(() => JobRequest.Load(job.Path), "invalid_request");
        File.WriteAllText(job.Path, "{\"segments\":[{\"kind\":\"speech\",\"kind\":\"speech\"}]}");
        Reject(() => JobRequest.Load(job.Path), "invalid_request");
        Check(Count(job.Segments[0]) == 0, "Invalid requests submitted");
        Check(ServiceFailure.Classify("{\"error\":{\"code\":\"QuotaExceeded\"}}") == "service_rejected", "Quota treated as transient");
        Check(ServiceFailure.Classify("Error: upstream response: {\"error\":{\"code\":\"AccessDenied\"}}") == "service_rejected", "Wrapped error lost classification");
        Check(ServiceFailure.Classify("{\"error\":{\"code\":\"InternalServiceError\"}}") == "generation_failed", "5xx treated as definitely unbilled");
    }

    private static void JobCompletionTests(string directory)
    {
        var job = Job(directory, "GOOD", "FLAKY", "GOOD");
        var result = AudioJob.Run(job.Path, job.Keys, job.Runner, new(), default, TimeSpan.Zero).GetAwaiter().GetResult();
        Check(result.Status == "completed" && result.Completed == 3 && result.ExtraAttempts == 1 && result.Missing.Length == 0, "Incomplete job passed");
        Check(result.Outputs.SequenceEqual(job.Segments.Select(segment => segment.Output)), "Segment order changed");
        Check(job.Segments.Select(Count).SequenceEqual(new[] { 1, 2, 1 }), "Successful segments retried");
        var again = AudioJob.Run(job.Path, job.Keys, job.Runner, new(true), default, TimeSpan.Zero).GetAwaiter().GetResult();
        Check(again.Status == "completed" && job.Segments.Select(Count).SequenceEqual(new[] { 1, 2, 1 }), "Resume regenerated results");
        Check(!File.ReadAllText(job.Path + ".progress.json").Contains(FakeKey), "Progress leaked raw diagnostics");
        using (var held = new FileStream(job.Path + ".lock", FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Reject(() => AudioJob.Run(job.Path, job.Keys, job.Runner, new(true), default, TimeSpan.Zero).GetAwaiter().GetResult(), "job_locked");
        File.WriteAllText(job.Segments[0].Output, "replaced");
        Reject(() => AudioJob.Run(job.Path, job.Keys, job.Runner, new(true), default, TimeSpan.Zero).GetAwaiter().GetResult(), "progress_mismatch");
        Check(job.Segments.Select(Count).SequenceEqual(new[] { 1, 2, 1 }), "Changed result caused regeneration");
    }

    private static void JobLimitTests(string directory)
    {
        var job = Job(directory, "FAIL", "FAIL", "FAIL", "FAIL");
        var result = AudioJob.Run(job.Path, job.Keys, job.Runner, new(true), default, TimeSpan.Zero).GetAwaiter().GetResult();
        Check(result.Status == "incomplete" && result.Completed == 0 && result.Missing.Length == 4, "Missing segments hidden");
        Check(result.ExtraAttempts == 5 && job.Segments.Sum(Count) == 9 && job.Segments.All(segment => Count(segment) <= 3), "Retry limit exceeded");
        AudioJob.Run(job.Path, job.Keys, job.Runner, new(true), default, TimeSpan.Zero, resume: true).GetAwaiter().GetResult();
        Check(job.Segments.Sum(Count) == 9, "Explicit resume reset retry budget");
        var one = Job(directory, "FAIL");
        result = AudioJob.Run(one.Path, one.Keys, one.Runner, new(true), default, TimeSpan.Zero).GetAwaiter().GetResult();
        Check(result.ExtraAttempts == 2 && Count(one.Segments[0]) == 3, "Per-segment limit wrong");
    }

    private static void JobUnknownTests(string directory)
    {
        var job = Job(directory, "FAIL");
        AudioJob.Run(job.Path, job.Keys, job.Runner, new(), default, TimeSpan.Zero).GetAwaiter().GetResult();
        Check(Count(job.Segments[0]) == 1, "Unknown outcome retried without policy");
        AudioJob.Run(job.Path, job.Keys, job.Runner, new(), default, TimeSpan.Zero, resume: true).GetAwaiter().GetResult();
        Check(Count(job.Segments[0]) == 1, "Resume bypassed unknown policy");
        AudioJob.Run(job.Path, job.Keys, job.Runner, new(true), default, TimeSpan.Zero).GetAwaiter().GetResult();
        Check(Count(job.Segments[0]) == 3, "Approved unknown outcome did not retry");
        var slow = Job(directory, "WAIT");
        var executable = Environment.ProcessPath!;
        var runner = new SpeechRunner(executable, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(executable))), TimeSpan.FromMilliseconds(600));
        var result = AudioJob.Run(slow.Path, slow.Keys, runner, new(true), default, TimeSpan.Zero).GetAwaiter().GetResult();
        Check(result.Status == "incomplete" && result.ExtraAttempts == 2 && Count(slow.Segments[0]) == 3, "Timeout budget not enforced");
        var bad = Job(directory, "BAD");
        result = AudioJob.Run(bad.Path, bad.Keys, bad.Runner, new(true), default, TimeSpan.Zero).GetAwaiter().GetResult();
        Check(result.Completed == 0 && !File.Exists(bad.Segments[0].Output), "Nonempty invalid audio accepted");
    }

    private static void JobStopTests(string directory)
    {
        var job = Job(directory, "PERMANENT", "GOOD");
        var result = AudioJob.Run(job.Path, job.Keys, job.Runner, new(true), default, TimeSpan.Zero).GetAwaiter().GetResult();
        Check(result.Status == "incomplete" && Count(job.Segments[0]) == 1 && Count(job.Segments[1]) == 0, "Permanent failure repeated");
        AudioJob.Run(job.Path, job.Keys, job.Runner, new(true), default, TimeSpan.Zero).GetAwaiter().GetResult();
        Check(Count(job.Segments[0]) == 1 && Count(job.Segments[1]) == 0, "Paused job resumed implicitly");
        var cancelled = Job(directory, "WAIT", "GOOD");
        using var token = new CancellationTokenSource(TimeSpan.FromMilliseconds(600));
        result = AudioJob.Run(cancelled.Path, cancelled.Keys, cancelled.Runner, new(true), token.Token, TimeSpan.Zero).GetAwaiter().GetResult();
        Check(result.Status == "cancelled" && Count(cancelled.Segments[0]) == 1 && Count(cancelled.Segments[1]) == 0, "Cancel submitted more work");
        result = AudioJob.Run(cancelled.Path, cancelled.Keys, cancelled.Runner, new(true), default, TimeSpan.Zero).GetAwaiter().GetResult();
        Check(result.Status == "cancelled" && Count(cancelled.Segments[0]) == 1 && Count(cancelled.Segments[1]) == 0, "Cancelled job resumed implicitly");
    }

    private static void JobRecoveryTests(string directory)
    {
        var job = Job(directory, "EXITWITHFILE");
        var result = AudioJob.Run(job.Path, job.Keys, job.Runner, new(), default, TimeSpan.Zero).GetAwaiter().GetResult();
        Check(result.Status == "completed" && Count(job.Segments[0]) == 1 && result.ExtraAttempts == 0, "Local result regenerated");
        var progress = JsonSerializer.Deserialize<JobProgress>(File.ReadAllText(job.Path + ".progress.json"), GenerateRequest.Json)!;
        progress.Segments[0].State = "running";
        progress.Segments[0].OutputHash = null;
        File.WriteAllText(job.Path + ".progress.json", JsonSerializer.Serialize(progress, GenerateRequest.Json));
        result = AudioJob.Run(job.Path, job.Keys, job.Runner, new(), default, TimeSpan.Zero).GetAwaiter().GetResult();
        Check(result.Status == "completed" && Count(job.Segments[0]) == 1, "Crash after save repeated generation");
        var source = Path.Combine(job.Path + ".work", "0001", "1", "audio.wav");
        var occupied = job.Segments[0] with { Output = Path.Combine(Path.GetDirectoryName(job.Path)!, "occupied.wav") };
        File.WriteAllText(occupied.Output, "keep");
        Reject(() => AudioArtifact.Recover(source, occupied), "output_exists");
        Check(File.ReadAllText(occupied.Output) == "keep", "Recovery overwrote unrelated file");
        var changed = new JobRequest([job.Segments[0] with { Prompt = "different" }]);
        File.WriteAllText(job.Path, JsonSerializer.Serialize(changed, GenerateRequest.Json));
        Reject(() => AudioJob.Run(job.Path, job.Keys, job.Runner, new(true), default, TimeSpan.Zero).GetAwaiter().GetResult(), "progress_mismatch");
    }
}
