using CompileForum.Web.Infrastructure;

namespace CompileForum.Tests.Unit;

[Trait("Category", "Unit")]
public sealed class PasswordRuleTests
{
    [Theory]
    [InlineData("sutra-27", true)]          // 剛好 8 個字
    [InlineData("大寶積經第一卷！", true)]   // 中文與全形符號
    [InlineData("abcdefg_", true)]
    [InlineData("sutra-2", false)]          // 7 個字
    [InlineData("sutra2027", false)]        // 沒有符號
    [InlineData("大寶積經第一二三卷", false)]
    [InlineData("2027-01-02", false)]       // 沒有中文或英文
    [InlineData("sutra 2027", false)]       // 空白不算符號
    [InlineData("", false)]
    public void IsStrong_各種密碼_至少八個字並有文字與符號(string password, bool expected) =>
        Assert.Equal(expected, PasswordRules.IsStrong(password));
}
