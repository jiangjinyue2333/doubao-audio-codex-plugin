using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DoubaoAudio;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record JobRequest(GenerateRequest[] Segments)
{
    internal static JobRequest Load(string path)
    {
        if (!Path.IsPathFullyQualified(path) || path.Length < 4 || !char.IsAsciiLetter(path[0])
            || path[1] != ':' || path[2..].Contains(':'))
            throw new AppError("invalid_request", "请提供本机磁盘上的任务 JSON 绝对路径。");
        try
        {
            if (new FileInfo(path).Length > 8388608) throw new JsonException();
            using var document = JsonDocument.Parse(File.ReadAllBytes(path));
            CheckDuplicates(document.RootElement);
            var request = document.RootElement.Deserialize<JobRequest>(GenerateRequest.Json) ?? throw new JsonException();
            if (request.Segments is null || request.Segments.Length is < 1 or > 1000) throw new JsonException();
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var segment in request.Segments)
            {
                if (segment is null) throw new JsonException();
                segment.Validate(checkOutput: false);
                if (!paths.Add(Path.GetFullPath(segment.Output))) throw new JsonException();
            }
            return request;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        { throw new AppError("invalid_request", "任务 JSON 无效；需包含 1 至 1000 段，输出路径不能重复。"); }
    }

    internal static void CheckDuplicates(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var property in value.EnumerateObject())
            {
                if (!names.Add(property.Name)) throw new JsonException();
                CheckDuplicates(property.Value);
            }
        }
        else if (value.ValueKind == JsonValueKind.Array)
            foreach (var item in value.EnumerateArray()) CheckDuplicates(item);
    }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed class SegmentProgress
{
    public int Attempts { get; set; }
    public string State { get; set; } = "pending";
    public string Code { get; set; } = "";
    public string? OutputHash { get; set; }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record JobProgress(string Fingerprint, SegmentProgress[] Segments)
{
    public bool Cancelled { get; set; }
    public bool Paused { get; set; }
    public bool MediaLoginRequired { get; set; }
}
internal sealed record JobResult(string Status, int Completed, int Total, int ExtraAttempts,
    int[] Missing, string[] Outputs, object[] Errors, bool NeedsMediaLogin, string[] Models);

internal static class AudioJob
{
    internal static async Task<JobResult> Run(string path, KeyStore keys, SpeechRunner runner,
        RetryPolicy policy, CancellationToken cancellation, TimeSpan? retryDelay = null, bool resume = false)
    {
        var request = JobRequest.Load(path);
        using var jobLock = Lock(path + ".lock");
        // Keep local references unchanged across uploads and retries, including other processes.
        using var references = new ReferenceFiles(request.Segments.SelectMany(segment => segment.References ?? []));
        var progressPath = path + ".progress.json";
        var work = path + ".work";
        var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            JsonSerializer.Serialize(request, GenerateRequest.Json) + references.ContentHashes())));
        var progress = LoadProgress(progressPath, fingerprint, request);
        if (progress.Cancelled && !resume) return Result("cancelled");
        if (progress.Paused && !resume) return Result("incomplete");
        if (resume) { progress.Cancelled = false; progress.Paused = false; progress.MediaLoginRequired = false; }
        if (resume)
            foreach (var row in progress.Segments.Where(row => row.State != "completed" && row.Attempts > 0))
            {
                row.State = "failed";
                if (row.Code == "cancelled") row.Code = "outcome_unknown";
                else if (!CanRetry(row.Code, policy) && row.Code is not ("outcome_unknown" or "generation_failed" or "invalid_audio"))
                    row.Code = "resume_requested";
            }
        foreach (var row in progress.Segments.Where(row => row.State == "running"))
        { row.State = "failed"; row.Code = "outcome_unknown"; }
        Save(progressPath, progress);

        bool attempted;
        do
        {
            attempted = false;
            for (var index = 0; index < request.Segments.Length; index++)
            {
                if (cancellation.IsCancellationRequested) return Result("cancelled");
                var segment = request.Segments[index];
                var row = progress.Segments[index];
                if (row.State == "completed") continue;
                var previous = Path.Combine(work, (index + 1).ToString("D4"), row.Attempts.ToString());
                if (row.Attempts > 0 && File.Exists(Path.Combine(previous, "audio." + segment.Format)))
                {
                    try
                    {
                        AudioArtifact.Recover(Path.Combine(previous, "audio." + segment.Format), segment);
                        Complete(row, segment);
                        continue;
                    }
                    catch (AppError ex) when (ex.Code == "invalid_audio") { }
                    catch (Exception ex) when (ex is AppError or IOException or UnauthorizedAccessException)
                    { row.State = "blocked"; row.Code = "save_failed"; Save(progressPath, progress); continue; }
                }
                if (row.State == "blocked" || row.Attempts >= RetryPolicy.MaximumAttempts
                    || row.Attempts > 0 && (!CanRetry(row.Code, policy) || ExtraAttempts() >= RetryPolicy.MaximumExtraAttempts)) continue;
                if (row.Attempts > 0)
                {
                    try { await Task.Delay(retryDelay ?? TimeSpan.FromSeconds(row.Attempts == 1 ? 15 : 60), cancellation); }
                    catch (OperationCanceledException) { return Result("cancelled"); }
                }
                if (cancellation.IsCancellationRequested) return Result("cancelled");
                try { await runner.EnsureMediaLogin(segment, cancellation); }
                catch (OperationCanceledException) { return Result("cancelled"); }
                catch (AppError ex) when (ex.Code == "media_login_required")
                {
                    progress.Paused = true;
                    progress.MediaLoginRequired = true;
                    Save(progressPath, progress);
                    return Result("incomplete");
                }
                row.Attempts++;
                row.State = "running";
                row.Code = "outcome_unknown";
                Save(progressPath, progress);
                attempted = true;
                var workspace = Path.Combine(work, (index + 1).ToString("D4"), row.Attempts.ToString());
                try
                {
                    await runner.Generate(segment, keys, cancellation, workspace, mediaLoginChecked: true);
                    Complete(row, segment);
                }
                catch (Exception ex) when (ex is AppError or OperationCanceledException or IOException or UnauthorizedAccessException)
                {
                    row.State = "failed";
                    row.Code = ex is AppError error ? error.Code : ex is OperationCanceledException ? "cancelled" : "local_failure";
                    Save(progressPath, progress);
                    if (cancellation.IsCancellationRequested || row.Code == "cancelled") return Result("cancelled");
                    if (row.Code is "service_rejected" or "not_configured" or "key_unavailable" or "backend_unavailable"
                        or "local_failure" or "start_failed" or "invalid_reference")
                    { progress.Paused = true; Save(progressPath, progress); return Result("incomplete"); }
                }
            }
        } while (attempted);
        return Result(progress.Segments.All(row => row.State == "completed") ? "completed" : "incomplete");

        int ExtraAttempts() => progress.Segments.Sum(row => Math.Max(0, row.Attempts - 1));
        void Complete(SegmentProgress row, GenerateRequest segment)
        {
            row.OutputHash = AudioArtifact.Verify(segment.Output, segment.Format);
            row.State = "completed";
            row.Code = "";
            Save(progressPath, progress);
        }
        JobResult Result(string status)
        {
            if (status == "cancelled") { progress.Cancelled = true; Save(progressPath, progress); }
            return new(status, progress.Segments.Count(row => row.State == "completed"),
            request.Segments.Length, ExtraAttempts(), progress.Segments.Select((row, index) => (row, index))
                .Where(item => item.row.State != "completed").Select(item => item.index + 1).ToArray(),
            request.Segments.Where((_, index) => progress.Segments[index].State == "completed").Select(segment => segment.Output).ToArray(),
            progress.Segments.Select((row, index) => (row, index)).Where(item => item.row.State != "completed")
                .Select(item => (object)new { segment = item.index + 1, code = item.row.Code, attempts = item.row.Attempts }).ToArray(),
            progress.MediaLoginRequired, request.Segments.Select(segment => segment.EffectiveModel).ToArray());
        }
    }

    private static bool CanRetry(string code, RetryPolicy policy) => code is "transient_failure" or "resume_requested"
        || policy.RetryUnknown && (code is "outcome_unknown" or "generation_failed" or "invalid_audio");

    private static FileStream Lock(string path)
    {
        try { return new(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException) { throw new AppError("job_locked", "该任务正在运行或无法锁定；不要再启动另一份。"); }
    }

    private static JobProgress LoadProgress(string path, string fingerprint, JobRequest request)
    {
        if (!File.Exists(path))
        {
            foreach (var segment in request.Segments) segment.Validate();
            return new(fingerprint, request.Segments.Select(_ => new SegmentProgress()).ToArray());
        }
        try
        {
            if (new FileInfo(path).Length > 1048576) throw new JsonException();
            using var document = JsonDocument.Parse(File.ReadAllBytes(path));
            JobRequest.CheckDuplicates(document.RootElement);
            var progress = document.RootElement.Deserialize<JobProgress>(GenerateRequest.Json) ?? throw new JsonException();
            if (progress.Fingerprint != fingerprint || progress.Segments is null || progress.Segments.Length != request.Segments.Length)
                throw new JsonException();
            for (var index = 0; index < progress.Segments.Length; index++)
            {
                var row = progress.Segments[index];
                if (row is null || row.Attempts is < 0 or > RetryPolicy.MaximumAttempts
                    || row.State is not ("pending" or "running" or "completed" or "failed" or "blocked")) throw new JsonException();
                if (row.Code is not ("" or "outcome_unknown" or "generation_failed" or "transient_failure" or "invalid_audio"
                    or "resume_requested" or "service_rejected" or "not_configured" or "key_unavailable" or "backend_unavailable"
                    or "local_failure" or "start_failed" or "cancelled" or "save_failed" or "output_exists" or "invalid_request"
                    or "invalid_output" or "invalid_reference")) throw new JsonException();
                if (row.State == "completed" && (row.Attempts == 0 || AudioArtifact.Verify(request.Segments[index].Output,
                    request.Segments[index].Format) != row.OutputHash)) throw new JsonException();
            }
            if (progress.Segments.Sum(row => Math.Max(0, row.Attempts - 1)) > RetryPolicy.MaximumExtraAttempts) throw new JsonException();
            return progress;
        }
        catch (Exception ex) when (ex is JsonException or AppError or IOException or UnauthorizedAccessException)
        { throw new AppError("progress_mismatch", "任务清单或已完成产物发生变化；已停止，保留现有文件与次数。请核对原任务。"); }
    }

    private static void Save(string path, JobProgress progress)
    {
        var temporary = path + ".tmp";
        using (var file = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(file, progress, GenerateRequest.Json);
            file.Flush(flushToDisk: true);
        }
        File.Move(temporary, path, overwrite: true);
    }
}
