namespace CompileForum.Web.Services.Sutras;

public enum MatchStatus
{
    /// <summary>找到唯一的主題</summary>
    Matched,

    /// <summary>找到多個主題，需要使用者點選</summary>
    Ambiguous,

    /// <summary>沒有對應的主題，建議開新主題</summary>
    NewTopic,

    /// <summary>檔名看不出經號和卷號，需要使用者處理</summary>
    Unrecognized,
}

public sealed record MatchableTopic(int Id, string Subject, string? SutraNo, int? VolumeNo, DateTime LastPostAt);

public sealed record MatchSuggestion(MatchStatus Status, IReadOnlyList<MatchableTopic> Candidates, string? SuggestedSubject);

/// <summary>在同一個組別的主題中，依「經號＋卷號」找出檔案應該放的主題</summary>
public sealed class TopicMatcher
{
    private const int MaxCandidates = 20;

    private readonly ILookup<(string SutraNo, int? Volume), MatchableTopic> _byNumber;
    private readonly ILookup<(string Title, int? Volume), (MatchableTopic Topic, SutraName Name)> _byTitle;

    public TopicMatcher(IReadOnlyCollection<MatchableTopic> topics)
    {
        _byNumber = topics.Where(t => t.SutraNo is not null).ToLookup(t => (t.SutraNo!, t.VolumeNo));
        _byTitle = topics
            .Select(t => (Topic: t, Name: SutraNameParser.Parse(t.Subject)))
            .Where(x => x.Name is not null)
            .Select(x => (x.Topic, Name: x.Name!))
            .ToLookup(x => (x.Name.Title, x.Name.VolumeNo));
    }

    public MatchSuggestion Match(string fileName)
    {
        var name = SutraNameParser.Parse(fileName);
        if (name is null)
        {
            return new MatchSuggestion(MatchStatus.Unrecognized, [], null);
        }

        var found = FindCandidates(name);
        return found.Count switch
        {
            0 when name.VolumeNo is null => new MatchSuggestion(MatchStatus.Unrecognized, [], null),
            0 => new MatchSuggestion(MatchStatus.NewTopic, [], SuggestSubject(name)),
            1 => new MatchSuggestion(MatchStatus.Matched, found, SuggestSubject(name)),
            _ => new MatchSuggestion(MatchStatus.Ambiguous, found, SuggestSubject(name)),
        };
    }

    private List<MatchableTopic> FindCandidates(SutraName name)
    {
        var found = Order(_byNumber[(name.SutraNo, name.VolumeNo)]);
        if (found.Count == 0 && name.VolumeNo is null or 1)
        {
            // 只有一卷的經，檔名或主題名稱常常沒有寫卷號
            found = Order(_byNumber[(name.SutraNo, name.VolumeNo is null ? 1 : null)]);
        }

        if (found.Count == 0 && UsesOtherCanonNumber(name))
        {
            // C1001_307_大般若波羅蜜多經 用的是其他藏經的編號，主題則是 T0220大般若波羅蜜多經307，改用經名比對
            found = Order(_byTitle[(name.Title, name.VolumeNo)].Select(x => x.Topic));
        }

        return found;
    }

    private string SuggestSubject(SutraName name)
    {
        if (UsesOtherCanonNumber(name))
        {
            // 同一部經的其他卷已有主題時，沿用主題使用的經號
            var sutraNos = _byTitle
                .Where(g => g.Key.Title == name.Title)
                .SelectMany(g => g)
                .Select(x => x.Name.SutraNo)
                .Distinct()
                .Take(2)
                .ToList();
            if (sutraNos.Count == 1)
            {
                return (name with { SutraNo = sutraNos[0] }).ToSubject();
            }
        }

        return name.ToSubject();
    }

    private static bool UsesOtherCanonNumber(SutraName name) => name.SutraNo[0] != 'T';

    private static List<MatchableTopic> Order(IEnumerable<MatchableTopic> topics) =>
        topics.OrderByDescending(t => t.LastPostAt).Take(MaxCandidates).ToList();
}
