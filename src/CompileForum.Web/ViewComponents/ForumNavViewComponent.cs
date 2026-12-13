using CompileForum.Web.Services.Security;
using Microsoft.AspNetCore.Mvc;

namespace CompileForum.Web.ViewComponents;

/// <summary>側邊導覽：依權限顯示組別與管理功能</summary>
public sealed class ForumNavViewComponent(IAccessService accessService) : ViewComponent
{
    public async Task<IViewComponentResult> InvokeAsync() =>
        await accessService.GetAsync(HttpContext.RequestAborted) is { } access ? View(access) : Content(string.Empty);
}
