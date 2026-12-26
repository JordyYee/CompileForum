using CompileForum.Web.Data;
using CompileForum.Web.Infrastructure;
using CompileForum.Web.Services.Security;
using Microsoft.AspNetCore.Mvc;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(o => o.AddServerHeader = false); // SEC-HTTP-50

builder.Services.AddForumOptions(builder.Configuration, builder.Environment);
builder.Services.AddForumServices();
builder.Services.AddForumIdentity();
builder.Services.AddForumDataProtection(builder.Configuration, builder.Environment);
builder.Services.AddForumRateLimits(builder.Configuration.GetValue($"{SiteOptions.Section}:{nameof(SiteOptions.LoginPermitPerMinute)}", 10));
builder.Services.AddHsts(o => o.MaxAge = TimeSpan.FromDays(365));
builder.Services.AddControllersWithViews(o =>
{
    o.Filters.Add(new AutoValidateAntiforgeryTokenAttribute());
    o.Filters.Add<AccessDeniedAuditFilter>();
});
builder.Services.Configure<CookieTempDataProviderOptions>(o =>
{
    o.Cookie.Name = "__Host-CompileForum.Temp";
    o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
});

if (!builder.Environment.IsDevelopment() && builder.Configuration["AllowedHosts"] is (null or "" or "*"))
{
    throw new InvalidOperationException("正式環境必須在 AllowedHosts 列出網站網域。");
}

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    await DevSeeder.RunAsync(app.Services);
}
else
{
    app.UseExceptionHandler("/Home/Error"); // SEC-LOG-01
    app.UseHsts();
}

app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseStatusCodePagesWithReExecute("/Home/Status/{0}");
app.UseHttpsRedirection();
app.UseRouting();
app.UseAuthentication();
app.UseRateLimiter(); // 放在驗證之後，上傳才能以使用者計次；登入與寄信以 IP 計次，不受影響
app.UseAuthorization();

// 匿名：樣式與腳本，登入頁也需要
app.MapStaticAssets().AllowAnonymous();
app.MapControllerRoute("default", "{controller=Home}/{action=Index}/{id:int?}").WithStaticAssets();
app.Run();
