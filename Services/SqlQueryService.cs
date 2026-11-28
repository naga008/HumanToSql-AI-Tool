using Microsoft.Data.SqlClient;
using System.Data;

namespace HumanToSql_AI_Tool.Services;

public sealed record QueryResult(List<string> Columns, List<List<string>> Rows, bool HasMoreRows);

public sealed class SqlQueryService(IConfiguration configuration)
{
    public async Task<QueryResult> ExecuteAsync(string sql, CancellationToken cancellationToken)
    {
        var connectionString = SqlConnectionSettings.GetConnectionString(configuration);
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqlCommand(sql, connection) { CommandTimeout = 15 };
        await using var reader = await command.ExecuteReaderAsync(CommandBehavior.SingleResult, cancellationToken);
        var columns = Enumerable.Range(0, reader.FieldCount).Select(reader.GetName).ToList();
        var rows = new List<List<string>>();
        var hasMore = false;
        while (await reader.ReadAsync(cancellationToken))
        {
            if (rows.Count == 200) { hasMore = true; break; }
            var row = new List<string>(reader.FieldCount);
            for (var i = 0; i < reader.FieldCount; i++)
                row.Add(reader.IsDBNull(i) ? "NULL" : Convert.ToString(reader.GetValue(i), System.Globalization.CultureInfo.InvariantCulture) ?? "");
            rows.Add(row);
        }
        return new QueryResult(columns, rows, hasMore);
    }
}
