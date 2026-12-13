using CompileForum.Web.Services.Sutras;

namespace CompileForum.Tests.Unit;

[Trait("Category", "Unit")]
public sealed class TopicMatcherTests
{
    private static MatchableTopic Topic(int id, string subject)
    {
        var name = SutraNameParser.Parse(subject);
        return new MatchableTopic(id, subject, name?.SutraNo, name?.VolumeNo, new DateTime(2026, 1, 1).AddDays(id));
    }

    [Fact]
    public void Match_只有一個相同經號卷號的主題_回傳已找到()
    {
        var matcher = new TopicMatcher([Topic(1, "T0310大寶積經042"), Topic(2, "T0310大寶積經043")]);

        var result = matcher.Match("T0310_042_大寶積經-師審確.docx");

        Assert.Equal(MatchStatus.Matched, result.Status);
        Assert.Equal(1, Assert.Single(result.Candidates).Id);
    }

    [Fact]
    public void Match_有多個相同主題_回傳需要選擇且最新的在前()
    {
        var matcher = new TopicMatcher([Topic(1, "T0310大寶積經042"), Topic(2, "T0310大寶積經042 補充")]);

        var result = matcher.Match("T0310_042_大寶積經.docx");

        Assert.Equal(MatchStatus.Ambiguous, result.Status);
        Assert.Equal([2, 1], result.Candidates.Select(c => c.Id));
    }

    [Fact]
    public void Match_沒有這一卷的主題_建議新主題名稱()
    {
        var result = new TopicMatcher([Topic(1, "T0424佛說大集會正法經003")]).Match("T0424_004_佛說大集會正法經-○○○20260727.docx");

        Assert.Equal(MatchStatus.NewTopic, result.Status);
        Assert.Equal("T0424佛說大集會正法經004", result.SuggestedSubject);
    }

    [Fact]
    public void Match_檔名沒有經號_回傳無法辨識() =>
        Assert.Equal(MatchStatus.Unrecognized, new TopicMatcher([]).Match("校對說明.docx").Status);

    [Fact]
    public void Match_其他藏經編號_改用經名和卷號比對()
    {
        var result = new TopicMatcher([Topic(1, "T0220大般若波羅蜜多經307")]).Match("C1001_307_大般若波羅蜜多經.docx");

        Assert.Equal(MatchStatus.Matched, result.Status);
        Assert.Equal(1, result.Candidates[0].Id);
    }
}
