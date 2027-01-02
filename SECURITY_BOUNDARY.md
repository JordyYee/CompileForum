# SECURITY_BOUNDARY.md — 安全開發邊界規範

> **適用對象**：從零開始開發的 ASP.NET Core Web 系統（MVC / Razor Pages / Web API）
> **技術堆疊**：C# / ASP.NET Core（.NET 8 LTS 以上）/ EF Core / Razor / JavaScript（原生或 jQuery）/ SQL Server · PostgreSQL · MySQL
> **定位**：本檔定義開發時「**不可越過的線**」，以及「**越線前必須做的事**」。不綁定任何特定專案，新專案開始時複製到 repo 根目錄，填寫第 0.4 節的適用性表後即可使用。
> **版本**：v2.0（2026-10-31）

---

## 目錄

0. 使用方式
1. 核心原則與信任邊界
2. 專案起手式（Day 0 基線）
3. 身分驗證
4. 授權
5. 輸入驗證
6. 資料庫存取（SQL Server / PostgreSQL / MySQL）
7. 輸出編碼與 XSS
8. CSRF
9. Web API 專屬規則
10. 檔案上傳與下載
11. 機密與設定管理
12. HTTP 傳輸、Cookie、安全標頭、CORS
13. 對外呼叫、服務間通訊與 SSRF
14. 錯誤處理、日誌與稽核
15. 相依套件與供應鏈
16. 部署與營運
17. AI / LLM 整合（選用）
18. 安全測試與驗證管線
19. 例外申請流程
20. 確認閘門
21. 檢查清單（提交前 / 上線前）
- 附錄 A：資料分級
- 附錄 B：工具建議
- 附錄 C：參考來源

---

## 0. 使用方式

### 0.1 等級定義

| 等級 | 標記 | 意義 | 違反時 |
|------|------|------|--------|
| 禁止 | 🔴 **MUST NOT** | 正式環境程式碼中不得出現 | 視為缺陷，Code Review 必退 |
| 必須 | 🟠 **MUST** | 預設必做；做不到需走第 19 節例外申請 | 視為缺陷，需補做 |
| 建議 | 🟡 **SHOULD** | 最佳實踐，沒有特殊理由就應遵守 | Review 時提醒 |

### 0.2 規則編號

每條規則都有編號（例如 `SEC-DB-02`）。Code Review 意見、commit 訊息、程式註解直接引用編號即可：

```csharp
// SEC-OUT-02 例外：內容為系統產生的常數 HTML，不含使用者輸入，見 EX-2026-001
@Html.Raw(Model.StaticBannerHtml)
```

### 0.3 新專案導入步驟

1. 將本檔複製到新專案 repo 根目錄
2. 填寫 0.4 節「專案適用性」，把不適用的章節標成 N/A
3. 依第 2 節建立 Day 0 基線（csproj、`.gitignore`、`Program.cs`）
4. 依第 18 節建立安全檢查管線
5. 開發期間有例外就登記在第 19 節；上線前跑一次第 21.2 節檢查清單

### 0.4 專案適用性（每個專案填寫）

| 項目 | 本專案 | 影響章節 |
|------|--------|---------|
| 專案類型 | ☑ MVC ☐ Razor Pages ☐ Web API ☐ 混合 | 7、8、9 |
| 資料庫 | ☑ SQL Server ☐ PostgreSQL ☐ MySQL | 6 |
| 身分驗證 | ☑ ASP.NET Core Identity ☐ 外部 OIDC / SSO ☐ JWT（API） | 3 |
| 是否處理個資 | ☑ 是 ☐ 否 | 6.6、14、附錄 A |
| 是否有檔案上傳 | ☑ 是 ☐ 否 | 10 |
| 是否呼叫外部 API / 其他服務 | ☐ 是 ☑ 否（只有 SMTP 寄信） | 13 |
| 是否整合 LLM | ☐ 是 ☑ 否 | 17 |
| 部署方式 | ☑ IIS ☐ Docker ☐ 雲端 PaaS | 16 |
| 前方是否有反向代理 | ☐ 是（＿＿＿＿）☑ 否 | 12.2 |

---

## 1. 核心原則與信任邊界

### 1.1 五條核心原則

| 原則 | 說明 |
|------|------|
| **預設拒絕** | 沒有明確允許就是禁止：授權、CORS、檔案類型、輸入格式一律採白名單 |
| **最小權限** | 程式、資料庫帳號、服務帳號、使用者角色只給完成工作所需的最小權限 |
| **縱深防禦** | 不依賴單一防線，例如輸入驗證、參數化查詢、輸出編碼三層都要做 |
| **失敗即安全** | 發生錯誤時拒絕存取，而不是放行；錯誤訊息不洩漏內部資訊 |
| **不信任輸入** | 所有跨越信任邊界的資料都要重新驗證 |

### 1.2 信任邊界

**每跨過一條邊界，資料就必須重新驗證。**

```
 ┌──────────────────────────── 不可信區（Untrusted） ────────────────────────────┐
 │  瀏覽器 / 表單 / URL / Cookie / Header / 上傳檔案 / 第三方 API 回應 / LLM 輸出   │
 └───────────────────────────────────┬──────────────────────────────────────────┘
                                     │ ① 反向代理 / Web Server（TLS 終結）
 ┌───────────────────────────────────▼──────────────────────────────────────────┐
 │  ASP.NET Core 管線：安全標頭 → 速率限制 → Authentication → Authorization         │
 │  ② Controller / Razor Page / Endpoint（Model Binding、驗證、授權）               │
 │  ─────────────────────────────────────────────────────────────────────────── │
 │  Service 層（業務規則、資源擁有權檢查）                                          │
 │  ③ Repository / DbContext（參數化查詢）                                          │
 └────────┬─────────────────────────┬────────────────────────────┬──────────────┘
          │ ④ DB 連線（TLS）         │ ⑤ 內部服務（S2S）           │ ⑥ 外部服務
 ┌────────▼─────────┐   ┌───────────▼──────────┐   ┌─────────────▼─────────────┐
 │ SQL Server /     │   │ 其他微服務 / 搜尋引擎 /│   │ 第三方 API / 金流 / LLM     │
 │ PostgreSQL/MySQL │   │ 快取 / 訊息佇列       │   │                           │
 └──────────────────┘   └──────────────────────┘   └───────────────────────────┘
```

**SEC-TB-01** 🟠 前端驗證只是使用體驗，**伺服器端必須重做所有驗證**。
**SEC-TB-02** 🟠 內部服務傳來的資料（⑤）也是不可信輸入，接收端仍要驗證格式與授權。
**SEC-TB-03** 🟠 第三方 API 與 LLM 的回應（⑥）視同使用者輸入，輸出前要編碼，使用前要驗證。
**SEC-TB-04** 🔴 不得以「這頁只有管理員會用」、「這是內網系統」作為省略驗證、授權或輸出編碼的理由。

---

## 2. 專案起手式（Day 0 基線）

> 專案建立當天就要完成。之後再補的成本遠高於一開始就做。

### 2.1 csproj 基線

```xml
<PropertyGroup>
  <Nullable>enable</Nullable>
  <ImplicitUsings>enable</ImplicitUsings>
  <!-- 啟用 .NET 內建程式碼分析（含安全規則 CA2xxx、CA3xxx、CA5xxx） -->
  <AnalysisMode>Recommended</AnalysisMode>
  <EnableNETAnalyzers>true</EnableNETAnalyzers>
  <!-- 還原套件時檢查已知漏洞，含間接相依 -->
  <NuGetAudit>true</NuGetAudit>
  <NuGetAuditMode>all</NuGetAuditMode>
  <NuGetAuditLevel>moderate</NuGetAuditLevel>
  <!-- 套件有中 / 高 / 嚴重漏洞時建置失敗 -->
  <WarningsAsErrors>$(WarningsAsErrors);NU1902;NU1903;NU1904</WarningsAsErrors>
</PropertyGroup>
```

部分安全分析規則預設不啟用（例如污點分析類的 `CA3001`），需在 repo 根目錄的 `.editorconfig` 明確開啟：

```ini
[*.cs]
dotnet_diagnostic.CA2100.severity = error   # SQL 字串可能含使用者輸入
dotnet_diagnostic.CA3001.severity = error   # SQL Injection（污點分析）
dotnet_diagnostic.CA3003.severity = error   # 檔案路徑注入
dotnet_diagnostic.CA3075.severity = error   # 不安全的 XML 處理（XXE）
dotnet_diagnostic.CA5350.severity = error   # 弱加密演算法（TripleDES、SHA1）
dotnet_diagnostic.CA5351.severity = error   # 已破解的加密演算法（MD5、DES）
```

### 2.2 `.gitignore` 基線（除 Visual Studio 範本外，額外加入）

```gitignore
# 機密與本機設定
.env
.env.*
!.env.example
appsettings.Development.json
appsettings.*.local.json
secrets.json
*.pfx
*.p12
*.key
*.pem

# 上傳檔、日誌、DataProtection 金鑰
App_Data/uploads/
logs/
keys/
```

