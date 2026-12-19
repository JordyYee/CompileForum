using System.Diagnostics;
using System.Globalization;
using System.Text;
using CompileForum.Web.Data.Entities;
using CompileForum.Web.Services.Sutras;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using static CompileForum.Migrator.SqlReading;

namespace CompileForum.Migrator;

/// <summary>
/// 把舊資料庫搬到新資料庫（規劃第 9 節）。只讀取舊資料庫；新資料庫必須是空的。
/// 全部在一個交易中完成，中途失敗不會留下一半的資料。電話、學歷、職業不搬。
/// 舊密碼是明碼，正式搬移時用網站相同的方式加密後存入，成員可以繼續用舊密碼登入（EX-2026-007）；--mask 不搬密碼。
/// </summary>
public sealed class LegacyMigration(string sourceConnection, string targetConnection, bool mask, string outputFolder)
{
    private const string ArchivedGroupName = "已封存";
    private const string LastIdentitySql = "select cast(ident_current(@name) as bigint)";

    public async Task<int> RunAsync()
    {
        var timer = Stopwatch.StartNew();
        await using var source = new SqlConnection(sourceConnection);
        await using var target = new SqlConnection(targetConnection);
        await source.OpenAsync();
        await target.OpenAsync();
        Console.WriteLine($"來源 {source.DataSource}/{source.Database} → 目標 {target.DataSource}/{target.Database}（{(mask ? "遮罩帳號、Email、電話" : "正式資料")}）");
        if (await ScalarAsync(target, "select (select count(*) from Users) + (select count(*) from Groups) + (select count(*) from Topics)") > 0)
        {
            Console.Error.WriteLine("目標資料庫已經有資料。為了避免覆蓋，請使用空的資料庫。");
            return 2;
        }

        await using (var transaction = (SqlTransaction)await target.BeginTransactionAsync())
        {
            var writer = new BulkWriter(target, transaction);
            await CopyUsersAsync(source, writer);
            await CopyGroupsAsync(source, writer);
            await CopyTopicsAsync(source, writer);
            await CopyPostsAsync(source, writer);
            await CopyLogsAsync(source, writer);
            await ReseedAsync(source, target, transaction);
            await transaction.CommitAsync();
        }

        await WriteUnlinkedAttachmentsAsync(source);
        Console.WriteLine($"搬移完成，耗時 {timer.Elapsed:hh\\:mm\\:ss}");
        return await MigrationVerifier.RunAsync(source, target, passwordsMigrated: !mask);
    }

    private async Task CopyUsersAsync(SqlConnection source, BulkWriter writer)
    {
        var now = DateTime.Now;
        var rows = await ReadAsync(source, LegacySql.Users, r =>
        {
            var id = r.GetInt32(0);
            var suspended = r.GetBoolean(1);
            var loginId = Clean(r, 3, 50);
            var registered = r.GetInt32(2) > 0 && loginId is not null;
            var userName = registered ? (mask ? DataMasker.UserName(id) : loginId) : null;
            var email = Clean(r, 8, 256);
            var email2 = Clean(r, 9, 256);
            var password = registered && !mask && !r.IsDBNull(15) ? r.GetString(15).TrimEnd(' ') : string.Empty;
            if (mask)
            {
                email = email is null ? null : DataMasker.Email(id);
                email2 = null;
            }

            return new object?[]
            {
                id, Clean(r, 4, 50) ?? "（沒有姓名）", Clean(r, 5, 20), Clean(r, 6, 20),
                userName, Normalize(userName), email, Normalize(email), false, email2,
                Clean(r, 7, 40), Clean(r, 10, 40), Clean(r, 11, 40), Clean(r, 12, 40),
                (byte)ToRole(r.GetInt32(13)), registered, suspended, suspended ? now : null, r.IsDBNull(14) ? null : r.GetDateTime(14), now,
                Guid.NewGuid().ToString("N"), Guid.NewGuid().ToString(), false, true, 0, password.Length == 0 ? null : password,
            };
        }).ToListAsync();

        // 明碼只留在記憶體中，寫入前換成雜湊值。每筆約 0.1 秒，平行處理
        var hasher = new PasswordHasher<AppUser>();
        var template = new AppUser { DisplayName = string.Empty };
        Parallel.ForEach(rows, row => row[^1] = row[^1] is string plain ? hasher.HashPassword(template, plain) : null);
        Console.WriteLine($"搬移密碼 {rows.Count(row => row[^1] is not null):N0} 筆");
        await writer.WriteAsync("Users",
        [
            ("Id", typeof(int)), ("DisplayName", typeof(string)), ("Honorific", typeof(string)), ("MemberNo", typeof(string)),
            ("UserName", typeof(string)), ("NormalizedUserName", typeof(string)), ("Email", typeof(string)), ("NormalizedEmail", typeof(string)), ("EmailConfirmed", typeof(bool)), ("Email2", typeof(string)),
            ("ClassName", typeof(string)), ("Teacher", typeof(string)), ("ClassTime", typeof(string)), ("ClassRoom", typeof(string)),
            ("Role", typeof(byte)), ("IsRegistered", typeof(bool)), ("IsSuspended", typeof(bool)), ("SuspendedAt", typeof(DateTime)), ("LastLoginAt", typeof(DateTime)), ("CreatedAt", typeof(DateTime)),
            ("SecurityStamp", typeof(string)), ("ConcurrencyStamp", typeof(string)), ("TwoFactorEnabled", typeof(bool)), ("LockoutEnabled", typeof(bool)), ("AccessFailedCount", typeof(int)), ("PasswordHash", typeof(string)),
        ], rows);
    }

