using Microsoft.Data.SqlClient;
using System.Text;

namespace HumanToSql_AI_Tool.Services;

public sealed class DatabaseSchemaService(IConfiguration configuration)
{
    public async Task<string> GetSchemaAsync(CancellationToken cancellationToken)
    {
        var connectionString = SqlConnectionSettings.GetConnectionString(configuration);

        const string sql = """
            SELECT TABLE_SCHEMA, TABLE_NAME, COLUMN_NAME, DATA_TYPE
            FROM INFORMATION_SCHEMA.COLUMNS
            WHERE TABLE_SCHEMA = 'dbo'
              AND TABLE_NAME IN ('Customers', 'Orders', 'Products', 'Order_Items')
            ORDER BY TABLE_NAME, ORDINAL_POSITION;
            SELECT fk.name, OBJECT_NAME(fk.parent_object_id) AS parent_table,
                   COL_NAME(fkc.parent_object_id, fkc.parent_column_id) AS parent_column,
                   OBJECT_NAME(fk.referenced_object_id) AS referenced_table,
                   COL_NAME(fkc.referenced_object_id, fkc.referenced_column_id) AS referenced_column
            FROM sys.foreign_keys fk
            JOIN sys.foreign_key_columns fkc ON fkc.constraint_object_id = fk.object_id
            WHERE SCHEMA_NAME(OBJECTPROPERTY(fk.parent_object_id, 'SchemaId')) = 'dbo';
            """;
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqlCommand(sql, connection) { CommandTimeout = 10 };
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var schema = new StringBuilder("Tables and columns:\n");
        string? previousTable = null;
        while (await reader.ReadAsync(cancellationToken))
        {
            var table = $"{reader.GetString(0)}.{reader.GetString(1)}";
            if (table != previousTable) { schema.AppendLine($"\n{table}:"); previousTable = table; }
            schema.AppendLine($"  {reader.GetString(2)} ({reader.GetString(3)})");
        }
        if (!await reader.NextResultAsync(cancellationToken)) return schema.ToString();
        schema.AppendLine("\nRelationships:");
        while (await reader.ReadAsync(cancellationToken))
            schema.AppendLine($"  {reader.GetString(1)}.{reader.GetString(2)} -> {reader.GetString(3)}.{reader.GetString(4)}");
        return schema.ToString();
    }
}