### 2.3 `Program.cs` 安全基線（MVC 範例）

```csharp
using System.Net;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;

var builder = WebApplication.CreateBuilder(args);

// SEC-HTTP-06：不回傳 Server 標頭
builder.WebHost.ConfigureKestrel(o => o.AddServerHeader = false);

// SEC-CSRF-01：所有非 GET 請求自動驗證 Antiforgery Token
builder.Services.AddControllersWithViews(o =>
    o.Filters.Add(new AutoValidateAntiforgeryTokenAttribute()));

// SEC-AZ-01：預設要求登入，公開頁面才明確標 [AllowAnonymous]
builder.Services.AddAuthorization(o =>
    o.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

// SEC-HTTP-10：位於反向代理後方時，只信任已知代理（沒有反向代理就移除這段與 UseForwardedHeaders）
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    o.KnownProxies.Add(IPAddress.Parse(builder.Configuration["ReverseProxy:Ip"]!));
});

// SEC-AUTH-03：登入等敏感端點的速率限制
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("login", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
});

// SEC-SEC-07：DataProtection 金鑰持久化（Cookie、Antiforgery Token 的加密都靠它）
builder.Services.AddDataProtection()
    .SetApplicationName("MyApp")
    .PersistKeysToFileSystem(new DirectoryInfo(builder.Configuration["DataProtection:KeyPath"]!));

builder.Services.AddHsts(o =>
{
    o.MaxAge = TimeSpan.FromDays(365);
    o.IncludeSubDomains = true;
});
builder.Services.AddProblemDetails();

var app = builder.Build();

app.UseForwardedHeaders();                 // 必須最先執行，後面的 IP / Scheme 判斷才正確
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error"); // SEC-LOG-01：正式環境不顯示例外細節
    app.UseHsts();                          // SEC-HTTP-01
}
app.UseHttpsRedirection();
app.UseMiddleware<SecurityHeadersMiddleware>(); // SEC-HTTP-04，實作見 12.4
app.UseStaticFiles();                       // 位於 UseAuthorization 之前 → 靜態檔公開，勿放敏感檔案
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapControllerRoute("default", "{controller=Home}/{action=Index}/{id?}");
app.Run();
```

> 錯誤頁 Action（`/Home/Error`）要標 `[AllowAnonymous]`，否則未登入使用者遇到錯誤時會被導向登入頁。

### 2.4 環境分離

**SEC-ENV-01** 🟠 至少區分 `Development`、`Staging`、`Production` 三種環境，每個環境的資料庫、金鑰、帳號完全獨立。
**SEC-ENV-02** 🔴 不得在開發或測試環境使用正式環境的資料庫連線、金鑰、帳號。
**SEC-ENV-03** 🔴 不得把正式環境的個資複製到開發或測試環境；需要真實資料時，先做遮罩或假資料替換。
**SEC-ENV-04** 🟠 只在開發環境啟用的功能（`UseDeveloperExceptionPage`、Swagger UI、`EnableSensitiveDataLogging`、略過憑證驗證、測試帳號種子資料），一律用 `IsDevelopment()` 包住，**不得只靠註解或設定檔開關**。

---

## 3. 身分驗證（Authentication）

### 3.1 通則

**SEC-AUTH-01** 🔴 不得自行實作登入機制（自己比對密碼、自己產生 Session ID 或 Token）。使用 ASP.NET Core Identity，或外部 OIDC 提供者（Entra ID、Keycloak、Duende IdentityServer 等）。
**SEC-AUTH-02** 🔴 不得自行實作密碼雜湊。Identity 內建的 `PasswordHasher`（PBKDF2）可直接使用；非 Identity 情境只能用 Argon2id、BCrypt，或 `Rfc2898DeriveBytes.Pbkdf2`（SHA-256、迭代次數 ≥ 600,000）。**禁止** MD5、SHA1、未加鹽的 SHA-256、可逆加密。
**SEC-AUTH-03** 🟠 登入、註冊、忘記密碼、寄送驗證碼的端點都要有**速率限制**與**帳號鎖定**。
**SEC-AUTH-04** 🟠 登入失敗、忘記密碼的回應不得區分「帳號不存在」與「密碼錯誤」（防止帳號列舉）。
**SEC-AUTH-05** 🟠 登出時同時清除驗證 Cookie 與 Session；使用 OIDC 時也要通知身分提供者登出。
**SEC-AUTH-06** 🟠 敏感操作（改密碼、改 Email、改權限、刪除帳號、匯出個資）需重新輸入密碼或通過 MFA。
**SEC-AUTH-07** 🟠 修改密碼、重設密碼、移除角色後，要讓該使用者其他裝置的既有登入失效（Identity：`UpdateSecurityStampAsync`）。
**SEC-AUTH-08** 🔴 不得把登入狀態或身分資訊存在 `Session`、`TempData`、`localStorage`、`sessionStorage`；身分只來自驗證 Cookie 或 Bearer Token 的 Claims。

### 3.2 ASP.NET Core Identity 建議設定

```csharp
builder.Services.AddDefaultIdentity<IdentityUser>(o =>
{
    o.Password.RequiredLength = 12;               // 長度比複雜度重要（NIST SP 800-63B）
    o.Password.RequireNonAlphanumeric = false;
    o.Lockout.MaxFailedAccessAttempts = 5;
    o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
    o.Lockout.AllowedForNewUsers = true;
    o.SignIn.RequireConfirmedAccount = true;      // 需完成 Email 驗證才能登入
    o.User.RequireUniqueEmail = true;
})
.AddEntityFrameworkStores<AppDbContext>();

builder.Services.ConfigureApplicationCookie(o =>
{
    o.Cookie.HttpOnly = true;
    o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    o.Cookie.SameSite = SameSiteMode.Lax;
    o.ExpireTimeSpan = TimeSpan.FromHours(8);
    o.SlidingExpiration = true;
});

// 讓 SEC-AUTH-07 的 SecurityStamp 變更更快生效（預設 30 分鐘）
builder.Services.Configure<SecurityStampValidatorOptions>(o =>
    o.ValidationInterval = TimeSpan.FromMinutes(5));
```

> 登入時 `PasswordSignInAsync(..., lockoutOnFailure: true)` 的最後一個參數**必須是 true**，否則帳號鎖定不會生效。

### 3.3 JWT（API 情境）

**SEC-AUTH-10** 🔴 不得關閉 `ValidateIssuer`、`ValidateAudience`、`ValidateLifetime`、`ValidateIssuerSigningKey`；不得接受 `alg: none`。
**SEC-AUTH-11** 🟠 對稱簽章金鑰長度 ≥ 256 bit，存放於機密設定（第 11 節）；能用非對稱金鑰（RS256 / ES256）時優先使用。
**SEC-AUTH-12** 🟠 Access Token 有效期 ≤ 15 分鐘；`ClockSkew` 設為 1 分鐘以內（預設是 5 分鐘）。
**SEC-AUTH-13** 🟠 Refresh Token 每次使用都要換發新的（Rotation），資料庫只存雜湊值，並支援撤銷。
**SEC-AUTH-14** 🟠 瀏覽器端不得把 Token 存在 `localStorage`（任何 XSS 都能讀走）；SPA 優先採 BFF 模式，由後端以 HttpOnly Cookie 保存 Token。

---

## 4. 授權（Authorization）

**SEC-AZ-01** 🟠 **預設拒絕**：設定全域 `FallbackPolicy` 要求登入（見 2.3），公開頁面才明確標 `[AllowAnonymous]`。
**SEC-AZ-02** 🟠 每個 `[AllowAnonymous]` 旁邊都要加註解說明為何公開。
**SEC-AZ-03** 🟠 **資源擁有權檢查（防 IDOR）**：凡是路由或參數帶 ID 的讀寫操作，都要驗證「這筆資料屬於目前使用者或其所屬組織」，不能只驗證已登入。

```csharp
// ❌ 只驗證已登入：任何人改網址上的 id 就能看別人的訂單
var order = await _db.Orders.FindAsync(id);

// ✅ SEC-AZ-03：擁有者條件寫在查詢裡
var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
var order = await _db.Orders
    .AsNoTracking()
    .FirstOrDefaultAsync(o => o.Id == id && o.OwnerId == userId, ct);
if (order is null) return NotFound(); // 不存在與無權限回相同結果，不洩漏資料是否存在
```

