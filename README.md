# 編譯組義工網站（論壇版控系統重建）

依《第一期規劃文件》重建的論壇網站：組別討論區、一次多個附件、批次上傳、成員與組別管理，以及舊資料搬移工具。

- ASP.NET Core 10 MVC、EF Core 10、SQL Server 2022
- 資安規範：[SECURITY_BOUNDARY.md](SECURITY_BOUNDARY.md)（例外登記在第 19 節）

| 資料夾 | 內容 |
|---|---|
| `src/CompileForum.Web` | 網站 |
| `src/CompileForum.Migrator` | 舊資料搬移、檔案核對、檔名比對評估 |
| `tests/CompileForum.Tests` | 單元測試與整合測試 |
| `deploy` | 正式環境的資料庫腳本 |

---

## 一、在開發電腦執行

需要 .NET 10 SDK 和 SQL Server Express（`.\SQLEXPRESS`，Windows 驗證）。以下指令都在這個資料夾執行。

1. 還原工具並建立空的資料庫（已經有 `CompileForum_Dev` 時可略過）：

   ```powershell
   dotnet tool restore
   ```
   ```powershell
   dotnet ef database update --project src/CompileForum.Web -- --environment Development
   ```

2. 設定測試帳號的密碼（存在自己的使用者設定檔，不會進入專案）：

   ```powershell
   dotnet user-secrets set "DevSeed:Password" "自己想一個密碼" --project src/CompileForum.Web
   ```

3. 啟動網站，開啟 https://localhost:7202：

   ```powershell
   dotnet run --project src/CompileForum.Web --launch-profile https
   ```

開發環境會自動建立「開發測試組」和五個測試帳號，密碼都是上一步設定的：

| 帳號 | 角色 |
|---|---|
| `dev-admin` | 系統管理員 |
| `dev-overview` | 總覽管理員 |
| `dev-leader` | 組長 |
| `dev-member` | 組員 |
| `dev-outsider` | 沒有加入組別的人 |

更改設定後重新啟動網站，五個測試帳號的密碼會一起更新。
開發環境一律不寄信，就算設定了 `Smtp:Host` 也一樣。信件內容會寫進 `src/CompileForum.Web/App_Data/mail`，頁面上方會標明「測試環境」。要實際測試寄信，請在測試主機以 `Staging` 環境執行，並先確認收件人。

### 執行測試

```powershell
dotnet test
```

整合測試會在本機 SQL Server 建立暫時的資料庫 `CompileForum_Test_*`，結束後自動刪除。

---

## 二、搬移舊資料

### 1. 還原舊備份

備份檔是 SQL Server 2008 R2 格式，SQL Server 2022 可以直接還原。**還原後的資料庫有真實個資和明碼密碼，用完請立刻刪除。**

```powershell
sqlcmd -S .\SQLEXPRESS -E -C -Q "RESTORE DATABASE CompileLegacy_Source FROM DISK = N'D:\project\compile_enlighten\20261212.bak' WITH MOVE 'DB06313_dat' TO N'<資料夾>\CompileLegacy_Source.mdf', MOVE 'DB06313_log' TO N'<資料夾>\CompileLegacy_Source.ldf'"
```

### 2. 搬移

新資料庫必須先建好資料表，而且是空的。

```powershell
dotnet run --project src/CompileForum.Migrator -- migrate "--source=Server=.\SQLEXPRESS;Database=CompileLegacy_Source;Integrated Security=True;Encrypt=True;TrustServerCertificate=True" "--target=Server=.\SQLEXPRESS;Database=CompileForum_Dev;Integrated Security=True;Encrypt=True;TrustServerCertificate=True" --mask
```

- `--mask`：開發測試用。登入帳號、Email、電話換成假資料；**姓名、會員編號、帖子內容和附件檔名是真實的**，所以這個資料庫只能放在開發電腦，不可外流（EX-2026-004）。
- `--production`：正式搬移，保留真實資料。

結束時會列出與規劃 9.1 節相對應的筆數核對；沒有對應到帖子的舊附件，會另外輸出成 CSV。
**`--production` 會搬移舊密碼**：舊系統存的是明碼，搬移時加密後存入，成員可以繼續用舊帳號、舊密碼登入（專案負責人 2026-12-19 決定，SECURITY_BOUNDARY EX-2026-007）。核對報表會比對密碼筆數，並隨機抽 20 位確認舊密碼能通過驗證。`--mask` 不搬密碼。沒有密碼的成員，從「忘記帳號或密碼」或「未報到成員」的通知信設定。

