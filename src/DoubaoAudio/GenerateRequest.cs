using System.Text.Json;
using System.Text.Json.Serialization;

namespace DoubaoAudio;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record GenerateRequest(string Kind, string Prompt, string Output, string Format = "wav",
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] MediaReference[]? References = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Model = null)
{
    internal const string DefaultModel = "doubao-seed-audio-1-5-261128";
    internal const string LegacyModel = "seed-audio-1.0";
    internal string EffectiveModel => ResolveModel(Model);
    internal bool UsesSpeech => EffectiveModel == LegacyModel;
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    internal static string ResolveModel(string? model) => model switch
    {
        null or "1.5" => DefaultModel,
        "1.0" => LegacyModel,
        _ => throw new AppError("invalid_request", "model 仅支持 1.5 或 1.0；省略时使用 1.5。")
    };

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
        var maximumPrompt = UsesSpeech ? 3000 : 10000;
        if (string.IsNullOrWhiteSpace(Prompt) || Prompt.Length > maximumPrompt || Prompt.Contains('\0'))
            throw new AppError("invalid_request", $"当前模型的完整提示词须为 1 至 {maximumPrompt} 个字符；请先分段。");
        if (Format is not ("wav" or "mp3"))
            throw new AppError("invalid_request", "仅支持 wav 和 mp3。");
        MediaReference.ValidateAll(References, UsesSpeech);
        if (string.IsNullOrWhiteSpace(Output) || Output.Length < 4 || !char.IsAsciiLetter(Output[0])
            || Output[1] != ':' || !Path.IsPathFullyQualified(Output)
            || Output[2] is not ('\\' or '/') || Output[2..].Contains(':')
            || !string.Equals(Path.GetExtension(Output), "." + Format, StringComparison.OrdinalIgnoreCase))
            throw new AppError("invalid_output", "请提供本机磁盘上的绝对输出路径，扩展名与 format 一致。");
        if (checkOutput && (File.Exists(Output) || Directory.Exists(Output)))
            throw new AppError("output_exists", "输出路径已存在，请选择一个新文件名。");
    }
}