**SEC-AZ-04** 🟠 規則複雜或可重用時，使用 Policy + `IAuthorizationHandler`（資源型授權），不要在每個 Action 裡散寫 `if (User.IsInRole(...))`。
**SEC-AZ-05** 🔴 不得以前端傳入的欄位（hidden input、Query String、JSON 內的 `userId`、`role`、`isAdmin`、`tenantId`）決定身分或權限；一律從 `User.Claims` 取得。
**SEC-AZ-06** 🔴 管理後台（Admin Area）的 Controller 必須在類別層級標 `[Authorize(Roles = ...)]` 或 `[Authorize(Policy = ...)]`。
**SEC-AZ-07** 🟠 防止大量指派（Mass Assignment）：寫入時使用專用的輸入 DTO / ViewModel，**不得直接以 EF Entity 作為 Action 參數**。
**SEC-AZ-08** 🟠 多租戶系統使用 EF Core Global Query Filter 自動加上 `TenantId` 條件，並以測試驗證無法跨租戶讀取。
**SEC-AZ-09** 🟡 使用 GUID 當主鍵可以增加猜 ID 的難度，但**不能取代** SEC-AZ-03 的擁有權檢查。
**SEC-AZ-10** 🟠 角色與權限的變更本身需要更高權限，且必須寫入稽核紀錄（SEC-LOG-05）；使用者不可提升自己的權限。

---

## 5. 輸入驗證

**SEC-IN-01** 🟠 Action 參數使用 DTO + DataAnnotations（`[Required]`、`[StringLength]`、`[Range]`、`[EmailAddress]`、`[RegularExpression]`），或 FluentValidation；MVC 需檢查 `ModelState.IsValid`（`[ApiController]` 會自動回 400）。
**SEC-IN-02** 🟠 字串欄位一律設**長度上限**，並與資料庫欄位長度一致；集合參數也要設數量上限（例如批次操作最多 500 筆）。
**SEC-IN-03** 🟠 排序欄位、篩選欄位、列舉值一律用**白名單對應**，不得直接帶入查詢。

```csharp
// ✅ SEC-IN-03：排序欄位白名單
private static readonly Dictionary<string, Expression<Func<Order, object>>> SortMap = new()
{
    ["date"] = o => o.CreatedAt,
    ["amount"] = o => o.Amount,
};
var sortExpr = SortMap.GetValueOrDefault(sortBy ?? "", o => o.CreatedAt);
```

**SEC-IN-04** 🟠 請求大小沿用 Kestrel / IIS 預設（約 30 MB）；需要放大的 Action 個別標 `[RequestSizeLimit]`，不得全域解除限制。
**SEC-IN-05** 🔴 重新導向的目標（`returnUrl` 等）必須用 `Url.IsLocalUrl()` 驗證，或改用 `LocalRedirect()`，防止 Open Redirect。
**SEC-IN-06** 🔴 不得對不可信資料使用 `BinaryFormatter`、`SoapFormatter`、`NetDataContractSerializer`、`LosFormatter`；Newtonsoft.Json 的 `TypeNameHandling` 必須是 `None`。使用 `System.Text.Json`。
**SEC-IN-07** 🟠 解析 XML 時設定 `DtdProcessing = DtdProcessing.Prohibit`、`XmlResolver = null`，防止 XXE。
**SEC-IN-08** 🟠 Regex 處理使用者輸入時要設逾時：`new Regex(pattern, options, TimeSpan.FromSeconds(1))`，防止 ReDoS。
**SEC-IN-09** 🟡 數值與日期使用強型別參數（`int`、`decimal`、`DateOnly`）接收，不要用 `string` 接收後再自行轉型。
**SEC-IN-10** 🟠 業務邏輯驗證在伺服器端完成：金額、數量不得為負、狀態轉換要合法（例如「已出貨」不能改回「待付款」）、同一張優惠券不得重複使用。

---

## 6. 資料庫存取（SQL Server / PostgreSQL / MySQL）

### 6.1 EF Core 通則

**SEC-DB-01** 🟠 預設使用 EF Core LINQ 查詢，LINQ 會自動參數化。
**SEC-DB-02** 🔴 **禁止 SQL 字串串接，也禁止把 `$""` 插值字串傳給 `*Raw` 方法。**

| 方法 | 允許寫法 | 禁止寫法 |
|------|---------|---------|
| `FromSql` / `SqlQuery<T>` / `ExecuteSql`（EF Core 7+） | `$"... WHERE Id = {id}"`（**會自動參數化**） | — |
| `FromSqlRaw` / `ExecuteSqlRaw` / `SqlQueryRaw<T>` | 常數 SQL，或 `"... = {0}", id` 位置參數 | `$"... = {id}"`、`"... = " + id` |
| ADO.NET / Dapper | `@id` 參數 + 參數物件 | `CommandText = "..." + id` |

```csharp
// ✅ 自動參數化
var users = await _db.Users
    .FromSql($"SELECT * FROM Users WHERE Email = {email}")
    .ToListAsync(ct);

// ❌ SEC-DB-02：看起來很像，但 FromSqlRaw + $"" 是直接拼接字串，可被注入
var users = await _db.Users
    .FromSqlRaw($"SELECT * FROM Users WHERE Email = '{email}'")
    .ToListAsync(ct);

// ✅ Dapper
var user = await conn.QuerySingleOrDefaultAsync<User>(
    "SELECT * FROM Users WHERE Email = @Email", new { Email = email });
```

**SEC-DB-03** 🔴 **識別字（資料表名、欄位名、排序方向）無法參數化**，只能用白名單對應（同 SEC-IN-03）。
**SEC-DB-04** 🟠 預存程序（Stored Procedure）內的動態 SQL 同樣要參數化：SQL Server 用 `sp_executesql` 搭配參數、PostgreSQL 用 `format('%I', ...)` 處理識別字並以 `USING` 傳值、MySQL 用 `PREPARE ... EXECUTE ... USING`。
**SEC-DB-05** 🔴 `EnableSensitiveDataLogging()`、`EnableDetailedErrors()`、Npgsql 的 `Include Error Detail=true` 只能在開發環境啟用（它們會把參數值與資料寫進日誌或錯誤訊息）。
**SEC-DB-06** 🟡 `LIKE` / `ILIKE` 查詢要跳脫使用者輸入中的 `%`、`_`，避免意外的全表比對：`EF.Functions.Like(x.Name, $"%{Escape(keyword)}%", "\\")`。
**SEC-DB-07** 🟠 列表查詢一律分頁並設上限（例如 `Take(Math.Min(pageSize, 100))`）；唯讀查詢使用 `AsNoTracking()`。
**SEC-DB-08** 🟡 會被多人同時修改的資料加上並行控制欄位（SQL Server `rowversion`、PostgreSQL `xmin`、MySQL 以版本號欄位 + `[ConcurrencyCheck]`），避免後寫覆蓋先寫。

### 6.2 Migration 與結構變更

**SEC-DB-10** 🔴 正式環境的 Web 應用程式啟動時，不得執行 `Database.Migrate()` 或 `EnsureCreated()`，也不得開放 `UseMigrationsEndPoint()`（只限開發環境）。
**SEC-DB-11** 🟠 正式環境的結構變更，使用 `dotnet ef migrations script --idempotent` 產生 SQL 並經審核，或使用 Migration Bundle，由**專用的 Migration 帳號**執行。
**SEC-DB-12** 🟠 結構變更遵守「**先改資料庫、後部署程式**」，並保持向下相容（先加欄位，舊程式停用後才刪欄位）。

### 6.3 資料庫帳號與權限

**SEC-DB-20** 🟠 至少分成兩個帳號：

| 帳號 | 權限 | 誰使用 |
|------|------|--------|
| `app_rw`（應用程式） | 只有 `SELECT / INSERT / UPDATE / DELETE` | Web 應用程式連線字串 |
| `app_migrator`（結構變更） | `CREATE / ALTER / DROP`（限該資料庫） | 部署流程，**不放在 Web 應用程式設定中** |

> 報表、BI 等只需要讀取的用途，再另建 `app_ro`，只給 `SELECT`。

**SEC-DB-21** 🔴 應用程式不得使用管理員帳號連線：SQL Server 的 `sa` / `db_owner`、PostgreSQL 的 `postgres` / 超級使用者、MySQL 的 `root`。

**SQL Server**

```sql
CREATE LOGIN app_rw WITH PASSWORD = '<由密碼產生器產生，存入機密設定>';
USE MyAppDb;
CREATE USER app_rw FOR LOGIN app_rw;
ALTER ROLE db_datareader ADD MEMBER app_rw;
ALTER ROLE db_datawriter ADD MEMBER app_rw;
-- 需要執行預存程序時再個別授權：GRANT EXECUTE ON SCHEMA::app TO app_rw;
```

**PostgreSQL**

```sql
CREATE ROLE app_rw LOGIN PASSWORD '<由密碼產生器產生，存入機密設定>';
REVOKE ALL ON DATABASE myapp FROM PUBLIC;
GRANT CONNECT ON DATABASE myapp TO app_rw;
REVOKE CREATE ON SCHEMA public FROM PUBLIC;   -- PostgreSQL 15 起已是預設

GRANT USAGE ON SCHEMA app TO app_rw;
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA app TO app_rw;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA app TO app_rw;

-- 讓 app_migrator 日後建立的資料表自動授權給 app_rw
ALTER DEFAULT PRIVILEGES FOR ROLE app_migrator IN SCHEMA app
    GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO app_rw;
ALTER DEFAULT PRIVILEGES FOR ROLE app_migrator IN SCHEMA app
    GRANT USAGE, SELECT ON SEQUENCES TO app_rw;
```