注意：舊系統比對密碼**不分大小寫**（資料庫定序的關係），新網站有分。習慣用不同大小寫輸入的人會登入失敗，請改用「忘記帳號或密碼」。

### 3. 核對實體檔案

```powershell
dotnet run --project src/CompileForum.Migrator -- verify-files "--target=<新資料庫連線字串>" "--upload=<舊網站 upload 資料夾>"
```

列出資料庫有紀錄但資料夾沒有的檔案，以及大小不同的檔案。舊檔案的實體檔名是「編號_原始檔名」（例如 `316039_T0459_001_佛說文殊悔過經.docx`），複製 upload 資料夾時**不可以改檔名**。舊檔案留在原資料夾，不改名；只有刪除帖子時會移到 `WaitToDelete`，還原時移回。

連線字串含密碼時，改用環境變數 `COMPILE_MIGRATOR_SOURCE`、`COMPILE_MIGRATOR_TARGET`。

---

## 三、正式環境部署

建議環境：獨立的 Windows Server 2022、IIS、SQL Server 2022 Express，**不要裝在目前的舊主機上**。

1. **資料庫**：建立資料庫 `CompileForum`，用管理員的 Windows 帳號依序執行：

   ```powershell
   sqlcmd -S .\SQLEXPRESS -E -C -I -b -f 65001 -d CompileForum -i deploy\01-schema.sql
   ```
   ```powershell
   sqlcmd -S .\SQLEXPRESS -E -C -b -f 65001 -v DatabaseName=CompileForum -i deploy\02-accounts.sql
   ```

   網站用 Windows 驗證連線，不需要資料庫密碼：IIS 應用程式集區的識別設為 **NetworkService**，`02-accounts.sql` 讓 `NT AUTHORITY\NETWORK SERVICE` 只能讀寫這個資料庫（為了和公司其他系統一致，見 SECURITY_BOUNDARY EX-2026-006）。網站啟動時不會自動變更資料表結構。

2. **資料夾**：準備下列資料夾，都不可以放在網站目錄內。

   | 設定 | 網站帳號的權限 |
   |---|---|
   | `FileStorage__LegacyUploadPath`（舊 upload） | 讀寫。網站帳號是 `NETWORK SERVICE` |
   | `FileStorage__StoragePath`（新檔案） | 讀寫 |
   | 上面兩個資料夾**同一層**的 `WaitToDelete`（已刪除帖子的附件） | 讀寫。請先建立好；沒有時網站會自動建立，但需要上一層資料夾的寫入權限 |
   | `DataProtection__KeysPath`（登入金鑰） | 讀寫，其他人不可讀 |

3. **網站**：安裝 ASP.NET Core 10 Hosting Bundle，發佈後放進 IIS，並綁定 HTTPS 憑證。

   ```powershell
   dotnet publish src/CompileForum.Web -c Release -o publish
   ```

4. **設定**：在 IIS 應用程式集區設定環境變數，項目見 `src/CompileForum.Web/appsettings.Example.json`。連線字串為 `Server=<主機>;Database=CompileForum;Integrated Security=True;Encrypt=True;TrustServerCertificate=True`。密碼不要寫進任何檔案。`AllowedHosts` 沒有設定網域時，網站會拒絕啟動。

5. **備份**：每天備份資料庫、`StoragePath`、`LegacyUploadPath`、`WaitToDelete` 和 `KeysPath`，並複製到另一台電腦。每季至少試還原一次。

### 正式切換

1. 先用一份舊備份完整試搬，核對筆數與檔案，請幾個組試用。
2. 約定時間停用舊網站的發帖，**同時**做最後一次資料庫備份和複製 upload 資料夾（兩者時間不同會缺檔案），用 `--production` 重新搬移到空的資料庫。
3. 核對 `migrate` 和 `verify-files` 的報表都正確後，才開放新網站，寄出設定密碼的通知信。
4. 舊網站與舊資料庫改成唯讀，至少保留三個月。

---

## 四、與規劃文件不同的地方

