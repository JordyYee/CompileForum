using System.Data;
using Microsoft.Data.SqlClient;

namespace CompileForum.Migrator;

/// <summary>分批寫入新資料庫。保留舊編號，並檢查關聯限制。</summary>
public sealed class BulkWriter(SqlConnection connection, SqlTransaction transaction)
{
    private const int BatchSize = 10_000;

    public async Task<int> WriteAsync(string table, (string Name, Type Type)[] columns, IEnumerable<object?[]> rows)
    {
        using var bulk = new SqlBulkCopy(connection, SqlBulkCopyOptions.KeepIdentity | SqlBulkCopyOptions.CheckConstraints | SqlBulkCopyOptions.TableLock, transaction)
        {
            DestinationTableName = $"[{table}]",
            BulkCopyTimeout = 0,
        };
        using var buffer = new DataTable();
        foreach (var (name, type) in columns)
        {
            buffer.Columns.Add(name, type);
            bulk.ColumnMappings.Add(name, name);
        }

        var total = 0;
        foreach (var batch in rows.Chunk(BatchSize))
        {
            buffer.Clear();
            foreach (var row in batch)
            {
                buffer.Rows.Add(row.Select(v => v ?? DBNull.Value).ToArray());
            }

            await bulk.WriteToServerAsync(buffer);
            total += batch.Length;
        }

        Console.WriteLine($"  {table,-14} {total,10:N0} 筆");
        return total;
    }
}
