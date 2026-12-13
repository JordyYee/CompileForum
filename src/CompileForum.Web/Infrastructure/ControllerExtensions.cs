using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;

namespace CompileForum.Web.Infrastructure;

public static class ControllerExtensions
{
    private const string SuccessKey = "Flash.Success";
    private const string ErrorKey = "Flash.Error";

    public static int GetUserId(this ClaimsPrincipal principal) =>
        int.Parse(
            principal.FindFirstValue(ClaimTypes.NameIdentifier) ?? throw new InvalidOperationException("尚未登入。"),
            System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>在下一個頁面上方顯示訊息。內容由 Razor 編碼輸出，可以包含主題名稱等使用者輸入。</summary>
    public static void FlashSuccess(this Controller controller, string message) =>
        controller.TempData[SuccessKey] = message;

    public static void FlashError(this Controller controller, string message) =>
        controller.TempData[ErrorKey] = message;

    public static void Flash(this Controller controller, OperationResult result, string successMessage)
    {
        if (result.Succeeded)
        {
            controller.FlashSuccess(successMessage);
        }
        else
        {
            controller.FlashError(result.Error!);
        }
    }
}
