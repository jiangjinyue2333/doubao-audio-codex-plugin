using System.Security.Cryptography;
using System.Text;

namespace DoubaoAudio;

internal sealed class KeyStore(string directory, bool speech = false, string? sourceModel = null)
{
    internal static string DefaultDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DoubaoAudioPlugin");
    private readonly byte[] Entropy = Encoding.UTF8.GetBytes(speech ? "doubao-audio/v1/speech" : "doubao-audio/v1/ark");
    internal bool IsSpeech => speech;
    internal string KeyLabel => speech ? "语音服务 API 密钥" : "方舟 API 密钥";
    internal string KeyPath => Path.Combine(directory, speech ? "speech-key.dpapi" : "ark-key.dpapi");
    internal bool Exists => File.Exists(KeyPath);

    internal KeyStore ForModel(string model) => model switch
    {
        GenerateRequest.DefaultModel or GenerateRequest.LegacyModel =>
            new(directory, speech: (sourceModel ?? model) == GenerateRequest.LegacyModel),
        _ => throw new AppError("invalid_request", "不支持的模型。")
    };

    internal KeyStore UsingKeyFrom(string version)
    {
        var model = GenerateRequest.ResolveModel(version);
        return new(directory, speech: model == GenerateRequest.LegacyModel, sourceModel: model);
    }

    internal static bool IsValid(string value) => value.Length is > 0 and <= 4096
        && value.All(c => c is > ' ' and <= '~');

    internal void Save(string value)
    {
        value = value.Trim();
        if (!IsValid(value)) throw new AppError("invalid_key", $"请输入不含空白的{KeyLabel}。");
        var plain = Encoding.UTF8.GetBytes(value);
        var temporary = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            var encrypted = ProtectedData.Protect(plain, Entropy, DataProtectionScope.CurrentUser);
            Directory.CreateDirectory(directory);
            File.WriteAllBytes(temporary, encrypted);
            File.Move(temporary, KeyPath, overwrite: true);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    internal string Read()
    {
        if (!Exists) throw new AppError("not_configured", speech
            ? "本机尚未保存音频 1.0 语音接口使用的密钥。请运行 configure --model 1.0。"
            : "本机尚未保存音频 1.5 方舟接口使用的密钥。请运行 configure --model 1.5。");
        try
        {
            if (new FileInfo(KeyPath).Length > 16384) throw new CryptographicException();
            var plain = ProtectedData.Unprotect(File.ReadAllBytes(KeyPath), Entropy, DataProtectionScope.CurrentUser);
            try
            {
                var value = Encoding.UTF8.GetString(plain);
                if (!IsValid(value)) throw new CryptographicException();
                return value;
            }
            finally { CryptographicOperations.ZeroMemory(plain); }
        }
        catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException)
        {
            throw new AppError("key_unavailable", "无法读取本机保存的密钥，请在配置窗口重新填写。");
        }
    }

    internal void Delete() => File.Delete(KeyPath);
}
