using System.Text;
using CompileForum.Web.Data;
using CompileForum.Web.Data.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace CompileForum.Tests.Integration;

/// <summary>
/// 測試資料：編譯組、甲組（組長有全部權限）、乙組（組長沒有增減成員與刪帖權限）、已封存。
/// 密碼每次執行時隨機產生，不寫在程式中。
/// </summary>
public sealed class TestData
{
    public string Password { get; } = "測試-" + Guid.NewGuid().ToString("N");

    public int RootId { get; private set; }

    public int GroupAId { get; private set; }

    public int GroupBId { get; private set; }

    public int ArchivedId { get; private set; }

    public Dictionary<string, int> Users { get; } = [];

    /// <summary>乙組的主題：1 則主文、1 則回覆，主文有 2 個同名的舊附件，回覆有 1 個缺少實體檔案的附件</summary>
    public int TopicBId { get; private set; }

    public int OpeningPostBId { get; private set; }

    public int ReplyPostBId { get; private set; }

    public int FileBId { get; private set; }

    public int MissingFileBId { get; private set; }

    public static byte[] DocxContent(string text) => [0x50, 0x4B, 0x03, 0x04, .. Encoding.UTF8.GetBytes(text)];

    public static async Task<TestData> CreateAsync(IServiceProvider services, string legacyPath)
    {
        var data = new TestData();
        var db = services.GetRequiredService<AppDbContext>();
        var users = services.GetRequiredService<UserManager<AppUser>>();
        foreach (var (name, role) in new[]
        {
            ("admin", SystemRole.Admin), ("overview", SystemRole.Overview), ("leader-a", SystemRole.Member), ("leader-b", SystemRole.Member),
            ("member-a", SystemRole.Member), ("member-b", SystemRole.Member), ("outsider", SystemRole.Member),
        })
        {
            data.Users[name] = await data.AddUserAsync(users, name, role);
        }

        var root = new Group { Name = "編譯組" };
        db.Groups.Add(root);
        db.Groups.Add(new Group { Name = "已封存", IsArchived = true });
        await db.SaveChangesAsync();
        var groupA = new Group { Name = "甲組", ParentGroupId = root.Id, LeaderId = data.Users["leader-a"], LeaderCanManageMembers = true, LeaderCanModerate = true };
        var groupB = new Group { Name = "乙組", ParentGroupId = root.Id, LeaderId = data.Users["leader-b"] };
        db.Groups.AddRange(groupA, groupB);
        Join(groupA, data.Users["leader-a"], data.Users["member-a"]);
        Join(groupB, data.Users["leader-b"], data.Users["member-b"]);
        await db.SaveChangesAsync();
        (data.RootId, data.GroupAId, data.GroupBId) = (root.Id, groupA.Id, groupB.Id);
        data.ArchivedId = db.Groups.Single(g => g.IsArchived).Id;
        await data.AddTopicBAsync(db, legacyPath);
        return data;
    }

    public async Task<int> AddUserAsync(UserManager<AppUser> users, string name, SystemRole role = SystemRole.Member)
    {
        var user = new AppUser { UserName = name, DisplayName = "姓名" + name, Email = name + "@example.com", Role = role, IsRegistered = true };
        var result = await users.CreateAsync(user, Password);
        Assert.True(result.Succeeded, string.Join(',', result.Errors.Select(e => e.Code)));
        return user.Id;
    }

    private async Task AddTopicBAsync(AppDbContext db, string legacyPath)
    {
        var time = new DateTime(2026, 1, 1, 9, 0, 0);
        var author = Users["member-b"];
        var topic = new Topic { GroupId = GroupBId, Subject = "T0310大寶積經042", SutraNo = "T0310", VolumeNo = 42, CreatedById = author, CreatedAt = time, LastPostAt = time.AddHours(1), LastReplyById = author, ReplyCount = 1 };
        var opening = new Post { Content = "主文內容", AuthorId = author, CreatedAt = time };
        var reply = new Post { Content = "回覆內容", AuthorId = author, CreatedAt = time.AddHours(1) };
        for (var i = 1; i <= 2; i++)
        {
            var path = $"90{i}_大寶積經校對稿.docx";
            await File.WriteAllBytesAsync(Path.Combine(legacyPath, path), DocxContent("檔案" + i));
            opening.Attachments.Add(Legacy(path, "大寶積經校對稿.docx", time));
        }

        reply.Attachments.Add(Legacy("903_遺失.docx", "遺失.docx", time));
        topic.Posts.Add(opening);
        topic.Posts.Add(reply);
        db.Topics.Add(topic);
        await db.SaveChangesAsync();
        (TopicBId, OpeningPostBId, ReplyPostBId) = (topic.Id, opening.Id, reply.Id);
        FileBId = opening.Attachments.First().Id;
        MissingFileBId = reply.Attachments.First().Id;
    }

    private static Attachment Legacy(string path, string name, DateTime time) =>
        new() { OriginalFileName = name, RelativePath = path, IsLegacy = true, FileSize = 10, UploadedAt = time };

    private static void Join(Group group, params int[] userIds)
    {
        foreach (var id in userIds)
        {
            group.Members.Add(new GroupMember { UserId = id });
        }
    }
}