**MySQL**

```sql
-- 限定來源網段，並強制使用 TLS
CREATE USER 'app_rw'@'10.0.1.%' IDENTIFIED BY '<由密碼產生器產生，存入機密設定>' REQUIRE SSL;
GRANT SELECT, INSERT, UPDATE, DELETE ON myapp.* TO 'app_rw'@'10.0.1.%';
```

### 6.4 連線字串安全參數

**SEC-DB-30** 🟠 資料庫連線必須走 TLS，**正式環境不得信任任意憑證**。
**SEC-DB-31** 🔴 連線字串中的密碼不得寫在版控內的設定檔（見第 11 節）。

```text
# SQL Server（Microsoft.Data.SqlClient）
Server=db.internal;Database=MyAppDb;User Id=app_rw;Password=<機密設定>;Encrypt=True;TrustServerCertificate=False

# PostgreSQL（Npgsql）
Host=db.internal;Database=myapp;Username=app_rw;Password=<機密設定>;SSL Mode=VerifyFull;Root Certificate=/etc/ssl/db-ca.pem

# MySQL（MySqlConnector / Pomelo）
Server=db.internal;Database=myapp;User=app_rw;Password=<機密設定>;SslMode=VerifyFull;SslCa=/etc/ssl/db-ca.pem;AllowLoadLocalInfile=false;AllowUserVariables=false
```

> 優先使用整合式驗證或受控識別（Windows 驗證、Azure Managed Identity、AWS IAM 驗證），連線字串內就不必有密碼。

### 6.5 各資料庫的額外邊界

| 資料庫 | 必須注意 |
|--------|---------|
| **SQL Server** | `TrustServerCertificate=True` 只允許在開發環境；停用 `xp_cmdshell`、`OLE Automation`；應用帳號不得有 `CONTROL`、`ALTER ANY` 類權限；機敏欄位可評估 Always Encrypted 或 Dynamic Data Masking |
| **PostgreSQL** | `pg_hba.conf` 只允許應用程式所在網段，驗證方式用 `scram-sha-256`（不用 `md5` 或 `trust`）；明確設定 `search_path`，避免同名物件劫持；`ILIKE` 同樣適用 SEC-DB-06 |
| **MySQL** | `sql_mode` 必須包含 `STRICT_TRANS_TABLES`（避免資料被靜默截斷而繞過長度驗證）；字元集統一 `utf8mb4`；`local_infile=0`；帳號主機不使用 `'%'` |
| **共通** | 資料庫不得直接對公網開放埠號（1433 / 5432 / 3306）；備份檔加密，並定期實際還原測試 |

### 6.6 個資與敏感資料

**SEC-DB-40** 🟠 依附錄 A 的資料分級處理欄位；「機密」以上等級（身分證字號、病歷、銀行帳號）需欄位加密（AES-256-GCM，金鑰存在機密設定或 Key Vault，**不與資料放在同一個資料庫**）。
**SEC-DB-41** 🟠 個資顯示時預設遮罩（例如 `A12****789`、`09**-***-123`），查看完整內容需權限並記錄稽核。
**SEC-DB-42** 🟠 只收集業務需要的個資（資料最小化），並訂定保存期限與刪除機制。
**SEC-DB-43** 🔴 不得把信用卡完整卡號、CVV 存入自己的資料庫；金流一律交給符合 PCI DSS 的第三方處理。

---

## 7. 輸出編碼與 XSS

### 7.1 Razor（伺服器端）

**SEC-OUT-01** 🟠 Razor 的 `@變數` 預設會做 HTML 編碼，直接使用即可。
**SEC-OUT-02** 🔴 `@Html.Raw()` 不得輸出任何可能含使用者輸入的內容，包含 `TempData` / `ViewBag` 訊息、資料庫欄位、例外訊息、第三方 API 回應。確實需要輸出 HTML（例如富文字編輯器內容）時：
  1. 儲存或輸出前經 **HtmlSanitizer**（NuGet `HtmlSanitizer`）白名單清理；
  2. 該行加註 `// SEC-OUT-02 例外：<來源與清理方式>`。

```cshtml
@* ❌ SEC-OUT-02：訊息裡只要有使用者輸入（例如商品名稱），就形成 XSS *@
@Html.Raw(TempData["Message"])

@* ✅ 直接輸出，Razor 自動編碼 *@
@TempData["Message"]
```

```csharp
// ✅ 富文字內容：寫入資料庫前清理（HtmlSanitizer 建議註冊為 Singleton）
var sanitizer = new HtmlSanitizer();
sanitizer.AllowedTags.Remove("iframe");
article.Content = sanitizer.Sanitize(input.Content);
```

**SEC-OUT-03** 🟠 在 `<script>` 區塊內放伺服器端資料時，一律用 JSON 序列化，不得直接塞進 JS 字串：

```cshtml
<script>
    // ✅ System.Text.Json 預設會跳脫 < > & '，可避免 </script> 提前結束區塊
    const config = @Json.Serialize(Model.ClientConfig);
</script>
```

更好的做法是放在 `data-*` 屬性中，由 JS 讀取（也比較容易符合 CSP）：

```cshtml
<div id="app" data-user-name="@Model.UserName"></div>
```

**SEC-OUT-04** 🟠 輸出到 HTML 屬性的使用者資料：URL 只允許 `https:` / `http:` / 相對路徑（擋下 `javascript:`、`data:`）；不得放進 `onclick="..."` 等事件屬性或 `style` 屬性。
**SEC-OUT-05** 🟠 使用者上傳的 SVG、HTML 屬於「可執行內容」：以 `<img src>` 方式顯示（瀏覽器不會執行 img 內 SVG 的腳本），或清理後才 inline 輸出。

### 7.2 JavaScript（瀏覽器端）

**SEC-OUT-10** 🟠 顯示文字一律使用 `textContent`；jQuery 使用 `.text()`。
**SEC-OUT-11** 🔴 不得把 API 回應、URL 參數、使用者輸入直接指派給 `innerHTML`、`outerHTML`、`insertAdjacentHTML`、`document.write`，也不得傳給 jQuery 的 `.html()`、`.append(字串)`、`$(字串)`。真的需要渲染 HTML 時，先經 DOMPurify 清理。
**SEC-OUT-12** 🔴 禁止 `eval()`、`new Function()`、`setTimeout("字串")`、`setInterval("字串")`。
**SEC-OUT-13** 🟠 對話框、提示元件（SweetAlert2、Toast、Bootstrap Modal）顯示動態資料時使用純文字參數（例如 SweetAlert2 的 `text:`），只有常數 HTML 才能用 `html:`。
**SEC-OUT-14** 🟠 前端重新導向（`location.href = ...`）的目標若來自 URL 參數，需驗證是站內路徑。
**SEC-OUT-15** 🟠 使用 `postMessage` 接收訊息時必須檢查 `event.origin`；送出時指定目標 origin，不使用 `'*'`。
**SEC-OUT-16** 🟡 新頁面不寫 inline `<script>` 與 inline 事件（`onclick=`），改用外部 JS + `addEventListener`，才能套用嚴格的 CSP。

```javascript
(function () {
    'use strict';

    // ✅ SEC-OUT-10：以 DOM API 建立元素，而不是拼接 HTML 字串
    function renderRow(item) {
        const tr = document.createElement('tr');
        const td = document.createElement('td');
        td.textContent = item.name;
        tr.appendChild(td);
        return tr;
    }

    // ✅ SEC-OUT-13
    function showError(message) {
        Swal.fire({ icon: 'error', title: '操作失敗', text: message });
    }

    // ✅ 必須組 HTML 時的跳脫函式
    const escapeHtml = (s) => String(s ?? '')
        .replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;')
        .replace(/"/g, '&quot;').replace(/'/g, '&#39;');
})();
```

---

## 8. CSRF

**SEC-CSRF-01** 🟠 MVC 全域加入 `AutoValidateAntiforgeryTokenAttribute`（見 2.3）；Razor Pages 預設已驗證；Minimal API 使用表單時加上 `app.UseAntiforgery()`。
**SEC-CSRF-02** 🟠 表單使用 Tag Helper `<form asp-action="...">`（會自動帶 Token）；AJAX 從頁面讀取 Token，放在 `RequestVerificationToken` Header：

```javascript
const token = document.querySelector('input[name="__RequestVerificationToken"]').value;
await fetch('/Orders/Cancel', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', 'RequestVerificationToken': token },
    body: JSON.stringify({ id }),
});
```

**SEC-CSRF-03** 🔴 會改變狀態的操作（新增、修改、刪除、登出、寄信、付款）**不得使用 GET**。
**SEC-CSRF-04** 🟠 純 API（Bearer Token、不依賴 Cookie）可以不驗證 Antiforgery，但該 Controller 必須限定只接受非 Cookie 的驗證方案（`[Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]`）。
**SEC-CSRF-05** 🔴 不得在使用 Cookie 驗證的端點上標 `[IgnoreAntiforgeryToken]`。

---

## 9. Web API 專屬規則

