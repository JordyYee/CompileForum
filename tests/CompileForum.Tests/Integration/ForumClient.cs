using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CompileForum.Tests.Integration;

/// <summary>模擬瀏覽器：保留 Cookie，送出表單時自動帶上防偽權杖</summary>
public sealed partial class ForumClient(HttpClient http)
{
    public HttpClient Http { get; } = http;

    public Task<HttpResponseMessage> GetAsync(string url) => Http.GetAsync(url);

    public async Task<string> GetHtmlAsync(string url)
    {
        var response = await Http.GetAsync(url);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{url} 回應 {response.StatusCode}");
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    public async Task<HttpResponseMessage> PostFormAsync(string url, params (string Key, object? Value)[] fields)
    {
        var token = await GetTokenAsync();
        var values = fields.Select(f => KeyValuePair.Create(f.Key, Convert.ToString(f.Value, System.Globalization.CultureInfo.InvariantCulture)))
            .Append(KeyValuePair.Create("__RequestVerificationToken", (string?)token));
        return await Http.PostAsync(url, new FormUrlEncodedContent(values));
    }

    public async Task<HttpResponseMessage> PostJsonAsync(string url, object body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body) };
        request.Headers.Add("X-CSRF-TOKEN", await GetTokenAsync());
        request.Headers.Add("X-Requested-With", "XMLHttpRequest");
        return await Http.SendAsync(request);
    }

    public async Task<HttpResponseMessage> UploadAsync(string fileName, byte[] content)
    {
        using var file = new ByteArrayContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        using var form = new MultipartFormDataContent { { file, "file", fileName } };
        using var request = new HttpRequestMessage(HttpMethod.Post, "/Uploads/Create") { Content = form };
        request.Headers.Add("X-CSRF-TOKEN", await GetTokenAsync());
        request.Headers.Add("X-Requested-With", "XMLHttpRequest");
        return await Http.SendAsync(request);
    }

    /// <param name="size">檔案大小（位元組）；沒有指定時只有少量內容</param>
    public async Task<int> UploadOkAsync(string fileName, int? size = null)
    {
        var content = TestData.DocxContent(fileName);
        Array.Resize(ref content, size ?? content.Length);
        var response = await UploadAsync(fileName, content);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"上傳 {fileName} 失敗：{text}");
        return JsonDocument.Parse(text).RootElement.GetProperty("id").GetInt32();
    }

    public Task<HttpResponseMessage> LoginAsync(string userName, string password) =>
        PostFormAsync("/Account/Login", ("UserName", userName), ("Password", password));

    /// <summary>登入後從版面取得權杖，登入前從登入頁的表單取得</summary>
    private async Task<string> GetTokenAsync()
    {
        var html = await Http.GetStringAsync("/Account/ForgotPassword");
        var match = TokenPattern().Match(html);
        Assert.True(match.Success, "頁面沒有防偽權杖");
        return match.Groups[1].Value;
    }

    [GeneratedRegex("name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"")]
    private static partial Regex TokenPattern();
}
