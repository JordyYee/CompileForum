namespace CompileForum.Migrator;

/// <summary>讀取舊資料庫的查詢。全部是固定文字，沒有外部輸入。編號一律轉成 int，找不到對應資料的編號轉成 null。</summary>
internal static class LegacySql
{
    public const string Users = """
        select p.ID, cast(isnull(p.lockout, 0) as bit), cast(isnull(p.adjusted, 0) as int), p.login_id, p.name, p.special, p.idno, p.class, p.email1, p.email2,
               p.teacher, p.class_time, p.class_room,
               isnull((select max(cast(s.authority as int)) from Supervisor s where s.person_id = p.ID), 0),
               (select max(l.login_time) from LoginTime l where l.person_id = p.ID),
               p.login_password
        from Person p order by p.ID
        """;

    /// <summary>可以搬移密碼的成員：已報到、有登入帳號、有密碼。舊系統比對密碼時忽略結尾的空白，len 也一樣</summary>
    public const string PasswordCondition = "isnull(adjusted, 0) > 0 and len(ltrim(rtrim(isnull(login_id, '')))) > 0 and len(isnull(login_password, '')) > 0";

    public const string Groups = """
        select g.id, g.name, parent.id, leader.ID, deputy.ID, cast(isnull(g.can_add_remove_member, 0) as bit), cast(isnull(g.can_remove_article, 0) as bit)
        from [Group] g
        left join [Group] parent on parent.id = g.parent_group_id
        left join Person leader on leader.ID = g.leader_id
        left join Person deputy on deputy.ID = g.leader2_id
        """;

    public const string GroupMembers = """
        select distinct m.group_id, m.person_id
        from Group_Person m join Person p on p.ID = m.person_id join [Group] g on g.id = m.group_id
        """;

    /// <summary>回覆數、最後回覆人與時間由帖子重新計算，不使用舊系統的統計欄位</summary>
    public const string Topics = """
        with ranked as (
            select discussion_id, proposer_id, propose_time,
                   row_number() over (partition by discussion_id order by propose_time desc, id desc) as last_no,
                   count(*) over (partition by discussion_id) as post_count,
                   min(propose_time) over (partition by discussion_id) as first_time
            from Poster where removed = 0)
        select d.id, g.id, d.subject, author.ID, case when r.post_count > 1 then r.post_count - 1 else 0 end,
               r.first_time, r.propose_time, case when r.post_count > 1 then replier.ID end, d.last_reply_time, cast(d.ToTop as int)
        from Discussion d
        left join ranked r on r.discussion_id = d.id and r.last_no = 1
        left join [Group] g on g.id = d.group_id
        left join Person author on author.ID = d.proposer_id
        left join Person replier on replier.ID = r.proposer_id
        where d.removed = 0 order by d.id
        """;

    public const string Posts = """
        select p.id, p.discussion_id, author.ID, p.content, p.propose_time
        from Poster p join Discussion d on d.id = p.discussion_id and d.removed = 0
        left join Person author on author.ID = p.proposer_id
        where p.removed = 0 order by p.id
        """;

    public const string Attachments = """
        select u.id, p.id, u.filename, cast(u.filesize as bigint), uploader.ID, u.upload_datetime
        from upload_file u
        join Poster p on p.id = u.poster_id and p.removed = 0
        join Discussion d on d.id = p.discussion_id and d.removed = 0
        left join Person uploader on uploader.ID = u.uploader_id
        where u.removed is null order by u.id
        """;

    public const string UnlinkedAttachments = """
        select u.id, u.filename, cast(u.filesize as bigint), u.upload_datetime
        from upload_file u
        where u.removed is null and not exists (
            select 1 from Poster p join Discussion d on d.id = p.discussion_id and d.removed = 0 where p.id = u.poster_id and p.removed = 0)
        order by u.id
        """;

    /// <summary>舊系統有紀錄就代表已經讀到最新一則，沒有紀錄就是未讀</summary>
    public const string TopicReads = """
        select distinct r.discussion_id, r.person_id, isnull(last.last_time, d.last_reply_time)
        from Discussion_Person r
        join Discussion d on d.id = r.discussion_id and d.removed = 0
        join Person p on p.ID = r.person_id
        outer apply (select max(propose_time) as last_time from Poster where discussion_id = d.id and removed = 0) last
        where isnull(last.last_time, d.last_reply_time) is not null
        """;

    public const string Logins = "select l.person_id, l.login_time from LoginTime l join Person p on p.ID = l.person_id where l.login_time is not null";
}
