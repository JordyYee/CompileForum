using CompileForum.Web.Data.Entities;
using CompileForum.Web.Infrastructure;
using CompileForum.Web.Services.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using MimeKit;

namespace CompileForum.Web.Services.Mail;

/// <summary>產生並寄出給成員的信件。一律使用純文字，姓名與組別名稱不會被當成 HTML。</summary>
public sealed class MemberMailer(UserManager<AppUser> users, MailOutbox queue, IOptions<SiteOptions> options)
{
    private readonly SiteOptions _site = options.Value;

    /// <summary>邀請新成員報到，連結 7 天內有效</summary>
    public async Task SendInvitationAsync(AppUser user)
    {
        var link = await BuildLinkAsync(user, isInvitation: true);
        Enqueue(user, "義工網路報到及個人資料核對", $"""
            {user.DisplayName} 菩薩：

            感謝您加入編譯組義工陣容。請開啟下面的網址，設定您的登入帳號與密碼，完成網路報到：

            {link}

            連結 {InviteTokenProvider.ValidDays} 天內有效，逾期請聯絡您的組長重新寄送。
            報到後，請到「個人資料」核對您的資料。

            阿彌陀佛
            佛教正覺同修會 編譯組 敬上
            （此信由系統自動寄出，請勿直接回覆）
            """, isNotice: true);
    }

    /// <summary>新系統上線時，通知既有成員設定新密碼，連結 7 天內有效</summary>
    public async Task SendNewPasswordNoticeAsync(AppUser user)
    {
        var link = await BuildLinkAsync(user, isInvitation: true);
        Enqueue(user, "編譯組義工網站更新，請設定新密碼", $"""
            {user.DisplayName} 菩薩：

            編譯組義工網站已經更新。為了保護您的資料，舊密碼不再使用，請開啟下面的網址設定新密碼：

            {link}

            您的登入帳號不變：{user.UserName}
            連結 {InviteTokenProvider.ValidDays} 天內有效。逾期時，請在登入頁按「忘記密碼」重新取得連結。

            阿彌陀佛
            佛教正覺同修會 編譯組 敬上
            （此信由系統自動寄出，請勿直接回覆）
            """, isNotice: true);
    }

    /// <summary>忘記密碼，連結 24 小時內有效</summary>
    public async Task SendPasswordResetAsync(AppUser user)
    {
        var link = await BuildLinkAsync(user, isInvitation: false);
        Enqueue(user, "編譯組義工網站 重設密碼", $"""
            {user.DisplayName} 菩薩：

            我們收到重設密碼的要求。您的登入帳號是：{user.UserName}
            請開啟下面的網址設定新密碼，24 小時內有效：

            {link}

            如果不是您本人提出的要求，請忽略這封信，您的密碼不會改變。

            阿彌陀佛
            佛教正覺同修會 編譯組 敬上
            （此信由系統自動寄出，請勿直接回覆）
            """);
    }

    public void SendAddedToGroup(AppUser user, string operatorName, string groupName) =>
        Enqueue(user, "編譯組義工網站 加入新小組通知", $"""
            {user.DisplayName} 菩薩：

            {operatorName} 將您加入了『{groupName}』，您可以進入該小組的討論區參與討論：

            {_site.PublicBaseUrl}

            阿彌陀佛
            編譯組義工網站 自動通知
            """);

    public void SendNewMemberToLeader(AppUser leader, string operatorName, string newMemberName, string groupName) =>
        Enqueue(leader, "編譯組義工網站 新成員通知", $"""
            {leader.DisplayName} 組長：

            {operatorName} 在『{groupName}』加入了新成員『{newMemberName}』，系統自動通知您。

            阿彌陀佛
            編譯組義工網站 自動通知
            """);

    private async Task<string> BuildLinkAsync(AppUser user, bool isInvitation)
    {
        var token = isInvitation
            ? await users.GenerateUserTokenAsync(user, InviteTokenProvider.ProviderName, InviteTokenProvider.Purpose)
            : await users.GeneratePasswordResetTokenAsync(user);
        return QueryHelpers.AddQueryString(_site.PublicBaseUrl.TrimEnd('/') + "/Account/SetPassword", new Dictionary<string, string?>
        {
            ["id"] = user.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["invite"] = isInvitation ? "true" : "false",
            ["token"] = WebEncoders.Base64UrlEncode(System.Text.Encoding.UTF8.GetBytes(token)),
        });
    }

    private void Enqueue(AppUser user, string subject, string body, bool isNotice = false)
    {
        var addresses = new[] { user.Email, user.Email2 }
            .Where(a => !string.IsNullOrWhiteSpace(a) && MailboxAddress.TryParse(a, out _))
            .Select(a => a!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var address in addresses)
        {
            queue.Enqueue(new OutgoingMail(user.DisplayName, address, subject, body, isNotice ? user.Id : null));
        }
    }
}
