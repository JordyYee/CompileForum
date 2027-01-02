using System.ComponentModel.DataAnnotations;

namespace CompileForum.Web.Infrastructure;

public sealed class SiteOptions
{
    public const string Section = "Site";

    [Required]
    public string Name { get; set; } = "編譯組義工網站";

    /// <summary>信件連結使用的網址。固定寫在設定檔，不從要求的 Host 標頭取得，避免重設密碼連結被竄改。</summary>
    [Required, Url]
    public string PublicBaseUrl { get; set; } = string.Empty;

    /// <summary>同一個 IP 每分鐘可嘗試登入的次數</summary>
    [Range(1, 1000)]
    public int LoginPermitPerMinute { get; set; } = 10;

    /// <summary>幾分鐘沒有操作就自動登出。登出前 5 分鐘會先提醒。</summary>
    [Range(10, 1440)]
    public int IdleLogoutMinutes { get; set; } = 120;

    /// <summary>
    /// 登入 Cookie 的有效時間，比閒置時間多 15 分鐘。網頁準時登出，Cookie 只在網頁已關閉時把關。
    /// 多出的時間是因為 Cookie 不會在每次操作時都延長，不能讓還在使用的人先過期。
    /// </summary>
    public TimeSpan LoginLifetime => TimeSpan.FromMinutes(IdleLogoutMinutes + 15);

    public string IdleLogoutText => IdleLogoutMinutes % 60 == 0 ? $"{IdleLogoutMinutes / 60} 小時" : $"{IdleLogoutMinutes} 分鐘";

    /// <summary>是否開放批次上傳。關閉時不顯示入口，直接輸入網址也會得到 404。使用者受過訓練後再開啟。</summary>
    public bool BatchUploadEnabled { get; set; }
}

public sealed class FileStorageOptions
{
    public const string Section = "FileStorage";

    /// <summary>舊網站的 upload 資料夾。刪除與還原帖子時會搬動裡面的檔案，需要讀寫權限。</summary>
    [Required]
    public string LegacyUploadPath { get; set; } = string.Empty;

    /// <summary>新檔案存放的資料夾。同一層會建立 WaitToDelete，存放已刪除帖子的附件。</summary>
    [Required]
    public string StoragePath { get; set; } = string.Empty;

    [Range(1, 1024)]
    public int MaxFileSizeMb { get; set; } = 15;

    /// <summary>一次最多可附的檔案數（一則帖子或一次批次上傳）</summary>
    [Range(1, 500)]
    public int MaxFilesPerSubmit { get; set; } = 10;

    /// <summary>一次送出的附件合計大小上限（一則帖子或一次批次上傳），避免多人同時上傳時主機負擔太大</summary>
    [Range(1, 10240)]
    public int MaxTotalSizeMb { get; set; } = 50;

    /// <summary>允許的副檔名。只能是系統認得檔頭的格式，見 FileTypeValidator。</summary>
    [MinLength(1)]
    public string[] AllowedExtensions { get; set; } = [];

    public long MaxFileSizeBytes => MaxFileSizeMb * 1024L * 1024L;

    public long MaxTotalSizeBytes => MaxTotalSizeMb * 1024L * 1024L;
}

public sealed class SmtpOptions
{
    public const string Section = "Smtp";

    public string Host { get; set; } = string.Empty;

    [Range(1, 65535)]
    public int Port { get; set; } = 587;

    public string UserName { get; set; } = string.Empty;

    public string Password { get; set; } = string.Empty;

    public string FromAddress { get; set; } = string.Empty;

    public string FromName { get; set; } = "編譯組義工網站";
}