    private static async Task CopyGroupsAsync(SqlConnection source, BulkWriter writer)
    {
        var groups = await ReadAsync(source, LegacySql.Groups, r => new object?[]
        {
            r.GetInt32(0), r.GetString(1).Trim(), NullableInt(r, 2), NullableInt(r, 3), NullableInt(r, 4), r.GetBoolean(5), r.GetBoolean(6), false,
        }).ToListAsync();

        // 原組別已被刪除的主題放在這裡，只有管理員看得到（規劃 9.2）
        groups.Add([await ArchivedGroupIdAsync(source), ArchivedGroupName, null, null, null, false, false, true]);
        await writer.WriteAsync("Groups",
        [
            ("Id", typeof(int)), ("Name", typeof(string)), ("ParentGroupId", typeof(int)), ("LeaderId", typeof(int)), ("DeputyLeaderId", typeof(int)),
            ("LeaderCanManageMembers", typeof(bool)), ("LeaderCanModerate", typeof(bool)), ("IsArchived", typeof(bool)),
        ], groups.OrderBy(g => g[2] is not null));

        var members = await ReadAsync(source, LegacySql.GroupMembers, r => new object?[] { r.GetInt32(0), r.GetInt32(1) }).ToListAsync();
        await writer.WriteAsync("GroupMembers", [("GroupId", typeof(int)), ("UserId", typeof(int))], members);
    }

    private async Task CopyTopicsAsync(SqlConnection source, BulkWriter writer)
    {
        var archivedId = await ArchivedGroupIdAsync(source);
        var rows = await ReadAsync(source, LegacySql.Topics, r =>
        {
            var original = r.IsDBNull(2) ? string.Empty : r.GetString(2).Trim();
            var name = SutraNameParser.Parse(original);
            var lastPostAt = r.IsDBNull(6) ? r.IsDBNull(8) ? new DateTime(2000, 1, 1) : r.GetDateTime(8) : r.GetDateTime(6);
            return new object?[]
            {
                r.GetInt32(0), NullableInt(r, 1) ?? archivedId, original.Length == 0 ? "（沒有標題）" : MaskText(original), name?.SutraNo, name?.VolumeNo,
                NullableInt(r, 3), r.IsDBNull(5) ? lastPostAt : r.GetDateTime(5), NullableInt(r, 7), lastPostAt, r.GetInt32(4), NullableInt(r, 9), false,
            };
        }).ToListAsync();
        await writer.WriteAsync("Topics",
        [
            ("Id", typeof(int)), ("GroupId", typeof(int)), ("Subject", typeof(string)), ("SutraNo", typeof(string)), ("VolumeNo", typeof(int)),
            ("CreatedById", typeof(int)), ("CreatedAt", typeof(DateTime)), ("LastReplyById", typeof(int)), ("LastPostAt", typeof(DateTime)), ("ReplyCount", typeof(int)), ("PinOrder", typeof(int)), ("IsDeleted", typeof(bool)),
        ], rows);
    }

