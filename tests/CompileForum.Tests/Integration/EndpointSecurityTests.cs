using System.Net;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace CompileForum.Tests.Integration;

[Collection(ForumFixtures.Name)]
[Trait("Category", "Security")]
public sealed class EndpointSecurityTests(ForumFactory factory)
{
    private static readonly string[] AllowedAnonymous =
    [
        "Account.AccessDenied", "Account.ForgotPassword", "Account.Login", "Account.SetPassword", "Home.Error", "Home.Status",
    ];

    private List<(string Name, ControllerActionDescriptor Action, Endpoint Endpoint)> Actions() =>
        factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .Select(e => (Endpoint: e, Action: e.Metadata.GetMetadata<ControllerActionDescriptor>()))
            .Where(x => x.Action is not null)
            .Select(x => ($"{x.Action!.ControllerName}.{x.Action.ActionName}", x.Action, x.Endpoint))
            .ToList();

    [Fact]
    public void 匿名端點_只有核可的清單() =>
        Assert.Equal(AllowedAnonymous, Actions().Where(a => a.Endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null).Select(a => a.Name).Distinct().Order());

    [Fact]
    public async Task 未登入_所有其他頁面都轉到登入頁()
    {
        var client = factory.CreateForumClient();
        var pages = Actions()
            .Where(a => a.Endpoint.Metadata.GetMetadata<IAllowAnonymous>() is null && a.Endpoint.Metadata.GetMetadata<HttpGetAttribute>() is not null)
            .Select(a => "/" + a.Name.Replace('.', '/') + "/1")
            .Distinct()
            .ToList();
        Assert.True(pages.Count > 15);

        foreach (var page in pages)
        {
            var response = await client.GetAsync(page);
            Assert.True(response.StatusCode == HttpStatusCode.Redirect && response.Headers.Location!.ToString().Contains("/Account/Login", StringComparison.Ordinal), $"{page} 回應 {response.StatusCode}");
        }
    }

    [Fact]
    public void 所有端點_都沒有停用防偽檢查() =>
        Assert.DoesNotContain(Actions(), a => a.Endpoint.Metadata.GetMetadata<IAntiforgeryMetadata>() is { RequiresValidation: false } || a.Endpoint.Metadata.OfType<IgnoreAntiforgeryTokenAttribute>().Any());

    [Fact]
    public void 所有動作_都明確標示HTTP方法() =>
        Assert.DoesNotContain(Actions(), a => a.Action.ControllerName != "Home" && a.Endpoint.Metadata.GetMetadata<HttpMethodMetadata>() is null);

    [Fact]
    public async Task 送出表單_沒有防偽權杖_被拒絕()
    {
        var client = await factory.SignInAsync("admin");

        var response = await client.Http.PostAsync($"/Topics/Delete/{factory.Data.TopicBId}", new FormUrlEncodedContent([]));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task 回應_包含安全標頭且沒有伺服器資訊()
    {
        var response = await factory.CreateForumClient().GetAsync("/Account/Login");

        var csp = Assert.Single(response.Headers.GetValues("Content-Security-Policy"));
        Assert.DoesNotContain("unsafe-inline", csp, StringComparison.Ordinal);
        Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
        Assert.Equal("DENY", Assert.Single(response.Headers.GetValues("X-Frame-Options")));
        Assert.False(response.Headers.Contains("Server"));
        var html = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(" style=", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<script>", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/css/site.css")]
    [InlineData("/js/batch.js")]
    [InlineData("/lib/bootstrap/css/bootstrap.min.css")]
    public async Task 靜態檔案_未登入也能取得(string url) =>
        Assert.Equal(HttpStatusCode.OK, (await factory.CreateForumClient().GetAsync(url)).StatusCode);
}
