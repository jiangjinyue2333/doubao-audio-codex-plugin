using System.Text;
using System.Text.Json;

namespace DoubaoAudio;

internal static class ServiceFailure
{
    internal static async Task<string> ReadAsync(StreamReader reader) => Classify(await ReadTextAsync(reader));

    internal static async Task<string> ReadTextAsync(StreamReader reader)
    {
        var text = new StringBuilder();
        var buffer = new char[4096];
        int count;
        while ((count = await reader.ReadAsync(buffer)) > 0)
            if (text.Length < 65536) text.Append(buffer, 0, Math.Min(count, 65536 - text.Length));
        return text.ToString();
    }

    internal static string Classify(string text)
    {
        var result = Parse(text);
        if (result != "generation_failed") return result;
        foreach (var line in text.Split('\n'))
        {
            foreach (var status in new[] { 400, 401, 403, 404 })
                if (line.TrimStart().StartsWith($"Error: speech: audio HTTP {status} (", StringComparison.Ordinal))
                    return "service_rejected";
            result = Parse(line.Trim());
            if (result == "generation_failed" && line.IndexOf('{') is var start && start >= 0)
                result = Parse(line[start..].Trim());
            if (result != "generation_failed") return result;
        }
        return result;
    }

    private static string Parse(string text)
    {
        try
        {
            using var document = JsonDocument.Parse(text);
            var value = document.RootElement;
            if (value.ValueKind != JsonValueKind.Object) return "generation_failed";
            if (value.TryGetProperty("error", out var error)) value = error;
            if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty("code", out var code)
                || code.ValueKind != JsonValueKind.String) return "generation_failed";
            var name = code.GetString()!;
            if (name is "RateLimitExceeded.EndpointRPMExceeded" or "ModelAccountRpmRateLimitExceeded"
                or "ModelAccountConcurrentRequestsLimitExceeded") return "transient_failure";
            if (name.Split('.')[0] is "AuthenticationError" or "AccessDenied" or "QuotaExceeded"
                or "SetLimitExceeded" or "AccountOverdueError" or "MissingParameter" or "InvalidParameter"
                or "InvalidEndpointOrModel" or "SpeechContentNotSpecifiedByPrompt" or "InputTextSensitiveContentDetected") return "service_rejected";
        }
        catch (JsonException) { }
        return "generation_failed";
    }
}
