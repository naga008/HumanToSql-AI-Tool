using HumanToSql_AI_Tool.Models;
using Microsoft.Data.SqlClient;
using System.Data;
using System.Text.Json;

namespace HumanToSql_AI_Tool.Services;

public sealed class ChatHistoryService(IConfiguration configuration)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<List<ChatSummary>> GetChatsAsync(Guid ownerId, CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT TOP (50) c.ConversationId, c.Title, c.UpdatedAt,
                   COALESCE(lastMessage.Content, N'') AS Preview
            FROM dbo.ChatConversations AS c
            OUTER APPLY
            (
                SELECT TOP (1) m.Content
                FROM dbo.ChatMessages AS m
                WHERE m.ConversationId = c.ConversationId
                ORDER BY m.MessageId DESC
            ) AS lastMessage
            WHERE c.OwnerId = @OwnerId
            ORDER BY c.UpdatedAt DESC, c.ConversationId DESC;
            """;
        await using var connection = new SqlConnection(SqlConnectionSettings.GetConnectionString(configuration));
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqlCommand(sql, connection) { CommandTimeout = 10 };
        command.Parameters.Add("@OwnerId", SqlDbType.UniqueIdentifier).Value = ownerId;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var chats = new List<ChatSummary>();
        while (await reader.ReadAsync(cancellationToken))
            chats.Add(new ChatSummary(reader.GetGuid(0), reader.GetString(1), reader.GetDateTime(2), reader.GetString(3)));
        return chats;
    }

    public async Task<Guid> CreateChatAsync(Guid ownerId, CancellationToken cancellationToken)
    {
        var id = Guid.NewGuid();
        const string sql = "INSERT dbo.ChatConversations (ConversationId, OwnerId) VALUES (@Id, @OwnerId);";
        await using var connection = new SqlConnection(SqlConnectionSettings.GetConnectionString(configuration));
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqlCommand(sql, connection) { CommandTimeout = 10 };
        command.Parameters.Add("@Id", SqlDbType.UniqueIdentifier).Value = id;
        command.Parameters.Add("@OwnerId", SqlDbType.UniqueIdentifier).Value = ownerId;
        await command.ExecuteNonQueryAsync(cancellationToken);
        return id;
    }

    public async Task<bool> OwnsChatAsync(Guid ownerId, Guid conversationId, CancellationToken cancellationToken)
    {
        const string sql = "SELECT 1 FROM dbo.ChatConversations WHERE OwnerId = @OwnerId AND ConversationId = @ConversationId;";
        await using var connection = new SqlConnection(SqlConnectionSettings.GetConnectionString(configuration));
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqlCommand(sql, connection) { CommandTimeout = 10 };
        command.Parameters.Add("@OwnerId", SqlDbType.UniqueIdentifier).Value = ownerId;
        command.Parameters.Add("@ConversationId", SqlDbType.UniqueIdentifier).Value = conversationId;
        return await command.ExecuteScalarAsync(cancellationToken) is not null;
    }

    public async Task<List<ChatMessageView>> GetMessagesAsync(Guid ownerId, Guid conversationId, int limit, CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT TOP (@Limit) m.MessageId, m.[Role], m.Content, m.GeneratedSql, m.ResultsJson, m.CreatedAt
            FROM dbo.ChatMessages AS m
            JOIN dbo.ChatConversations AS c ON c.ConversationId = m.ConversationId
            WHERE c.OwnerId = @OwnerId AND c.ConversationId = @ConversationId
            ORDER BY m.MessageId DESC;
            """;
        await using var connection = new SqlConnection(SqlConnectionSettings.GetConnectionString(configuration));
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqlCommand(sql, connection) { CommandTimeout = 10 };
        command.Parameters.Add("@Limit", SqlDbType.Int).Value = Math.Clamp(limit, 1, 300);
        command.Parameters.Add("@OwnerId", SqlDbType.UniqueIdentifier).Value = ownerId;
        command.Parameters.Add("@ConversationId", SqlDbType.UniqueIdentifier).Value = conversationId;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var messages = new List<ChatMessageView>();
        while (await reader.ReadAsync(cancellationToken))
        {
            StoredResult? result = null;
            if (!reader.IsDBNull(4))
            {
                try { result = JsonSerializer.Deserialize<StoredResult>(reader.GetString(4), JsonOptions); }
                catch (JsonException) { /* Keep the message visible even if older stored output is malformed. */ }
            }
            messages.Add(new ChatMessageView(
                reader.GetInt64(0), reader.GetString(1), reader.GetString(2),
                reader.IsDBNull(3) ? null : reader.GetString(3),
                result?.Columns ?? [], result?.Rows ?? [], reader.GetDateTime(5), result?.HasMoreRows ?? false));
        }
        messages.Reverse();
        return messages;
    }

    public async Task SaveTurnAsync(Guid ownerId, Guid conversationId, string question, string answer,
        string? sql, QueryResult? result, CancellationToken cancellationToken)
    {
        var resultJson = result is null ? null : JsonSerializer.Serialize(result, JsonOptions);
        var title = question.Length > 160 ? question[..157] + "..." : question;
        await using var connection = new SqlConnection(SqlConnectionSettings.GetConnectionString(configuration));
        await connection.OpenAsync(cancellationToken);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken);
        try
        {
            const string insert = """
                INSERT dbo.ChatMessages (ConversationId, [Role], Content)
                VALUES (@ConversationId, 'user', @UserContent);
                INSERT dbo.ChatMessages (ConversationId, [Role], Content, GeneratedSql, ResultsJson)
                VALUES (@ConversationId, 'assistant', @AssistantContent, @GeneratedSql, @ResultsJson);
                UPDATE dbo.ChatConversations
                SET Title = CASE WHEN Title = N'New chat' THEN @Title ELSE Title END,
                    UpdatedAt = SYSUTCDATETIME()
                WHERE ConversationId = @ConversationId AND OwnerId = @OwnerId;
                """;
            await using var command = new SqlCommand(insert, connection, transaction) { CommandTimeout = 10 };
            command.Parameters.Add("@ConversationId", SqlDbType.UniqueIdentifier).Value = conversationId;
            command.Parameters.Add("@OwnerId", SqlDbType.UniqueIdentifier).Value = ownerId;
            command.Parameters.Add("@Title", SqlDbType.NVarChar, 160).Value = title;
            command.Parameters.Add("@UserContent", SqlDbType.NVarChar, -1).Value = question;
            command.Parameters.Add("@AssistantContent", SqlDbType.NVarChar, -1).Value = answer;
            command.Parameters.Add("@GeneratedSql", SqlDbType.NVarChar, -1).Value = (object?)sql ?? DBNull.Value;
            command.Parameters.Add("@ResultsJson", SqlDbType.NVarChar, -1).Value = (object?)resultJson ?? DBNull.Value;
            await command.ExecuteNonQueryAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }
    }

    private sealed record StoredResult(List<string> Columns, List<List<string>> Rows, bool HasMoreRows);
}