    private async Task CopyPostsAsync(SqlConnection source, BulkWriter writer)
    {
        var posts = await ReadAsync(source, LegacySql.Posts, r => new object?[]
        {
            r.GetInt32(0), r.GetInt32(1), NullableInt(r, 2), r.IsDBNull(3) ? string.Empty : MaskText(r.GetString(3)), r.GetDateTime(4), false,
        }).ToListAsync();
        await writer.WriteAsync("Posts",
        [
            ("Id", typeof(int)), ("TopicId", typeof(int)), ("AuthorId", typeof(int)), ("Content", typeof(string)), ("CreatedAt", typeof(DateTime)), ("IsDeleted", typeof(bool)),
        ], posts);

        var files = await ReadAsync(source, LegacySql.Attachments, r =>
        {
            var id = r.GetInt32(0);
            var fileName = r.GetString(2);
            return new object?[]
            {
                id, r.GetInt32(1), MaskText(fileName), LegacyFile.RelativePath(id, fileName), true, r.GetInt64(3), NullableInt(r, 4), r.GetDateTime(5),
            };
        }).ToListAsync();
        await writer.WriteAsync("Attachments",
        [
            ("Id", typeof(int)), ("PostId", typeof(int)), ("OriginalFileName", typeof(string)), ("RelativePath", typeof(string)), ("IsLegacy", typeof(bool)),
            ("FileSize", typeof(long)), ("UploadedById", typeof(int)), ("UploadedAt", typeof(DateTime)),
        ], files);
    }

    private static async Task CopyLogsAsync(SqlConnection source, BulkWriter writer)
    {
        var reads = await ReadAsync(source, LegacySql.TopicReads, r => new object?[] { r.GetInt32(0), r.GetInt32(1), r.GetDateTime(2) }).ToListAsync();
        await writer.WriteAsync("TopicReads", [("TopicId", typeof(int)), ("UserId", typeof(int)), ("LastReadAt", typeof(DateTime))], reads);
        var logins = await ReadAsync(source, LegacySql.Logins, r => new object?[] { r.GetInt32(0), r.GetDateTime(1) }).ToListAsync();
        await writer.WriteAsync("LoginLogs", [("UserId", typeof(int)), ("LoginAt", typeof(DateTime))], logins);
    }

    /// <summary>新資料從舊系統用過的最大編號之後開始，已刪除資料的編號也不會重複使用</summary>
    private static async Task ReseedAsync(SqlConnection source, SqlConnection target, SqlTransaction transaction)
    {
        foreach (var (legacy, table, extra) in new[] { ("Person", "Users", 0), ("[Group]", "Groups", 1), ("Discussion", "Topics", 0), ("Poster", "Posts", 0), ("upload_file", "Attachments", 0) })
        {
            var last = await ScalarAsync(source, LastIdentitySql, legacy) + extra;
            await using var command = new SqlCommand("dbcc checkident(@table, reseed, @last) with no_infomsgs", target, transaction);
            command.Parameters.AddWithValue("@table", table);
            command.Parameters.AddWithValue("@last", last);
            await command.ExecuteNonQueryAsync();
        }
    }

    /// <summary>沒有關聯到任何帖子的附件不搬，另列清單（規劃 9.2）</summary>
    private async Task WriteUnlinkedAttachmentsAsync(SqlConnection source)
    {
        var lines = await ReadAsync(source, LegacySql.UnlinkedAttachments, r =>
            string.Create(CultureInfo.InvariantCulture, $"{r.GetInt32(0)},{Csv.Field(MaskText(r.GetString(1)))},{r.GetInt64(2)},{r.GetDateTime(3):yyyy-MM-dd HH:mm}")).ToListAsync();
        Directory.CreateDirectory(outputFolder);
        var path = Path.Combine(outputFolder, "未搬移的附件清單.csv");
        await File.WriteAllLinesAsync(path, lines.Prepend("附件編號,檔名,大小,上傳時間"), new UTF8Encoding(true));
        Console.WriteLine($"沒有關聯到帖子、未搬移的附件 {lines.Count} 筆，清單：{Path.GetFullPath(path)}");
    }

    private string MaskText(string text) => mask ? DataMasker.Text(text) : text;

    private static SystemRole ToRole(int authority) => authority switch { 1 => SystemRole.Overview, 2 or 3 => SystemRole.Admin, _ => SystemRole.Member };

    private static async Task<int> ArchivedGroupIdAsync(SqlConnection source) => (int)await ScalarAsync(source, LastIdentitySql, "[Group]") + 1;

    private static string? Normalize(string? text) => text?.Normalize().ToUpperInvariant();

    private static int? NullableInt(SqlDataReader reader, int index) => reader.IsDBNull(index) ? null : reader.GetInt32(index);

    private static string? Clean(SqlDataReader reader, int index, int maxLength)
    {
        var text = reader.IsDBNull(index) ? string.Empty : reader.GetString(index).Trim();
        return text.Length == 0 ? null : text.Length > maxLength ? text[..maxLength] : text;
    }
}
