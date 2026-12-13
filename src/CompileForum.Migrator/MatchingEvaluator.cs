using CompileForum.Web.Services.Sutras;
using Microsoft.Data.SqlClient;

namespace CompileForum.Migrator;

/// <summary>
/// 用舊資料庫某一年的真實檔名試算批次上傳的對應率：
/// 對每個檔名，在它當時發帖的組別內找主題，再與當時實際的主題比較。
/// </summary>
public static class MatchingEvaluator
{
    private sealed record FileRow(string FileName, int TopicId, int GroupId);

    public static async Task<int> RunAsync(string sourceConnection, int year, bool showSamples)
    {
        await using var connection = new SqlConnection(sourceConnection);
        await connection.OpenAsync();
        var matchers = (await ReadTopicsAsync(connection))
            .GroupBy(t => t.GroupId)
            .ToDictionary(g => g.Key, g => new TopicMatcher([.. g.Select(x => x.Topic)]));
        var files = await ReadFilesAsync(connection, year);

        var counts = new Dictionary<string, int>();
        var samples = new Dictionary<string, List<string>>();
        foreach (var file in files)
        {
            var category = Classify(matchers[file.GroupId].Match(file.FileName), file.TopicId);
            counts[category] = counts.GetValueOrDefault(category) + 1;
            samples.TryAdd(category, []);
            if (samples[category].Count < 15 && counts[category] % 7 == 1)
            {
                samples[category].Add(file.FileName);
            }
        }

        Console.WriteLine($"{year} 年共 {files.Count} 個檔案");
        foreach (var (category, count) in counts.OrderByDescending(c => c.Value))
        {
            Console.WriteLine($"  {category}: {count} ({100.0 * count / files.Count:0.0}%)");
            if (showSamples)
            {
                samples[category].ForEach(s => Console.WriteLine("      " + s));
            }
        }

        return 0;
    }

    private static string Classify(MatchSuggestion suggestion, int actualTopicId) => suggestion.Status switch
    {
        MatchStatus.Matched when suggestion.Candidates[0].Id == actualTopicId => "1 唯一且正確",
        MatchStatus.Matched => "5 與當時發帖的主題不同",
        MatchStatus.Ambiguous when suggestion.Candidates.Any(c => c.Id == actualTopicId) => "2 多個主題，正確的在其中",
        MatchStatus.Ambiguous => "6 多個主題，但都不是當時的主題",
        MatchStatus.NewTopic => "3 找不到主題（開新主題或手動選）",
        _ => "4 檔名看不出經號和卷號",
    };

    private static async Task<List<(int GroupId, MatchableTopic Topic)>> ReadTopicsAsync(SqlConnection connection)
    {
        await using var command = new SqlCommand(
            "select id, group_id, subject, isnull(last_reply_time, '2000-01-01') from Discussion where removed = 0",
            connection);
        await using var reader = await command.ExecuteReaderAsync();
        var result = new List<(int, MatchableTopic)>();
        while (await reader.ReadAsync())
        {
            var subject = reader.GetString(2);
            var name = SutraNameParser.Parse(subject);
            result.Add((reader.GetInt32(1), new MatchableTopic(reader.GetInt32(0), subject, name?.SutraNo, name?.VolumeNo, reader.GetDateTime(3))));
        }

        return result;
    }

    private static async Task<List<FileRow>> ReadFilesAsync(SqlConnection connection, int year)
    {
        await using var command = new SqlCommand(
            """
            select u.filename, d.id, d.group_id
            from upload_file u join Discussion d on d.id = u.discussion_id
            where u.removed is null and d.removed = 0
              and u.upload_datetime >= @from and u.upload_datetime < @to
            """,
            connection);
        command.Parameters.AddWithValue("@from", new DateTime(year, 1, 1));
        command.Parameters.AddWithValue("@to", new DateTime(year + 1, 1, 1));
        await using var reader = await command.ExecuteReaderAsync();
        var result = new List<FileRow>();
        while (await reader.ReadAsync())
        {
            result.Add(new FileRow(reader.GetString(0), reader.GetInt32(1), reader.GetInt32(2)));
        }

        return result;
    }
}
