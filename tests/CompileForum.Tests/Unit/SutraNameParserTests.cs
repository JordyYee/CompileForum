using CompileForum.Web.Services.Sutras;

namespace CompileForum.Tests.Unit;

[Trait("Category", "Unit")]
public sealed class SutraNameParserTests
{
    [Theory]
    [InlineData("T0310_042_大寶積經-師審確-○○○20261030.docx", "T0310", "大寶積經", 42)]
    [InlineData("T0310大寶積經042-師審確.doc", "T0310", "大寶積經", 42)]
    [InlineData("T0310大寶積經042", "T0310", "大寶積經", 42)]
    [InlineData("(組合字)T0656_011_菩薩瓔珞經-師審確.docx", "T0656", "菩薩瓔珞經", 11)]
    [InlineData("Ｔ０３１０＿０４２＿大寶積經.docx", "T0310", "大寶積經", 42)]
    [InlineData("0310_042_大寶積經.docx", "T0310", "大寶積經", 42)]
    [InlineData("C1001_307_大般若波羅蜜多經.docx", "C1001", "大般若波羅蜜多經", 307)]
    public void Parse_常見檔名寫法_取得經號經名卷號(string fileName, string sutraNo, string title, int volume)
    {
        var name = SutraNameParser.Parse(fileName);

        Assert.Equal(new SutraName(sutraNo, title, volume), name);
    }

    [Theory]
    [InlineData("校對說明.docx")]
    [InlineData("2026年度工作計畫.docx")]
    [InlineData("")]
    [InlineData(null)]
    public void Parse_看不出經號_回傳null(string? fileName) => Assert.Null(SutraNameParser.Parse(fileName));

    [Fact]
    public void ToSubject_有卷號_使用三位數格式() => Assert.Equal("T0424佛說大集會正法經004", new SutraName("T0424", "佛說大集會正法經", 4).ToSubject());
}
