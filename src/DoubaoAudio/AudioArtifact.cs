using System.Buffers.Binary;
using System.Security.Cryptography;

namespace DoubaoAudio;

internal static class AudioArtifact
{
    internal static string Verify(string path, string format)
    {
        using var file = File.OpenRead(path);
        if (file.Length is < 12 or > 134217728) throw Invalid();
        if (format == "wav")
        {
            Span<byte> header = stackalloc byte[12];
            file.ReadExactly(header);
            if (!header[..4].SequenceEqual("RIFF"u8) || !header[8..].SequenceEqual("WAVE"u8)
                || BinaryPrimitives.ReadUInt32LittleEndian(header[4..8]) + 8L != file.Length) throw Invalid();
            var hasFormat = false;
            var hasData = false;
            Span<byte> chunk = stackalloc byte[8];
            while (file.Position + 8 <= file.Length)
            {
                file.ReadExactly(chunk);
                var size = BinaryPrimitives.ReadUInt32LittleEndian(chunk[4..]);
                var next = file.Position + size + (size & 1);
                if (next > file.Length) throw Invalid();
                if (chunk[..4].SequenceEqual("fmt "u8) && size >= 16) hasFormat = true;
                if (chunk[..4].SequenceEqual("data"u8) && size > 0) hasData = true;
                file.Position = next;
            }
            if (!hasFormat || !hasData || file.Position != file.Length) throw Invalid();
        }
        else
        {
            Span<byte> header = stackalloc byte[10];
            file.ReadExactly(header);
            long start = 0;
            if (header[..3].SequenceEqual("ID3"u8))
            {
                if (header[3] is < 2 or > 4 || (header[6] | header[7] | header[8] | header[9]) >= 128) throw Invalid();
                start = 10L + (header[6] << 21 | header[7] << 14 | header[8] << 7 | header[9]);
                if (header[3] == 4 && (header[5] & 16) != 0) start += 10;
            }
            if (start + 4 >= file.Length) throw Invalid();
            file.Position = start;
            file.ReadExactly(header[..4]);
            // shortcut: checks the MP3 container entry only; use a decoder for future audible-content validation.
            if (header[0] != 255 || (header[1] & 224) != 224 || (header[1] & 24) == 8
                || (header[1] & 6) != 2 || (header[2] >> 4) is 0 or 15 || (header[2] & 12) == 12) throw Invalid();
        }
        file.Position = 0;
        return Convert.ToHexString(SHA256.HashData(file));
    }

    internal static void Recover(string source, GenerateRequest request)
    {
        var hash = Verify(source, request.Format);
        if (File.Exists(request.Output))
        {
            string existing;
            try { existing = Verify(request.Output, request.Format); }
            catch (AppError) { throw new AppError("output_exists", "目标位置已有其他文件，已停止，未覆盖。"); }
            if (existing != hash)
                throw new AppError("output_exists", "目标文件与本段已保存产物不同，已停止，未覆盖。");
            return;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(request.Output)!);
        var temporary = request.Output + "." + Guid.NewGuid().ToString("N") + ".part";
        try
        {
            File.Copy(source, temporary, overwrite: false);
            File.Move(temporary, request.Output, overwrite: false);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    private static AppError Invalid() => new("invalid_audio", "音频容器不完整或格式不符，未计为完成；原文件保留供核对。");
}
