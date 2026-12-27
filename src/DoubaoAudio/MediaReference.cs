using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DoubaoAudio;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record MediaReference(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? AudioFile = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? AudioUrl = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? VideoFile = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? VideoUrl = null)
{
    [JsonIgnore] internal string? LocalPath => AudioFile ?? VideoFile;
    internal static readonly JsonSerializerOptions SubmissionJson = new(GenerateRequest.Json)
        { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    internal MediaReference ForSubmission(bool speech = false) => speech || AudioFile is null ? this : this with
    {
        AudioUrl = "data:" + (Path.GetExtension(AudioFile).Equals(".wav", StringComparison.OrdinalIgnoreCase) ? "audio/wav" : "audio/mpeg")
            + ";base64," + Convert.ToBase64String(File.ReadAllBytes(AudioFile)),
        AudioFile = null
    };

    internal static void ValidateAll(MediaReference[]? references, bool speech = false)
    {
        if (references is null) return;
        if (references.Length > 7 || references.Any(item => item is null))
            throw new AppError("invalid_reference", "参考素材须为最多 6 段音频和 1 段视频。");
        if (speech && (references.Length > 3 || references.Any(item => item.VideoFile is not null || item.VideoUrl is not null)))
            throw new AppError("invalid_reference", "音频 1.0 最多支持 3 段参考音频，不支持参考视频；请调整素材或明确选择其他模型。");
        foreach (var item in references) item.Validate(speech);
        if (references.Count(item => item.AudioFile is not null || item.AudioUrl is not null) > 6
            || references.Count(item => item.VideoFile is not null || item.VideoUrl is not null) > 1)
            throw new AppError("invalid_reference", "参考素材须为最多 6 段音频和 1 段视频。");
    }

    private void Validate(bool speech)
    {
        var sources = new[] { AudioFile, AudioUrl, VideoFile, VideoUrl };
        if (sources.Count(value => value is not null) != 1)
            throw new AppError("invalid_reference", "每项参考素材只能指定 audioFile、audioUrl、videoFile 或 videoUrl 之一。");
        var value = sources.First(source => source is not null)!;
        if (string.IsNullOrWhiteSpace(value) || value.Any(char.IsControl))
            throw new AppError("invalid_reference", "参考素材路径或链接不能为空或包含控制字符。");
        if (LocalPath is null)
        {
            if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps
                || string.IsNullOrEmpty(uri.Host) || uri.UserInfo.Length != 0 || uri.Fragment.Length != 0
                || value.Any(char.IsWhiteSpace))
                throw new AppError("invalid_reference", "参考素材链接须为可直接访问的 HTTPS 地址，不能包含用户名、密码或片段标识。");
            return;
        }
        if (value.Length < 4 || !char.IsAsciiLetter(value[0]) || value[1] != ':'
            || value[2] is not ('\\' or '/') || value[2..].Contains(':') || !Path.IsPathFullyQualified(value))
            throw new AppError("invalid_reference", "参考素材文件须为本机磁盘上的绝对路径。");
        var extension = Path.GetExtension(value).ToLowerInvariant();
        if (AudioFile is not null ? extension is not (".wav" or ".mp3") : extension is not (".mp4" or ".mov"))
            throw new AppError("invalid_reference", "参考音频支持 WAV/MP3，参考视频支持 MP4/MOV。");
        try
        {
            var file = new FileInfo(value);
            var maximum = AudioFile is not null ? (speech ? 10_000_000 : 15_000_000) : 200_000_000;
            if (!file.Exists || file.Length == 0 || file.Length > maximum)
                throw new AppError("invalid_reference", $"参考文件须存在且非空；当前素材大小上限为 {maximum / 1_000_000} MB。");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { throw new AppError("invalid_reference", "无法读取参考文件，请检查文件路径与权限。"); }
    }
}

internal sealed class ReferenceFiles : IDisposable
{
    private readonly List<FileStream> files = [];

    internal ReferenceFiles(IEnumerable<MediaReference> references)
    {
        try
        {
            foreach (var item in references.Where(item => item.LocalPath is not null)
                .DistinctBy(item => item.LocalPath!, StringComparer.OrdinalIgnoreCase))
            {
                var file = File.Open(item.LocalPath!, FileMode.Open, FileAccess.Read, FileShare.Read);
                files.Add(file);
                if (file.Length == 0 || file.Length > (item.AudioFile is not null ? 15_000_000 : 200_000_000))
                    throw new AppError("invalid_reference", "参考文件大小已改变，请核对原素材。");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or AppError)
        {
            Dispose();
            throw new AppError("invalid_reference", "无法锁定参考文件，请关闭写入该文件的程序并核对路径与权限。");
        }
    }

    internal string ContentHashes()
    {
        var hashes = new StringBuilder();
        foreach (var file in files)
        {
            file.Position = 0;
            hashes.Append('\n').Append(Convert.ToHexString(SHA256.HashData(file)));
        }
        return hashes.ToString();
    }

    public void Dispose()
    {
        foreach (var file in files) file.Dispose();
    }
}
