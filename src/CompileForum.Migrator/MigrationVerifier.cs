using CompileForum.Web.Data.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;

namespace CompileForum.Migrator;

/// <summary>搬移後比對新舊資料庫的筆數（規劃第 11 節驗收標準）</summary>
public static class MigrationVerifier
{
    private static readonly (string Label, string Source, string Target)[] Checks =
    [
        ("主題", "select count(*) from Discussion where removed = 0", "select count(*) from Topics"),
        ("帖子", "select count(*) from Poster where removed = 0", "select count(*) from Posts"),
        ("附件", "select count(*) from upload_file u join Poster p on p.id = u.poster_id and p.removed = 0 join Discussion d on d.id = p.discussion_id and d.removed = 0 where u.removed is null", "select count(*) from Attachments"),
        ("附件總大小", "select sum(cast(u.filesize as bigint)) from upload_file u join Poster p on p.id = u.poster_id and p.removed = 0 join Discussion d on d.id = p.discussion_id and d.removed = 0 where u.removed is null", "select sum(FileSize) from Attachments"),
        ("使用中的成員", "select count(*) from Person where isnull(lockout, 0) = 0", "select count(*) from Users where IsSuspended = 0"),
        ("停權的成員", "select count(*) from Person where lockout = 1", "select count(*) from Users where IsSuspended = 1"),
        ("組別（新系統多一個「已封存」）", "select count(*) + 1 from [Group]", "select count(*) from Groups"),
        ("放進「已封存」的主題", "select count(*) from Discussion d where removed = 0 and not exists (select 1 from [Group] g where g.id = d.group_id)", "select count(*) from Topics t join Groups g on g.Id = t.GroupId where g.IsArchived = 1"),
        ("找不到發文者的帖子", "select count(*) from Poster p where removed = 0 and not exists (select 1 from Person x where x.ID = p.proposer_id)", "select count(*) from Posts where AuthorId is null"),
        ("尚未報到的使用中成員", "select count(*) from Person where isnull(lockout, 0) = 0 and isnull(adjusted, 0) = 0", "select count(*) from Users where IsSuspended = 0 and IsRegistered = 0"),
        ("置頂的主題", "select count(*) from Discussion where removed = 0 and ToTop is not null", "select count(*) from Topics where PinOrder is not null"),
    ];

    public static async Task<int> RunAsync(SqlConnection source, SqlConnection target, bool passwordsMigrated)
    {
        Console.WriteLine("核對筆數：");
        var failed = 0;
        (string, string, string) passwords = passwordsMigrated
            ? ("已搬移的密碼", $"select count(*) from Person where {LegacySql.PasswordCondition}", PasswordCountSql)
            : ("已搬移的密碼（--mask 不搬，必須為 0）", "select 0", PasswordCountSql);
        foreach (var (label, sourceSql, targetSql) in Checks.Append(passwords))
        {
            var expected = await SqlReading.ScalarAsync(source, sourceSql);
            var actual = await SqlReading.ScalarAsync(target, targetSql);
            failed += expected == actual ? 0 : 1;
            Console.WriteLine($"  {(expected == actual ? "相符" : "不符")}  {label}：舊 {expected:N0}，新 {actual:N0}");
        }

        if (passwordsMigrated)
        {
            failed += await CheckPasswordSampleAsync(source, target) ? 0 : 1;
        }

        Console.WriteLine(failed == 0 ? "全部相符。" : $"有 {failed} 項不符，請勿上線。");
        return failed == 0 ? 0 : 1;
    }

    private const string PasswordCountSql = "select count(*) from Users where PasswordHash is not null";

    /// <summary>隨機抽 20 位，確認舊密碼可以通過新網站的驗證。只顯示筆數，不顯示密碼</summary>
    private static async Task<bool> CheckPasswordSampleAsync(SqlConnection source, SqlConnection target)
    {
        var samples = await SqlReading.ReadAsync(source, $"select top 20 ID, login_password from Person where {LegacySql.PasswordCondition} order by newid()",
            r => (Id: r.GetInt32(0), Plain: r.GetString(1).TrimEnd(' '))).ToListAsync();
        var hashes = await SqlReading.ReadAsync(target, PasswordCountSql.Replace("count(*)", "Id, PasswordHash", StringComparison.Ordinal),
            r => (Id: r.GetInt32(0), Hash: r.GetString(1))).ToDictionaryAsync(x => x.Id, x => x.Hash);
        var hasher = new PasswordHasher<AppUser>();
        var template = new AppUser { DisplayName = string.Empty };
        var passed = samples.Count(s => hashes.TryGetValue(s.Id, out var hash) && hasher.VerifyHashedPassword(template, hash, s.Plain) != PasswordVerificationResult.Failed);
        Console.WriteLine($"  {(passed == samples.Count ? "相符" : "不符")}  抽查舊密碼能否登入：{samples.Count} 位中 {passed} 位可以");
        return passed == samples.Count;
    }
}