**SEC-API-01** 🟠 回應使用專用的輸出 DTO，**不得直接回傳 EF Entity**（避免洩漏密碼雜湊、內部欄位、導覽屬性造成的大量資料）。
**SEC-API-02** 🟠 錯誤回應統一使用 ProblemDetails（RFC 9457），正式環境不含例外細節。
**SEC-API-03** 🟠 所有列表 API 都要分頁，並設最大頁面大小。
**SEC-API-04** 🟠 Swagger / OpenAPI UI 只在開發環境啟用；正式環境需要時必須加上驗證保護。
**SEC-API-05** 🟠 API 依呼叫者（使用者 ID 或 API Key）設定速率限制，不只依 IP。
**SEC-API-06** 🟠 只接受預期的 `Content-Type`（例如 `[Consumes("application/json")]`），拒絕其他格式。
**SEC-API-07** 🟡 冪等性：付款、建立訂單等不可重複執行的操作，支援 `Idempotency-Key` Header，避免重送造成重複扣款。
**SEC-API-08** 🟠 GraphQL / OData 等可讓呼叫端自訂查詢的技術，必須限制查詢深度、可展開的關聯、可排序 / 篩選的欄位。

---

## 10. 檔案上傳與下載

**SEC-FILE-01** 🟠 副檔名採**白名單**，並檢查檔案開頭的**魔術位元組（magic bytes）**；不得只相信 `ContentType` 或副檔名。
**SEC-FILE-02** 🟠 檔案大小上限：Action 標 `[RequestSizeLimit]`，程式內再檢查 `file.Length`。
**SEC-FILE-03** 🔴 不得用使用者提供的檔名當作儲存檔名。儲存時用 `Guid` 命名，原始檔名只存在資料庫，下載時再透過 `Content-Disposition` 回傳。
**SEC-FILE-04** 🟠 上傳檔存放在 **`wwwroot` 之外**（或物件儲存），由 Controller 驗證權限後再串流回傳；上傳目錄不得有執行權限。
**SEC-FILE-05** 🔴 **路徑穿越防護**：任何由輸入組成的路徑，都要正規化後確認仍在允許的根目錄內。

```csharp
// ✅ SEC-FILE-05
var root = Path.GetFullPath(_options.UploadRoot);
var fullPath = Path.GetFullPath(Path.Combine(root, relativePath));
var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
if (!fullPath.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, comparison))
    return BadRequest("檔案路徑不合法");
```

```csharp
// ✅ SEC-FILE-01：檢查魔術位元組（以 PNG / JPEG / PDF 為例）
private static readonly Dictionary<string, byte[][]> Signatures = new()
{
    [".png"] = [[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]],
    [".jpg"] = [[0xFF, 0xD8, 0xFF]],
    [".pdf"] = [[0x25, 0x50, 0x44, 0x46]],
};

private static async Task<bool> IsValidSignatureAsync(IFormFile file, string ext, CancellationToken ct)
{
    if (!Signatures.TryGetValue(ext, out var sigs)) return false;
    var header = new byte[sigs.Max(s => s.Length)];
    await using var stream = file.OpenReadStream();
    var read = await stream.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, ct);
    return sigs.Any(s => read >= s.Length && header.AsSpan(0, s.Length).SequenceEqual(s));
}
```

**SEC-FILE-06** 🟠 解壓縮檔案時限制解壓後總大小與檔案數（防 Zip Bomb），並對壓縮檔內每個路徑套用 SEC-FILE-05（防 Zip Slip）。
**SEC-FILE-07** 🟠 會被瀏覽器渲染的上傳內容（HTML、SVG、CSS）必須清理後才能使用；下載時加上 `X-Content-Type-Options: nosniff`，並以 `Content-Disposition: attachment` 回傳。
**SEC-FILE-08** 🟡 對外開放上傳的系統，上傳檔先經防毒掃描（例如 ClamAV）才可供他人下載。
**SEC-FILE-09** 🟠 檔案下載同樣要做 SEC-AZ-03 的擁有權檢查，不得只靠「檔名猜不到」。

---

## 11. 機密與設定管理

**SEC-SEC-01** 🔴 密碼、API Key、Client Secret、連線字串密碼、簽章金鑰、憑證私鑰，**不得**出現在：程式碼、版控內的 `appsettings*.json`、`.cshtml`、`.js`、文件、測試程式、commit 訊息、Issue / Ticket、截圖。
**SEC-SEC-02** 🟠 各環境的機密存放方式：

| 環境 | 存放方式 |
|------|---------|
| 本機開發 | `dotnet user-secrets`（存在使用者目錄，不在專案資料夾內） |
| Docker | Docker secrets，或不進版控的 `.env` |
| IIS | 應用程式集區環境變數（`ConnectionStrings__Default` 這種格式） |
| 雲端 | Azure Key Vault / AWS Secrets Manager / GCP Secret Manager |

**SEC-SEC-03** 🟠 版控內的 `appsettings.json` 只保留結構與空值；另外提供 `.env.example` 或 `appsettings.Example.json`，說明需要哪些設定鍵。
**SEC-SEC-04** 🔴 不得把機密存成專案資料夾內的純文字檔（例如 `api key.txt`），也不得放進壓縮檔一起傳遞。
**SEC-SEC-05** 🟠 機密只要曾經進入版控、壓縮檔、聊天紀錄、Email 或 AI 對話，**一律視同外洩並輪替**；只刪檔案或改寫 git 歷史不算處理完成。
**SEC-SEC-06** 🟠 正式環境啟動時檢查必要機密不得為空值或開發預設值，不符合時**拒絕啟動**：

```csharp
builder.Services.AddOptions<JwtOptions>()
    .Bind(builder.Configuration.GetSection("Jwt"))
    .Validate(o => !string.IsNullOrWhiteSpace(o.SigningKey) && o.SigningKey.Length >= 32, "Jwt:SigningKey 未設定或長度不足")
    .ValidateOnStart();
```

**SEC-SEC-07** 🟠 DataProtection 金鑰必須持久化（檔案系統、資料庫、Redis 或 Key Vault），並限制存取權限；多台伺服器或多站台共用 Cookie 時，要使用相同的金鑰儲存位置與 `SetApplicationName`。
**SEC-SEC-08** 🟠 機密要有輪替計畫：記錄每把金鑰的用途、負責人、建立日期、到期日。
**SEC-SEC-09** 🔴 使用 AI 程式助手時，不得要求它讀取並**完整輸出**含機密的設定檔；需要檢查時，只確認特定設定鍵是否存在。

---

## 12. HTTP 傳輸、Cookie、安全標頭、CORS

### 12.1 HTTPS

**SEC-HTTP-01** 🟠 非開發環境必須啟用 `UseHsts()` 與 `UseHttpsRedirection()`，不得註解掉。
**SEC-HTTP-02** 🟠 只允許 TLS 1.2 以上；憑證到期前要有自動更新或提醒機制。
**SEC-HTTP-03** 🟡 HSTS `preload` 一旦提交就很難撤回，確定所有子網域都支援 HTTPS 後才加入。

### 12.2 反向代理

**SEC-HTTP-10** 🟠 位於反向代理（Nginx、Caddy、IIS ARR、雲端負載平衡器）後方時，必須設定 `ForwardedHeaders`，並用 `KnownProxies`（或已知網段）限定可信代理；否則攻擊者可以偽造 `X-Forwarded-For` 繞過 IP 限制與速率限制。

### 12.3 Cookie

**SEC-HTTP-20** 🟠 所有 Cookie 預設 `HttpOnly = true`、`SecurePolicy = Always`。
**SEC-HTTP-21** 🟠 `SameSite`：驗證 Cookie 用 `Lax`（OIDC 登入回呼需要）；完全不需跨站的系統可用 `Strict`；只有確實需要跨站時才用 `None`（必須同時 `Secure`）。
**SEC-HTTP-22** 🟡 Cookie 名稱使用 `__Host-` 前綴（要求 `Secure`、`Path=/`、不可設 `Domain`），防止子網域覆寫。
**SEC-HTTP-23** 🔴 不得在 Cookie 中以明文存放身分、權限或個資。

### 12.4 安全標頭

**SEC-HTTP-30** 🟠 由統一的中介軟體輸出安全標頭：

```csharp
public sealed class SecurityHeadersMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext context)
    {
        var h = context.Response.Headers;
        h["X-Content-Type-Options"] = "nosniff";
        h["X-Frame-Options"] = "DENY";
        h["Referrer-Policy"] = "strict-origin-when-cross-origin";
        h["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=(), usb=()";
        h["Content-Security-Policy"] =
            "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; " +
            "font-src 'self'; connect-src 'self'; object-src 'none'; base-uri 'self'; " +
            "form-action 'self'; frame-ancestors 'none'";
        return next(context);
    }
}
```

