/*
  讓網站連線資料庫。請在 01-schema.sql 執行完之後，用系統管理員的 Windows 帳號執行：

    sqlcmd -S .\SQLEXPRESS -E -C -b -f 65001 -v DatabaseName=CompileForum -i deploy\02-accounts.sql

  網站的 IIS 應用程式集區使用 NetworkService 身分，以 Windows 驗證連線，不需要資料庫密碼。
  這是為了和公司其他系統一致，NETWORK SERVICE 是主機上多個服務共用的身分，見 SECURITY_BOUNDARY.md 的 EX-2026-006。

  網站只能讀寫資料，不能改資料表結構。資料表結構的變更（01-schema.sql、日後的改版）與資料搬移，
  請用管理員自己的 Windows 帳號執行，不要把管理員帳號設定在網站裡。

  NETWORK SERVICE 不可以是 sysadmin，也不可以是這個資料庫的 db_owner，否則下面的限制全部無效，腳本會停止。
  既有的登入帳號只加上這個資料庫的使用者，不會修改它的預設資料庫或其他設定。
*/
:on error exit
set quoted_identifier on;

if exists (
    select 1
    from sys.server_role_members m
    join sys.server_principals r on r.principal_id = m.role_principal_id
    join sys.server_principals p on p.principal_id = m.member_principal_id
    where r.name = N'sysadmin' and p.name = N'NT AUTHORITY\NETWORK SERVICE')
begin
    raiserror(N'NT AUTHORITY\NETWORK SERVICE 是 sysadmin，網站會取得整台 SQL Server 的權限。請先移除它的 sysadmin 角色，再執行這個腳本。', 16, 1);
end
go

if not exists (select 1 from sys.server_principals where name = N'NT AUTHORITY\NETWORK SERVICE')
    create login [NT AUTHORITY\NETWORK SERVICE] from windows;
go

use [$(DatabaseName)];
go

if not exists (select 1 from sys.database_principals where name = N'NT AUTHORITY\NETWORK SERVICE')
    create user [NT AUTHORITY\NETWORK SERVICE] for login [NT AUTHORITY\NETWORK SERVICE];

if is_rolemember(N'db_owner', N'NT AUTHORITY\NETWORK SERVICE') = 1
begin
    raiserror(N'NT AUTHORITY\NETWORK SERVICE 是這個資料庫的 db_owner，請先移除，再執行這個腳本。', 16, 1);
end
go

alter role db_datareader add member [NT AUTHORITY\NETWORK SERVICE];
alter role db_datawriter add member [NT AUTHORITY\NETWORK SERVICE];

-- 稽核紀錄只能新增與查看，網站本身不能修改或刪除
deny update, delete on dbo.AuditLogs to [NT AUTHORITY\NETWORK SERVICE];

-- 組別只會封存，不會真的刪掉。主題、帖子、附件可以由管理員在「已刪除項目」永久刪除，所以需要刪除權限
-- （Users 只會刪除還沒報到的邀請）
deny delete on dbo.Groups to [NT AUTHORITY\NETWORK SERVICE];
deny insert, update, delete on dbo.__EFMigrationsHistory to [NT AUTHORITY\NETWORK SERVICE];
go
