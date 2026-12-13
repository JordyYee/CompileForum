using CompileForum.Migrator;
using CompileForum.Web.Infrastructure;
using CompileForum.Web.Services.Discussions;

namespace CompileForum.Tests.Unit;

[Trait("Category", "Unit")]
public sealed class TextRuleTests
{
    [Fact]
    public void GroupNameComparer_國字數字_依數值排序()
    {
        string[] names = ["第十組", "第二組", "第十二組", "第一組"];

        Assert.Equal(["第一組", "第二組", "第十組", "第十二組"], names.Order(GroupNameComparer.Instance));
    }

    [Theory]
    [InlineData("abcdef@example.com", "ab***@example.com")]
    [InlineData("a@example.com", "***@example.com")]
    [InlineData("", "（未填）")]
    [InlineData(null, "（未填）")]
    public void MaskEmail_各種長度_只保留開頭與網域(string? email, string expected) => Assert.Equal(expected, PersonalData.MaskEmail(email));

    [Fact]
    public void EscapeLike_萬用字元_視為一般文字() => Assert.Equal(@"100\%\_\[a]\\", TopicQueries.EscapeLike(@"100%_[a]\"));

    [Fact]
    public void DataMasker_文字含聯絡方式_換成假資料_姓名與檔名保留()
    {
        var text = DataMasker.Text("請王大明聯絡 someone@gmail.com、ｏther9＠gmail．com 或 0912-345-678，檔名 大寶積經-師審確-陳小華20261030.docx");

        Assert.DoesNotContain("gmail", text, StringComparison.Ordinal);
        Assert.DoesNotContain("345", text, StringComparison.Ordinal);
        Assert.Contains("王大明", text, StringComparison.Ordinal);
        Assert.Contains("大寶積經-師審確-陳小華20261030.docx", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(7, "a.doc", "007_a.doc")]
    [InlineData(316039, "T0459_001_佛說文殊悔過經.docx", "316039_T0459_001_佛說文殊悔過經.docx")]
    public void LegacyFile_舊附件_路徑與舊網站的存檔規則相同(int id, string fileName, string expected) => Assert.Equal(expected, LegacyFile.RelativePath(id, fileName));
}