| 標頭 | 作用 |
|------|------|
| `Strict-Transport-Security` | 由 `UseHsts()` 輸出，強制 HTTPS |
| `X-Content-Type-Options: nosniff` | 防止瀏覽器猜測檔案類型而執行腳本 |
| `X-Frame-Options` / CSP `frame-ancestors` | 防點擊劫持；需要被同站 iframe 嵌入時改 `SAMEORIGIN` / `'self'` |
| `Referrer-Policy` | 避免 URL 中的資訊外洩到其他網站 |
| `Permissions-Policy` | 關閉不使用的瀏覽器功能 |
| `Content-Security-Policy` | XSS 的最後防線 |

**SEC-HTTP-31** 🟠 CSP 的 `script-src` 不得包含 `'unsafe-inline'` 或 `'unsafe-eval'`。真的需要 inline script 時使用 nonce。`style-src` 必要時可以暫時放寬為 `'unsafe-inline'`。
**SEC-HTTP-32** 🟡 導入 CSP 時先用 `Content-Security-Policy-Report-Only` 觀察一段時間，確認沒有誤擋再正式啟用。部分前端套件的「all-in-one」版本會自行注入 `<style>`，需改用 CSS 與 JS 分開的版本。
**SEC-HTTP-33** 🟡 不需要再輸出 `X-XSS-Protection`（已被主流瀏覽器移除，CSP 才是正解）。

### 12.5 CORS

**SEC-HTTP-40** 🔴 不得同時使用 `AllowAnyOrigin()` 與 `AllowCredentials()`（框架會擋，但也不得用 `SetIsOriginAllowed(_ => true)` 繞過）。
**SEC-HTTP-41** 🟠 正式環境的允許來源必須明確列舉；設定為空時預設**拒絕**，不得退回允許任意來源。
**SEC-HTTP-42** 🟠 只有真的需要跨來源呼叫的 API 才啟用 CORS；同網域的 MVC 網站不需要。

### 12.6 資訊洩漏

**SEC-HTTP-50** 🟠 移除會洩漏伺服器版本的標頭：`Server`（Kestrel `AddServerHeader = false`）、`X-Powered-By`（IIS 在 `web.config` 移除）。
**SEC-HTTP-51** 🟠 正式環境關閉目錄瀏覽（`UseDirectoryBrowser` 不得使用）。
**SEC-HTTP-52** 🟠 健康檢查端點（`/health`）對外只回傳狀態，不回傳版本號、連線字串、相依服務的詳細資訊。

---

## 13. 對外呼叫、服務間通訊與 SSRF

**SEC-S2S-01** 🔴 正式環境不得使用 `HttpClientHandler.DangerousAcceptAnyServerCertificateValidator`，也不得讓 `ServerCertificateCustomValidationCallback` 永遠回傳 `true`。內部自簽憑證的正確做法：把內部 CA 匯入主機的信任存放區，或只信任特定的憑證指紋。

```csharp
// ✅ 只有開發環境允許略過憑證驗證（SEC-ENV-04）
builder.Services.AddHttpClient("InternalApi")
    .ConfigurePrimaryHttpMessageHandler(sp =>
    {
        var handler = new HttpClientHandler();
        if (sp.GetRequiredService<IHostEnvironment>().IsDevelopment())
            handler.ServerCertificateCustomValidationCallback =
                HttpClientHandler.DangerousAcceptAnyServerCertificateValidator;
        return handler;
    });
```

**SEC-S2S-02** 🟠 HttpClient 一律透過 `IHttpClientFactory` 建立，不得每次 `new HttpClient()`；每個 Client 都要設定 `Timeout`。
**SEC-S2S-03** 🟠 API Key 比對使用 `CryptographicOperations.FixedTimeEquals`（防計時攻擊）。API Key 放在 Header 傳遞，**不得放在 URL**（會被寫進各層日誌與瀏覽紀錄）。
**SEC-S2S-04** 🟠 服務間呼叫優先使用 OAuth 2.0 Client Credentials（有範圍、會過期）；使用 API Key 時，每個呼叫端一把獨立金鑰，並且可以個別撤銷與輪替。
**SEC-S2S-05** 🔴 **SSRF**：不得直接以使用者提供的 URL 發出伺服器端請求。必要時（例如抓取外部圖片、Webhook 回呼）需同時做到：
  - 網域白名單，只允許 `https`
  - DNS 解析後檢查 IP，拒絕內網、迴路、鏈路本地與雲端中繼資料位址：`127.0.0.0/8`、`10.0.0.0/8`、`172.16.0.0/12`、`192.168.0.0/16`、`169.254.0.0/16`、`100.64.0.0/10`、`0.0.0.0/8`、`::1`、`fc00::/7`、`fe80::/10`
  - 以檢查過的 IP 連線（防 DNS Rebinding），並停用自動重新導向（`AllowAutoRedirect = false`）
**SEC-S2S-06** 🟠 搜尋引擎與 NoSQL（Elasticsearch、MongoDB、Redis）同樣有注入風險：不得把使用者輸入拼成查詢 JSON、`query_string` 語法或指令字串，要使用官方 Client 的強型別 API，使用者輸入只當作「值」。
**SEC-S2S-07** 🟠 快取、訊息佇列、搜尋引擎等內部服務要開啟驗證，不得對公網開放埠號。
**SEC-S2S-08** 🟠 接收外部 Webhook 時要驗證簽章（HMAC），並檢查時間戳記，防止重放攻擊。

---

## 14. 錯誤處理、日誌與稽核

**SEC-LOG-01** 🔴 正式環境不得把例外堆疊、SQL、內部路徑、伺服器名稱、連線字串回傳給前端；`UseDeveloperExceptionPage` 只限開發環境。
**SEC-LOG-02** 🟠 未捕捉的例外由 `UseExceptionHandler` / `IExceptionHandler` 統一處理，回傳通用訊息加上 `traceId`，方便對照伺服器日誌。
**SEC-LOG-03** 🔴 日誌不得記錄：密碼、Token、API Key、Cookie、`Authorization` Header、完整身分證字號、完整卡號、連線字串。
**SEC-LOG-04** 🟠 使用結構化日誌（`_logger.LogInformation("使用者 {UserId} 取消訂單 {OrderId}", userId, orderId)`），不要用字串串接寫入使用者輸入（防止日誌注入、偽造換行）。
**SEC-LOG-05** 🟠 **稽核紀錄**：登入成功 / 失敗、帳號鎖定、權限變更、角色指派、個資查詢與匯出、批次刪除、系統設定變更，都要記錄「誰、何時、從哪個 IP、對哪筆資料、做了什麼、結果如何」。
**SEC-LOG-06** 🟠 稽核紀錄與一般日誌分開存放；一般管理員不得修改或刪除稽核紀錄；保存期限依法規與業務需求訂定。
**SEC-LOG-07** 🟡 對異常行為設定告警：短時間大量登入失敗、大量 403、單一帳號大量匯出、非上班時間的管理操作。

---

## 15. 相依套件與供應鏈

**SEC-DEP-01** 🟠 合併與部署前執行漏洞檢查，**High / Critical 不得上線**：

```bash
dotnet list package --vulnerable --include-transitive
```

```bash
npm audit --omit=dev
```

**SEC-DEP-02** 🟠 新增套件前確認：維護狀態（最近更新時間）、下載量、授權條款、是否為官方套件。注意名稱相近的仿冒套件（typosquatting）。
**SEC-DEP-03** 🟠 鎖定版本：NuGet 使用 Central Package Management（`Directory.Packages.props`）或明確版本號；npm 要提交 `package-lock.json`，CI 使用 `npm ci`。
**SEC-DEP-04** 🟠 前端函式庫從 CDN 載入時，必須加上 `integrity`（SRI）與 `crossorigin="anonymous"`；能放在本地 `wwwroot/lib` 就放本地。
**SEC-DEP-05** 🟠 啟用自動化相依套件更新（Dependabot、Renovate），每月至少處理一次。
**SEC-DEP-06** 🔴 不得下載並執行來源不明的腳本、安裝程式，或壓縮檔內的執行檔與建置腳本。
**SEC-DEP-07** 🟡 跟上 .NET 支援週期，不使用已停止支援（EOL）的 .NET 版本上線。

---

## 16. 部署與營運

**SEC-OPS-01** 🟠 應用程式以**非管理員身分**執行：IIS 使用獨立的應用程式集區身分（`ApplicationPoolIdentity`）；Docker 容器以非 root 使用者執行（.NET 8 起官方映像檔可用 `USER app`）。
**SEC-OPS-02** 🟠 檔案系統權限最小化：應用程式目錄唯讀，只有上傳、日誌、DataProtection 金鑰目錄可寫入。
**SEC-OPS-03** 🟠 正式環境以 `Release` 組態發佈，`ASPNETCORE_ENVIRONMENT=Production`，不得帶著 `Development` 上線。
**SEC-OPS-04** 🔴 不得把開發用檔案（`appsettings.Development.json`、測試資料、`.git` 目錄、原始碼、`.env`）部署到正式環境的網站目錄。
**SEC-OPS-05** 🟠 Docker 映像檔使用官方精簡基底映像（`mcr.microsoft.com/dotnet/aspnet`，可考慮 `-chiseled`），採多階段建置；映像檔內不得含機密。
**SEC-OPS-06** 🟠 管理介面（資料庫管理工具、Hangfire / 排程儀表板、監控面板）不得對公網開放，或必須經 VPN / IP 白名單 + 驗證。
**SEC-OPS-07** 🟠 備份檔加密、與正式環境隔離存放，並定期實際還原測試。
**SEC-OPS-08** 🟡 準備資安事件應變流程：聯絡窗口、金鑰緊急輪替步驟、強制所有使用者登出的方法、對外通報流程。

