namespace CompileForum.Web.Services.Files;

/// <summary>
/// SEC-FILE-01：副檔名白名單加上檔頭檢查。
/// 舊版 Office 的副檔名常與實際格式不同（例如 .doc 內容是 RTF 或新版格式），Word 都能開啟，因此一併接受。
/// </summary>
public static class FileTypeValidator
{
    private const int HeaderLength = 4096;

    private static readonly byte[] Ole = [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1];
    private static readonly byte[] Zip = [0x50, 0x4B, 0x03, 0x04];
    private static readonly byte[] EmptyZip = [0x50, 0x4B, 0x05, 0x06];
    private static readonly byte[] Rtf = "{\\rtf"u8.ToArray();
    private static readonly byte[] Pdf = "%PDF-"u8.ToArray();
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF];
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly byte[] Rar = [0x52, 0x61, 0x72, 0x21, 0x1A, 0x07];
    private static readonly byte[] SevenZip = [0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C];

    private static readonly Dictionary<string, byte[][]> Signatures = new(StringComparer.OrdinalIgnoreCase)
    {
        [".doc"] = [Ole, Rtf, Zip],
        [".xls"] = [Ole, Zip],
        [".ppt"] = [Ole, Zip],
        [".docx"] = [Zip, Ole],
        [".xlsx"] = [Zip, Ole],
        [".pptx"] = [Zip, Ole],
        [".odt"] = [Zip],
        [".pdf"] = [Pdf],
        [".jpg"] = [Jpeg],
        [".jpeg"] = [Jpeg],
        [".png"] = [Png],
        [".zip"] = [Zip, EmptyZip],
        [".rar"] = [Rar],
        [".7z"] = [SevenZip],
    };

    public static bool IsKnownExtension(string extension) =>
        Signatures.ContainsKey(extension) || IsText(extension);

    /// <summary>檢查內容是否符合副檔名；呼叫後會把資料流位置移回開頭</summary>
    public static async Task<bool> HasValidContentAsync(Stream stream, string extension, CancellationToken ct)
    {
        var header = new byte[HeaderLength];
        var read = await stream.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, ct);
        stream.Position = 0;
        var content = header.AsSpan(0, read);
        return IsText(extension)
            ? LooksLikeText(content)
            : Signatures.TryGetValue(extension, out var signatures) && StartsWithAny(content, signatures);
    }

    private static bool IsText(string extension) => extension.Equals(".txt", StringComparison.OrdinalIgnoreCase);

    private static bool StartsWithAny(ReadOnlySpan<byte> content, byte[][] signatures)
    {
        foreach (var signature in signatures)
        {
            if (content.StartsWith(signature))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>純文字沒有固定檔頭：UTF-16 必須有 BOM，其他編碼（Big5、UTF-8）不會出現 0x00，也不能是執行檔</summary>
    private static bool LooksLikeText(ReadOnlySpan<byte> content)
    {
        if (content.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE]) || content.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF]))
        {
            return true;
        }

        return !content.Contains((byte)0);
    }
}
