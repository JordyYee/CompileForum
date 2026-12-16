using System.ComponentModel.DataAnnotations;
using CompileForum.Web.Data.Configurations;
using CompileForum.Web.Services.Discussions;
using CompileForum.Web.Services.Security;

namespace CompileForum.Web.Models;

public static class InputLimits
{
    /// <summary>清單輸入的上限（SEC-IN-02）。實際一次可送出的檔案數另由設定檔限制。</summary>
    public const int MaxFiles = 500;
}

public sealed record StatusPage(int Code, string Title, string Message, string? TraceId);

public sealed record TopicListPage(GroupAccess Group, PagedResult<TopicRow> Topics, string? Search, string Sort, bool CanPost);

public sealed record TopicDetailsPage(
    int Id, string Subject, bool IsPinned, GroupAccess Group, PagedResult<PostView> Posts, ReplyInput Reply, bool CanPost, bool CanModerate, bool CanDeleteTopic)
{
    public IReadOnlyList<AttachmentView> StagedFiles { get; init; } = [];
}

public sealed record CreateTopicPage(GroupAccess Group, CreateTopicInput Input)
{
    public IReadOnlyList<AttachmentView> StagedFiles { get; init; } = [];
}

public sealed class CreateTopicInput
{
    public int GroupId { get; set; }

    [Display(Name = "主題名稱"), Required(ErrorMessage = "請輸入主題名稱。"), StringLength(FieldLengths.Subject, ErrorMessage = "主題名稱最多 {1} 個字。")]
    public string Subject { get; set; } = string.Empty;

    [Display(Name = "內容"), StringLength(FieldLengths.PostContent, ErrorMessage = "內容最多 {1} 個字。")]
    public string? Content { get; set; }

    [MaxLength(InputLimits.MaxFiles)]
    public List<int> AttachmentIds { get; set; } = [];
}

public sealed class ReplyInput
{
    public int TopicId { get; set; }

    [Display(Name = "回覆內容"), StringLength(FieldLengths.PostContent, ErrorMessage = "內容最多 {1} 個字。")]
    public string? Content { get; set; }

    [MaxLength(InputLimits.MaxFiles)]
    public List<int> AttachmentIds { get; set; } = [];
}

/// <summary>上傳區塊。FieldName 是送出表單時附件編號的欄位名稱。</summary>
public sealed record UploaderModel(string FieldName, IReadOnlyList<AttachmentView> StagedFiles);

/// <summary>分頁列。RouteValues 是除了 page 以外要保留的查詢參數。</summary>
public sealed record PagerModel(int Page, int TotalPages, int TotalCount, string Action, Dictionary<string, string?> RouteValues);

public sealed record BatchPage(IReadOnlyList<GroupAccess> Groups, int? SelectedGroupId);

public sealed class BatchMatchInput
{
    public int GroupId { get; set; }

    [Required, MinLength(1), MaxLength(InputLimits.MaxFiles)]
    public List<string> FileNames { get; set; } = [];
}

public sealed class BatchSubmitInput
{
    public int GroupId { get; set; }

    [StringLength(FieldLengths.PostContent, ErrorMessage = "說明文字最多 {1} 個字。")]
    public string? Content { get; set; }

    [Required, MinLength(1, ErrorMessage = "請先加入檔案。"), MaxLength(InputLimits.MaxFiles)]
    public List<BatchItemInput> Items { get; set; } = [];
}

public sealed class BatchItemInput
{
    public int AttachmentId { get; set; }

    public int? TopicId { get; set; }

    [StringLength(FieldLengths.Subject, ErrorMessage = "主題名稱最多 {1} 個字。")]
    public string? Subject { get; set; }
}