---

## 17. AI / LLM 整合（選用）

> 系統有整合 LLM（聊天、語意搜尋、RAG、AI Agent）時適用。

**SEC-AI-01** 🔴 LLM API Key 視同最高等級機密，適用第 11 節的所有規則；**不得從瀏覽器直接呼叫 LLM API**，一律經由後端代理。
**SEC-AI-02** 🟠 **提示注入（Prompt Injection）防護**：使用者輸入與 RAG 取回的文件內容一律視為「資料」，與 System Prompt 明確分隔；不能假設模型一定會遵守系統指令。
**SEC-AI-03** 🔴 Tool / Function Calling 的權限**不得超過目前登入使用者本身的權限**。工具函式內部必須重新做授權與擁有權檢查（SEC-AZ-03），不能因為「是 AI 呼叫的」就略過。
**SEC-AI-04** 🔴 不得提供 LLM 可以執行任意 SQL、任意 Shell 指令、任意 URL 抓取的工具。工具要設計成範圍窄、參數經過驗證的業務操作（例如 `SearchOrders(keyword, page)`）。
**SEC-AI-05** 🟠 會造成寫入、刪除、寄信、付款的工具，執行前需使用者明確確認（Human-in-the-loop）。
**SEC-AI-06** 🟠 LLM 輸出顯示在頁面前要編碼（第 7 節）；以 Markdown 渲染時，渲染後的 HTML 需經過清理，並封鎖 `javascript:` 連結與外部圖片（防止透過圖片網址把資料帶出去）。
**SEC-AI-07** 🟠 送到外部 LLM 的內容不得包含不必要的個資；處理個資前確認供應商的資料保存與訓練使用政策。
**SEC-AI-08** 🟠 RAG 檢索要套用使用者的資料權限：使用者只能檢索到他本來就有權看的文件。
**SEC-AI-09** 🟠 AI 端點要有速率限制、單次與每日 Token 上限，避免被濫用而產生高額費用。

---

## 18. 安全測試與驗證管線

### 18.1 必備測試

**SEC-TEST-01** 🟠 授權測試：每個帶 ID 的端點至少一個測試，驗證「A 使用者存取 B 使用者的資料會得到 403 / 404」。
**SEC-TEST-02** 🟠 匿名存取測試：用 `WebApplicationFactory` 列舉所有端點，確認除了明確標示 `[AllowAnonymous]` 的端點之外，未登入一律回 401 或導向登入頁。
**SEC-TEST-03** 🟠 輸入驗證測試：超長字串、負數、特殊字元（`' " < > ; --`）、空值都要被正確拒絕或安全處理。
**SEC-TEST-04** 🟡 上線前以 OWASP ZAP 等工具對 Staging 環境做一次動態掃描（DAST）。

```csharp
// SEC-TEST-01 範例（xUnit + WebApplicationFactory）
[Fact]
public async Task GetOrder_其他使用者的訂單_回傳404()
{
    var client = _factory.CreateClientAs(userId: "user-a");
    var response = await client.GetAsync($"/api/orders/{OrderOwnedByUserB}");
    Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
}
```

### 18.2 CI 管線建議

| 階段 | 工具 | 失敗時 |
|------|------|--------|
| 機密掃描 | gitleaks / GitHub Secret Scanning（pre-commit 與 CI 都要跑） | 阻擋 |
| 靜態分析（SAST） | .NET Analyzers（2.1 設定）、CodeQL、SonarQube / SonarCloud | 高風險阻擋 |
| 相依套件 | NuGet Audit、`dotnet list package --vulnerable`、`npm audit`、Dependabot | High / Critical 阻擋 |
| 測試 | `dotnet test`（含 18.1 的授權測試） | 阻擋 |
| 動態掃描（DAST） | OWASP ZAP baseline（對 Staging） | 上線前人工判讀 |
| 映像檔掃描 | Trivy / Docker Scout（使用 Docker 時） | High / Critical 阻擋 |

---

## 19. 例外申請流程

確實無法遵守 🟠 MUST 規則時才走此流程；🔴 MUST NOT 原則上不受理例外。

1. 在程式碼該行加註：`// SEC-XXX-NN 例外：<原因>，見 EX-YYYY-NNN`
2. 在下表登記，寫明**補償控制**（用什麼其他方式降低風險）與**到期日**
3. 由專案負責人於 Code Review 時核可；到期前重新評估

| 編號 | 規則 | 位置 | 原因 | 補償控制 | 核可人 | 到期日 |
|------|------|------|------|---------|-------|-------|
| EX-YYYY-001 | （範例）SEC-OUT-02 | `Views/Article/Detail.cshtml` | 文章內容需保留排版 HTML | 寫入前經 HtmlSanitizer 白名單清理；只有編輯角色可發文 | — | — |
| EX-2026-001 | 第 2.1 節 CA3003 分析規則（只關閉被標示的 2 行） | `Services/Files/FileStorage.cs` 的 `SaveAsync`（刪除沒傳完的檔案）、`FindExisting` | 使用者只能提供附件編號和允許清單內的副檔名；路徑已由 `ResolveInside` 依 SEC-FILE-05 確認在根目錄內，分析器無法辨識自訂的檢查函式 | 這個類別讀寫檔案的路徑都先經過 `ResolveInside`。新檔案的檔名由系統產生 GUID；舊附件沿用舊系統的檔名，依靠 `ResolveInside` 防護。有路徑穿越的單元測試 | 專案負責人 2026-12-13 核可 | 2027-12-13 |
| EX-2026-002 | 第 2.1 節 CA2100 分析規則（只關閉被標示的 2 行） | `CompileForum.Migrator/SqlReading.cs` 的 `ScalarAsync`、`ReadAsync` | 搬移工具的查詢都是程式內的固定文字，分析器無法跨方法確認 | 會變動的值用參數傳入；工具只由管理員在主機上執行，不對外開放 | 專案負責人 2026-12-13 核可 | 搬移完成後移除工具 |
| EX-2026-003 | 第 3.2 節建議設定：密碼至少 12 個字 | `Infrastructure/PasswordRules.cs` | 專案負責人決定新密碼至少 8 個字，要有中文或英文，而且要有符號，方便年長的成員使用。從舊系統搬移的密碼不符合時仍可登入，只在每次登入後提醒修改 | 設定新密碼時由主機檢查；連續錯 3 次鎖定 30 分鐘；登入速率限制（SEC-AUTH-03）；登入失敗訊息不透露帳號是否存在 | 專案負責人 2026-12-13 指示，2027-01-02 更新 | 正式上線前決定舊密碼是否強制修改 |
| EX-2026-004 | SEC-ENV-03（開發環境不放正式個資）、SEC-DB-41（個資預設遮罩） | `CompileForum.Migrator/DataMasker.cs`；成員調整頁的同名清單 | 專案負責人要求開發資料庫保留真實姓名與會員編號，網站也直接顯示會員編號，方便確認資料 | 登入帳號、Email、電話仍換成假資料，開發環境不寄信；開發資料庫只放在開發電腦，不可外流；成員頁只有管理員與組長能看，查看成員資料會留下稽核紀錄；Email 在清單中仍遮罩 | 專案負責人 2026-12-13 指示 | 正式上線後刪除開發資料庫中的真實資料 |
| EX-2026-005 | SEC-DB-30、第 6.5 節（正式環境不得信任任意憑證，`TrustServerCertificate=True` 只允許在開發環境） | 正式主機的環境變數 `ConnectionStrings__Default`；部署時在同一台主機執行的 `CompileForum.Migrator` 與 `sqlcmd -C` | SQL Server 預設使用自簽憑證，網站無法驗證；資料庫與網站在同一台主機 | **只限資料庫與網站在同一台主機**，連線不經過網路；仍設定 `Encrypt=True`；防火牆不開放 SQL Server 的連接埠；網站以 Windows 驗證連線（不需要資料庫密碼），只能讀寫資料（見 EX-2026-006） | 專案負責人 2026-12-17 核可 | 2027-12-17；資料庫移到另一台主機時立即失效，須改用正式憑證並設為 `False` |
| EX-2026-006 | 第 1 節最小權限原則、SEC-DB-20（應用程式使用專用的資料庫帳號） | IIS 應用程式集區 `CompileForum` 的識別；`deploy/02-accounts.sql`；`C:\CompileForumData` 的資料夾權限 | 專案負責人要求和公司其他系統一致，網站使用 `NT AUTHORITY\NETWORK SERVICE` 身分執行並連線資料庫。這是主機上多個服務共用的身分，其他用它執行的系統也能讀寫這個資料庫與附件資料夾 | 在資料庫中只給 `db_datareader`、`db_datawriter`，不能改資料表結構、不能修改或刪除稽核紀錄、不能刪除組別；腳本會檢查 NETWORK SERVICE 不是 `sysadmin` 或 `db_owner`，否則停止；Windows 驗證不需要資料庫密碼，不會因設定外洩而被盜用；資料夾只給系統管理員、SYSTEM 和 NETWORK SERVICE；防火牆不開放 SQL Server 的連接埠 | 專案負責人 2026-12-19 指示 | 每年檢查一次：主機上還有哪些服務使用 NETWORK SERVICE、NETWORK SERVICE 有哪些資料庫權限；不再需要和其他系統一致時，改用專用的應用程式集區身分 `IIS AppPool\CompileForum` |
| EX-2026-007 | SEC-SEC-05（進入過壓縮檔、備份的機密一律視同外洩並輪替） | `CompileForum.Migrator/LegacyMigration.cs` 的 `CopyUsersAsync`（只限 `--production`） | 專案負責人要求成員能用舊帳號、舊密碼登入，不強制改密碼。舊系統的密碼是明碼，存在舊資料庫、`20261212.bak`、`BK.7z` 和複製到正式主機與隨身碟的備份中，舊資料庫也有疑似被 SQL 攻擊工具操作過的痕跡 | 搬移時用 Identity 的 `PasswordHasher` 加密後存入（SEC-AUTH-02），新資料庫沒有明碼；`--mask` 不搬密碼；連續錯 3 次鎖定 30 分鐘與登入速率限制（SEC-AUTH-03）；成員可以在「個人資料」自行修改密碼；搬移完成後刪除 `CompileLegacy_Source`，並刪除正式主機與隨身碟上的 `.bak` | 專案負責人 2026-12-19 指示 | 正式上線前與主管討論是否改成第一次登入要改密碼；備份檔刪除前風險持續存在 |

