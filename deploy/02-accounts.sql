/*
  建立網站使用的資料庫帳號。請在 01-schema.sql 執行完之後，用系統管理員身分執行。

  compile_app_rw ：網站執行時使用，只能讀寫資料，不能改資料表結構。
  資料表結構的變更（01-schema.sql、日後的改版）與資料搬移，請用管理員自己的 Windows 帳號執行，
  不要把管理員帳號設定在網站裡。

  密碼不可以寫在這個檔案。請用 sqlcmd 的變數在執行當下提供（作法見 README.md）。
*/
:on error exit
set quoted_identifier on;

if '$(AppPassword)' = '' or len('$(AppPassword)') < 16
begin
    raiserror(N'請用 AppPassword 變數提供至少 16 個字的密碼。', 16, 1);
end
go

if not exists (select 1 from sys.server_principals where name = N'compile_app_rw')
    create login compile_app_rw with password = '$(AppPassword)', check_policy = on, default_database = [$(DatabaseName)];
go

use [$(DatabaseName)];
go

if not exists (select 1 from sys.database_principals where name = N'compile_app_rw')
    create user compile_app_rw for login compile_app_rw;

alter role db_datareader add member compile_app_rw;
alter role db_datawriter add member compile_app_rw;

-- 稽核紀錄只能新增與查看，網站本身不能修改或刪除
deny update, delete on dbo.AuditLogs to compile_app_rw;

-- 組別、主題、帖子都是封存或標示刪除，不會真的刪掉（Users 只會刪除還沒報到的邀請，不在此限）
deny delete on dbo.Groups to compile_app_rw;
deny delete on dbo.Topics to compile_app_rw;
deny delete on dbo.Posts to compile_app_rw;
deny insert, update, delete on dbo.__EFMigrationsHistory to compile_app_rw;
go
