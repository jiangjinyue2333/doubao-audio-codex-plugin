using System.Text.Json;
using System.Text.Json.Serialization;

namespace DoubaoAudio;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record GenerateRequest(string Kind, string Prompt, string Output, string Format = "wav",
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] MediaReference[]? References = null)
{
    internal const string Model = "doubao-seed-audio-1-5-261128";
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    internal static GenerateRequest Load(string path)
    {
        if (!File.Exists(path) || new FileInfo(path).Length > 131072)
            throw new AppError("invalid_request", "请求文件不存在或超过 128 KiB。");
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllBytes(path));
            if (document.RootElement.ValueKind != JsonValueKind.Object) throw new JsonException();
            JobRequest.CheckDuplicates(document.RootElement);
            var request = document.RootElement.Deserialize<GenerateRequest>(Json) ?? throw new JsonException();
            request.Validate();
            return request;
        }
        catch (JsonException) { throw new AppError("invalid_request", "请求 JSON 无效或包含不支持的字段。"); }
    }

    internal void Validate(bool checkOutput = true)
    {
        if (Kind is not ("speech" or "sound-effect"))
            throw new AppError("invalid_request", "kind 必须是 speech 或 sound-effect。");
        if (string.IsNullOrWhiteSpace(Prompt) || Prompt.Length > 10000 || Prompt.Contains('\0'))
            throw new AppError("invalid_request", "完整提示词须为 1 至 10000 个字符；请先分段，避免服务端截断。");
        if (Format is not ("wav" or "mp3"))
            throw new AppError("invalid_request", "仅支持 wav 和 mp3。");
        MediaReference.ValidateAll(References);
        if (string.IsNullOrWhiteSpace(Output) || Output.Length < 4 || !char.IsAsciiLetter(Output[0])
            || Output[1] != ':' || !Path.IsPathFullyQualified(Output)
            || Output[2] is not ('\\' or '/') || Output[2..].Contains(':')
            || !string.Equals(Path.GetExtension(Output), "." + Format, StringComparison.OrdinalIgnoreCase))
            throw new AppError("invalid_output", "请提供本机磁盘上的绝对输出路径，扩展名与 format 一致。");
        if (checkOutput && (File.Exists(Output) || Directory.Exists(Output)))
            throw new AppError("output_exists", "输出路径已存在，请选择一个新文件名。");
    }
}
