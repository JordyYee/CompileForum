using System.Globalization;
using Microsoft.Data.SqlClient;

namespace CompileForum.Migrator;

/// <summary>執行固定查詢的小工具，讓每一段搬移程式不必重複寫讀取迴圈</summary>
internal static class SqlReading
{
    public static async Task<long> ScalarAsync(SqlConnection connection, string constantSql, string? name = null)
    {
#pragma warning disable CA2100 // 呼叫端只傳入程式中的固定文字，會變動的值用參數傳入，見 SECURITY_BOUNDARY.md 的 EX-2026-002
        await using var command = new SqlCommand(constantSql, connection) { CommandTimeout = 0 };
#pragma warning restore CA2100
        command.Parameters.AddWithValue("@name", name ?? string.Empty);
        return Convert.ToInt64(await command.ExecuteScalarAsync(), CultureInfo.InvariantCulture);
    }

    public static async IAsyncEnumerable<T> ReadAsync<T>(SqlConnection connection, string constantSql, Func<SqlDataReader, T> map)
    {
#pragma warning disable CA2100 // 同上，EX-2026-002
        await using var command = new SqlCommand(constantSql, connection) { CommandTimeout = 0 };
#pragma warning restore CA2100
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            yield return map(reader);
        }
    }
}