| 規劃 | 實作 | 原因 |
|---|---|---|
| 7.2 新檔案用原始檔名存放 | 用隨機檔名存放，每個月份資料夾有「檔案索引.csv」對照原始檔名；下載時仍是完整的原始檔名 | SECURITY_BOUNDARY SEC-FILE-03 禁止用使用者提供的檔名存檔 |
| 批次上傳依經號、卷號比對 | 經號是其他藏經（如 C1001）時，另外用經名和卷號比對 | 舊檔名中常見，正確率由約 86% 提高到 96% |
| 提供批次上傳 | 暫時關閉（`Site:BatchUploadEnabled` 設為 `false`）：不顯示入口，網址回應 404 | 使用者 2026-12-26 與主管討論後決定，等成員受過訓練再改成 `true` 開啟 |
| 單一檔案 50 MB、一次最多 50 個檔案 | 單一檔案 15 MB、一次最多 10 個檔案、合計最多 50 MB（發帖、回覆和批次上傳都是） | 使用者 2026-12-19 要求，避免占用主機流量；合計上限是 2026-12-27 與主管討論後增加。2020 年以後最大的附件約 10.7 MB，每帖最多 4 個 |
| 刪除帖子只是不顯示 | 附件移到 `WaitToDelete`，系統管理員和總覽管理員可以在「已刪除項目」還原，或按「刪除」連同檔案永久移除。不會自動刪除 | 使用者 2026-12-16 要求；2026-12-27 與主管討論後，由滿 6 個月自動刪除改成手動，減少主機負擔 |
| 組別刪除 | 改為封存，可以取消 | 避免主題與檔案一起消失 |
| — | 增加「稽核紀錄」資料表，見第五節 | SECURITY_BOUNDARY 的稽核要求 |
| — | 停權、復權、變更角色只有系統管理員可以做 | 規劃第 6 節沒有明確列出，採較嚴格的作法 |
| — | 2 小時沒有操作就自動登出（`Site:IdleLogoutMinutes`），登出前 5 分鐘先提醒 | 使用者 2027-01-02 決定 |
| — | 新密碼至少 8 個字，要有中文或英文，而且要有符號。舊密碼不符合時，每次登入後提醒修改，不強制 | 使用者 2027-01-02 決定（EX-2026-003） |
| — | 密碼連續錯 3 次，暫停登入 30 分鐘 | 使用者 2027-01-02 決定 |
| — | 舊帖子中的 HTML 標籤以文字顯示 | 舊網站直接輸出 HTML，有資安風險 |

## 五、稽核紀錄

存放在 `AuditLogs` 資料表，每筆記錄操作者、時間、IP、動作、對象編號與結果。網站的資料庫帳號只能新增和查詢，不能修改或刪除。

| 類別 | 動作代碼 |
|---|---|
| 登入與密碼 | `login.succeeded`、`login.failed`、`login.locked_out`、`logout`、`password.reset_requested`、`password.changed` |
| 個資查詢 | `member.list_viewed`（看清單）、`member.searched`（搜尋）、`member.viewed`（看詳細資料或開啟編輯頁）、`email_list.exported` |
| 成員與權限 | `profile.updated`、`member.created`、`member.updated`、`member.deleted`、`member.suspended`、`member.resumed`、`member.role_changed`、`member.notice_sent`、`group.*` |
| 主題與帖子 | `topic.pinned`、`topic.deleted`、`topic.restored`、`topic.purged`、`post.deleted`、`post.restored`、`post.purged` |
| 附件 | `file.downloaded`、`file.zip_downloaded`、`file.missing` |
| 被拒絕的存取 | `access.denied` |

- `access.denied` 包含「沒有權限」和「資料不存在」，網站對兩者都回應 404。偶爾出現可能只是舊書籤；同一個人短時間內大量出現才需要注意。
- `logout` 的說明是「閒置自動登出」時，代表太久沒有操作，不是本人按下登出。直接關閉網頁的人不會留下登出紀錄。
- 搜尋的文字可能是姓名，因此不寫進紀錄，只記錄組別和符合的人數。
- 續傳大檔案時，瀏覽器可能分段下載，同一次下載會有多筆 `file.downloaded`。
- 一般瀏覽和搜尋主題不記錄。發帖、回覆與上傳的作者和時間存在帖子與附件資料中。

查詢最近 100 筆：

```sql
SELECT TOP 100 a.OccurredAt, u.DisplayName, a.IpAddress, a.Action, a.TargetType, a.TargetId, a.Succeeded, a.Detail
FROM AuditLogs a LEFT JOIN Users u ON u.Id = a.ActorId
ORDER BY a.Id DESC;
```
