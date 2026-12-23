using System.Text.Json;

namespace DoubaoAudio;

internal sealed record RetryPolicy(bool RetryUnknown = false)
{
    internal const int MaximumAttempts = 3;
    internal const int MaximumExtraAttempts = 5;

    internal static string FilePath(KeyStore keys) => Path.Combine(Path.GetDirectoryName(keys.KeyPath)!, "retry-policy.json");

    internal static RetryPolicy Load(KeyStore keys)
    {
        var path = FilePath(keys);
        if (!File.Exists(path)) return new();
        try
        {
            if (new FileInfo(path).Length > 1024) throw new JsonException();
            using var document = JsonDocument.Parse(File.ReadAllBytes(path));
            var fields = document.RootElement.EnumerateObject().ToArray();
            if (fields.Length != 1 || fields[0].Name != "retryUnknown"
                || fields[0].Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) throw new JsonException();
            return new(fields[0].Value.GetBoolean());
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or InvalidOperationException)
        { throw new AppError("invalid_policy", "长期补做设置无法读取，请重新设置；本次未提交。"); }
    }

    internal void Save(KeyStore keys)
    {
        var path = FilePath(keys);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(this, GenerateRequest.Json));
            File.Move(temporary, path, overwrite: true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
