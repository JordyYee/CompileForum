using System.Text;
using CompileForum.Web.Services.Files;

namespace CompileForum.Tests.Unit;

[Trait("Category", "Unit")]
public sealed class FileSafetyTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "forum-root");

    [Theory]
    [InlineData(@"..\secret.txt")]
    [InlineData(@"2026\..\..\secret.txt")]
    [InlineData(@"C:\Windows\win.ini")]
    [InlineData(@"\\server\share\file.doc")]
    [InlineData("../../etc/passwd")]
    [InlineData(@"..\forum-root-other\file.doc")]
    [InlineData("a\0.doc")]
    public void ResolveInside_路徑超出根目錄_回傳null(string path) => Assert.Null(FileStorage.ResolveInside(Root, path));

    [Theory]
    [InlineData("3001_T0310大寶積經042.doc")]
    [InlineData(@"2026\12\abc.docx")]
    public void ResolveInside_根目錄內的路徑_回傳完整路徑(string path) => Assert.Equal(Path.Combine(Root, path), FileStorage.ResolveInside(Root, path));

    [Fact]
    public void ResolveInside_沒有設定根目錄_回傳null() => Assert.Null(FileStorage.ResolveInside(string.Empty, "a.doc"));

    [Theory]
    [InlineData(".docx", "PK\u0003\u0004content", true)]
    [InlineData(".doc", "{\\rtf1 text", true)]
    [InlineData(".pdf", "%PDF-1.7", true)]
    [InlineData(".pdf", "MZ executable", false)]
    [InlineData(".docx", "<html><script>", false)]
    [InlineData(".txt", "一般文字", true)]
    [InlineData(".txt", "MZ\0\0binary", false)]
    [InlineData(".exe", "MZ", false)]
    public async Task HasValidContentAsync_檢查檔頭_結果與副檔名相符(string extension, string content, bool expected)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(content));

        var valid = await FileTypeValidator.HasValidContentAsync(stream, extension, CancellationToken.None);

        Assert.Equal(expected, valid);
        Assert.Equal(0, stream.Position);
    }
}