---

## 20. 確認閘門

以下變更，不論由開發者或 AI 程式助手執行，**都必須經第二人審查或明確同意後才能合併**：

- 新增或修改 `[AllowAnonymous]`、`FallbackPolicy`、授權 Policy、角色與權限對應
- 修改驗證相關設定：Identity / OIDC / JWT 參數、Cookie 設定、密碼原則、帳號鎖定
- 修改安全標頭、CSP、CORS、ForwardedHeaders 設定
- 新增任何需要例外註記的寫法（`*Raw` SQL、`Html.Raw`、`innerHTML`、略過憑證驗證）
- 新增檔案上傳端點，或變更上傳檔的儲存位置
- 新增對外呼叫使用者提供的 URL 的功能
- 新增 LLM Tool / Function Calling 能力
- 新增、輪替、刪除任何金鑰或連線字串
- 對正式環境資料庫執行任何寫入或結構變更

---

## 21. 檢查清單

### 21.1 提交前自檢（每次 PR）

> 可複製到 PR 範本中。

**輸入與資料庫**
- [ ] 新增的 Action 參數都有 DTO 驗證與長度上限（SEC-IN-01、02）
- [ ] 沒有 SQL 字串串接；`*Raw` 方法沒有搭配 `$""`（SEC-DB-02）
- [ ] 帶 ID 的操作有擁有權檢查，並有對應的授權測試（SEC-AZ-03、SEC-TEST-01）
- [ ] 沒有直接以 Entity 接收輸入或回傳輸出（SEC-AZ-07、SEC-API-01）

**輸出與前端**
- [ ] 沒有新增未登記例外的 `Html.Raw`（SEC-OUT-02）
- [ ] JS 沒有把動態資料放進 `innerHTML` / `.html()` / 對話框的 HTML 參數（SEC-OUT-11、13）
- [ ] 狀態變更操作使用 POST / PUT / DELETE，且有 Antiforgery Token（SEC-CSRF-01~03）

**機密與設定**
- [ ] diff 中沒有任何金鑰、密碼、連線字串密碼（SEC-SEC-01）
- [ ] 開發專用功能都包在 `IsDevelopment()` 內（SEC-ENV-04）
- [ ] 錯誤回應與日誌不含堆疊、SQL、機密（SEC-LOG-01、03）

**其他**
- [ ] 新增的套件沒有已知 High / Critical 漏洞（SEC-DEP-01）
- [ ] 上傳功能有白名單、魔術位元組檢查、大小限制、隨機檔名、`wwwroot` 外儲存（SEC-FILE-01~05）
- [ ] 若涉及 LLM：工具權限不超過使用者本身，輸出已編碼（SEC-AI-03、06）

### 21.2 上線前檢查（每次正式發佈）

**環境與設定**
- [ ] `ASPNETCORE_ENVIRONMENT=Production`，`Release` 組態（SEC-OPS-03）
- [ ] 所有機密來自機密設定，啟動驗證通過（SEC-SEC-02、06）
- [ ] Swagger、開發者例外頁、`EnableSensitiveDataLogging`、Migration 端點皆已關閉（SEC-API-04、SEC-LOG-01、SEC-DB-05、SEC-DB-10）
- [ ] DataProtection 金鑰已持久化（SEC-SEC-07）

**網路與傳輸**
- [ ] HTTPS、HSTS 生效，TLS 1.2 以上（SEC-HTTP-01、02）
- [ ] 安全標頭與 CSP 生效（可用 securityheaders.com 或瀏覽器開發者工具確認）（SEC-HTTP-30）
- [ ] CORS 來源已明確列舉（SEC-HTTP-41）
- [ ] 沒有任何略過憑證驗證的程式碼會在正式環境執行（SEC-S2S-01）
- [ ] 資料庫、快取、管理介面沒有對公網開放（SEC-DB 6.5、SEC-S2S-07、SEC-OPS-06）

**資料庫**
- [ ] 應用程式使用最小權限帳號，不是管理員帳號（SEC-DB-20、21）
- [ ] 資料庫連線使用 TLS 且驗證憑證（SEC-DB-30）
- [ ] 結構變更已先在資料庫套用（SEC-DB-12）

**驗證與授權**
- [ ] 登入端點有速率限制與帳號鎖定（SEC-AUTH-03）
- [ ] Cookie 設定 `HttpOnly`、`Secure`、`SameSite`（SEC-HTTP-20、21）
- [ ] 以兩個不同帳號人工測試過主要功能，確認無法存取彼此資料（SEC-AZ-03）

**營運**
- [ ] 應用程式以非管理員身分執行（SEC-OPS-01）
- [ ] 稽核紀錄有寫入，告警已設定（SEC-LOG-05、07）
- [ ] 備份已設定並完成至少一次還原測試（SEC-OPS-07）
- [ ] 相依套件漏洞掃描通過（SEC-DEP-01）

---

## 附錄 A：資料分級

| 等級 | 範例 | 儲存 | 傳輸 | 顯示 | 日誌 |
|------|------|------|------|------|------|
| **公開** | 公告、商品說明 | 一般 | HTTPS | 不限 | 可記錄 |
| **內部** | 員工姓名、內部文件 | 一般 + 存取控制 | HTTPS | 需登入 | 可記錄 |
| **機密** | Email、電話、地址、生日、訂單 | 存取控制 + 稽核 | HTTPS | 預設遮罩 | 只記錄 ID |
| **高度機密** | 身分證字號、病歷、銀行帳號、密碼雜湊 | 欄位加密 + 存取控制 + 稽核 | HTTPS + DB TLS | 遮罩，查看完整內容需權限並留紀錄 | 不得記錄 |

> 台灣地區系統需另外符合《個人資料保護法》；公部門系統另需參考《資通安全管理法》及其子法的防護基準。

## 附錄 B：工具建議

| 用途 | 工具 |
|------|------|
| HTML 清理（C#） | `HtmlSanitizer`（NuGet） |
| HTML 清理（JS） | DOMPurify |
| 密碼雜湊（非 Identity） | `Konscious.Security.Cryptography.Argon2`、`BCrypt.Net-Next` |
| 輸入驗證 | DataAnnotations、FluentValidation |
| 機密掃描 | gitleaks、GitHub Secret Scanning |
| 靜態分析 | .NET Analyzers、CodeQL、SonarQube / SonarCloud |
| 相依套件漏洞 | NuGet Audit、Dependabot、`npm audit` |
| 動態掃描 | OWASP ZAP |
| 容器掃描 | Trivy、Docker Scout |
| 安全標頭檢查 | securityheaders.com、Mozilla Observatory |

## 附錄 C：參考來源

- OWASP Top 10（2021）
- OWASP Application Security Verification Standard（ASVS）4.0
- OWASP Cheat Sheet Series（SQL Injection、XSS、CSRF、File Upload、SSRF、Logging）
- NIST SP 800-63B（數位身分驗證，密碼原則）
- Microsoft Learn：ASP.NET Core Security、EF Core Raw SQL Queries、Rate Limiting Middleware、Data Protection
- PostgreSQL、MySQL、SQL Server 官方安全設定文件
