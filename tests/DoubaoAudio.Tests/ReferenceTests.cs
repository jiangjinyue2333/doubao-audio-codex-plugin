using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DoubaoAudio;
using Plugin = DoubaoAudio.Program;

namespace DoubaoAudio.Tests;

internal static partial class Program
{
    private static MediaReference[] References(string root)
    {
        var directory = Directory.CreateDirectory(Path.Combine(root, Guid.NewGuid().ToString("N"))).FullName;
        var audio = Path.Combine(directory, "参考 音频.wav");
        var video = Path.Combine(directory, "参考 视频.mov");
        WriteWav(audio);
        File.WriteAllBytes(video, Convert.FromHexString("00000018667479707174202000000000717420206D703432"));
        return [new(AudioFile: audio), new(VideoFile: video), new(AudioUrl: "https://example.com/voice.mp3?token=test-only-reference")];
    }

    private static void ReferenceValidationTests(string directory)
    {
        var references = References(directory);
        var request = Request(directory) with { References = references };
        var loaded = GenerateRequest.Load(SaveRequest(directory, request));
        Check(loaded.References!.SequenceEqual(references), "Reference order or values changed");
        var maximum = Enumerable.Repeat(references[0], 6).Append(references[1]).ToArray();
        (request with { References = maximum }).Validate();
        (request with { References = [new(VideoUrl: "https://example.com/video.mp4")] }).Validate();
        foreach (var invalid in new MediaReference[][] {
            [null!], [new()], [new(AudioFile: references[0].AudioFile, AudioUrl: "https://example.com/voice.wav")],
            [new(AudioFile: "")], [new(AudioFile: "relative.wav")], [new(AudioFile: "\\\\server\\share\\voice.wav")],
            [new(AudioFile: "C:\\voice.wav:secret.wav")], [new(AudioFile: Path.Combine(directory, "absent.wav"))],
            [new(AudioFile: references[1].VideoFile)], [new(VideoFile: references[0].AudioFile)],
            [new(AudioUrl: "http://example.com/voice.wav")], [new(AudioUrl: "file:///C:/voice.wav")],
            [new(AudioUrl: "https://user:password@example.com/voice.wav")], [new(AudioUrl: "https://example.com/voice.wav#fragment")],
            [new(AudioUrl: "https://example.com/voice\n.wav")],
            Enumerable.Repeat(references[0], 7).ToArray(), [references[1], references[1]], maximum.Append(references[0]).ToArray() })
            Reject(() => (request with { References = invalid }).Validate(), "invalid_reference");
        foreach (var (extension, length) in new[] { ("wav", 15_000_001L), ("mp4", 200_000_001L), ("mp3", 0L) })
        {
            var path = Path.Combine(directory, Guid.NewGuid() + "." + extension);
            using (var file = File.Create(path)) file.SetLength(length);
            var reference = extension == "mp4" ? new MediaReference(VideoFile: path) : new MediaReference(AudioFile: path);
            Reject(() => (request with { References = [reference] }).Validate(), "invalid_reference");
            File.Delete(path);
        }
        var json = SaveRequest(directory, request);
        var original = File.ReadAllText(json);
        foreach (var replacement in new[] { "\"audioFile\":\"\",\"audioFile\":", "\"unknown\":true,\"audioFile\":" })
        {
            var changed = original.Replace("\"audioFile\":", replacement);
            File.WriteAllText(json, changed);
            Reject(() => GenerateRequest.Load(json), "invalid_request");
            File.WriteAllText(json, "{\"segments\":[" + changed + "]}");
            Reject(() => JobRequest.Load(json), "invalid_request");
        }
        using (var held = new ReferenceFiles(references))
        {
            try { using var writer = File.OpenWrite(references[0].AudioFile!); throw new Exception("Reference not locked"); }
            catch (IOException) { }
        }
        using var released = File.OpenWrite(references[0].AudioFile!);
    }

    private static void ExpectReferences(string counter, MediaReference[] references) =>
        File.WriteAllText(counter + ".references.json", JsonSerializer.Serialize(references, GenerateRequest.Json));

    private static bool CheckChildReferences(string[] args, string counter)
    {
        var optionIndex = Array.IndexOf(args, "--references-file");
        if (optionIndex < 0 || optionIndex + 1 >= args.Length) return false;
        var path = args[optionIndex + 1];
        File.WriteAllText(counter + ".references-path", path);
        var actual = File.ReadAllText(path);
        var received = JsonSerializer.Deserialize<MediaReference[]>(actual, GenerateRequest.Json)!;
        var expected = JsonSerializer.Deserialize<MediaReference[]>(File.ReadAllText(counter + ".references.json"), GenerateRequest.Json)!;
        if (received.Length != expected.Length) return false;
        for (var index = 0; index < expected.Length; index++)
        {
            var reference = expected[index];
            if (reference.AudioFile is not null)
            {
                var prefix = Path.GetExtension(reference.AudioFile).Equals(".wav", StringComparison.OrdinalIgnoreCase)
                    ? "data:audio/wav;base64," : "data:audio/mpeg;base64,";
                if (received[index].AudioFile is not null || received[index].VideoFile is not null || received[index].VideoUrl is not null
                    || received[index].AudioUrl != prefix + Convert.ToBase64String(File.ReadAllBytes(reference.AudioFile))) return false;
            }
            else if (received[index] != reference) return false;
            if (reference.LocalPath is null) continue;
            using (var reader = File.OpenRead(reference.LocalPath))
                if (reader.Length == 0) return false;
            try { using var writer = File.OpenWrite(reference.LocalPath); return false; }
            catch (IOException) { }
        }
        return true;
    }

