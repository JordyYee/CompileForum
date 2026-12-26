using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace CompileForum.Web.Services.Security;

/// <summary>
/// 登入者被拒絕存取時留下稽核紀錄（SEC-LOG-05）。
/// 沒有權限和資料不存在都回應 404，使用者分辨不出來，因此兩種都記錄，查詢時再用編號確認。
/// </summary>
public sealed class AccessDeniedAuditFilter : IAsyncResultFilter
{
    public async Task OnResultExecutionAsync(ResultExecutingContext context, ResultExecutionDelegate next)
    {
        if (context.Result is NotFoundResult && context.HttpContext.User.Identity?.IsAuthenticated == true)
        {
            await WriteAsync(context.HttpContext);
        }

        await next();
    }

    /// <summary>使用獨立的 DbContext，不會把被拒絕的操作中還沒儲存的變更一起寫入</summary>
    public static async Task WriteAsync(HttpContext context)
    {
        await using var scope = context.RequestServices.CreateAsyncScope();
        var groupId = ParseId(context.Request.Query["groupId"]);
        // 網址的查詢字串可能有姓名，只記錄路徑與組別編號
        var detail = $"{context.Request.Method} {context.Request.Path}" + (groupId is null ? string.Empty : $"，組別 {groupId}");
        await scope.ServiceProvider.GetRequiredService<AuditService>().WriteAsync(
            AuditActions.AccessDenied, context.GetRouteValue("controller") as string, ParseId(context.GetRouteValue("id")), detail, succeeded: false);
    }

    private static int? ParseId(object? value) =>
        int.TryParse(value?.ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : null;
}