    private static void ReferenceRunnerTests(string directory)
    {
        var references = References(directory);
        foreach (var selection in new[] { new[] { references[0] }, new[] { references[1] }, references,
            new[] { references[2], new MediaReference(VideoUrl: "https://example.com/video.mp4") } })
        {
            var job = Job(directory, "REFERENCES");
            var request = job.Segments[0] with { References = selection };
            var counter = request.Prompt.Split('|', 2)[1];
            ExpectReferences(counter, selection);
            using var output = new StringWriter();
            Check(Plugin.Run(["generate", "--request", SaveRequest(directory, request)], job.Keys, job.Runner, output, default) == 0,
                "Reference generation failed");
            Check(File.Exists(request.Output) && Count(request) == 1, "Reference output absent or repeated");
            Check(!File.Exists(File.ReadAllText(counter + ".references-path")), "Temporary references retained");
            Check(!output.ToString().Contains("test-only-reference") && !output.ToString().Contains(FakeKey), "Private input leaked");
        }
    }

    private static void ReferenceJobTests(string directory)
    {
        var job = Job(directory, "REFERENCEFLAKY", "GOOD");
        var references = References(directory);
        job.Segments[0] = job.Segments[0] with { References = references };
        ExpectReferences(job.Segments[0].Prompt.Split('|', 2)[1], references);
        File.WriteAllText(job.Path, JsonSerializer.Serialize(new JobRequest(job.Segments), GenerateRequest.Json));
        var result = AudioJob.Run(job.Path, job.Keys, job.Runner, new(), default, TimeSpan.Zero).GetAwaiter().GetResult();
        Check(result.Status == "completed" && result.ExtraAttempts == 1 && job.Segments.Select(Count).SequenceEqual(new[] { 2, 1 }),
            "Reference retry lost inputs or exceeded budget");
        Check(!Directory.EnumerateFiles(job.Path + ".work", "references.json", SearchOption.AllDirectories).Any(), "References retained in work area");
        Check(!File.ReadAllText(job.Path + ".progress.json").Contains("test-only-reference"), "Reference URL persisted in progress");
        result = AudioJob.Run(job.Path, job.Keys, job.Runner, new(true), default, TimeSpan.Zero).GetAwaiter().GetResult();
        Check(result.Status == "completed" && Count(job.Segments[0]) == 2, "Completed references resubmitted");
        var audio = references[0].AudioFile!;
        var bytes = File.ReadAllBytes(audio);
        bytes[^1] = 1;
        File.WriteAllBytes(audio, bytes);
        Reject(() => AudioJob.Run(job.Path, job.Keys, job.Runner, new(true), default, TimeSpan.Zero).GetAwaiter().GetResult(), "progress_mismatch");
        Check(Count(job.Segments[0]) == 2, "Changed reference resubmitted");
        bytes[^1] = 0;
        File.WriteAllBytes(audio, bytes);
        references[2] = new(AudioUrl: "https://example.com/changed.mp3");
        File.WriteAllText(job.Path, JsonSerializer.Serialize(new JobRequest(job.Segments), GenerateRequest.Json));
        Reject(() => AudioJob.Run(job.Path, job.Keys, job.Runner, new(true), default, TimeSpan.Zero).GetAwaiter().GetResult(), "progress_mismatch");
    }

    private static void LegacyJobReferenceCompatibilityTests(string directory)
    {
        var job = Job(directory, "FAIL");
        var legacy = JsonSerializer.Serialize(new { segments = job.Segments.Select(s => new { kind = s.Kind, prompt = s.Prompt,
            output = s.Output, format = s.Format }) }, GenerateRequest.Json);
        Check(File.ReadAllText(job.Path) == legacy, "Optional references changed legacy serialization");
        var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(legacy)));
        var progress = new JobProgress(fingerprint, [new() { Attempts = 1, State = "failed", Code = "generation_failed" }]);
        File.WriteAllText(job.Path + ".progress.json", JsonSerializer.Serialize(progress, GenerateRequest.Json));
        var result = AudioJob.Run(job.Path, job.Keys, job.Runner, new(true), default, TimeSpan.Zero).GetAwaiter().GetResult();
        Check(result.Status == "incomplete" && result.ExtraAttempts == 2 && Count(job.Segments[0]) == 2, "Legacy progress or budget lost");
    }
}
