using HumanToSql_AI_Tool.Models;
using HumanToSql_AI_Tool.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using System.Text;
using System.Text.Json;

namespace HumanToSql_AI_Tool.Controllers;

[ApiController]
[Route("api/chats")]
public sealed class ChatApiController(
    ChatHistoryService chatHistory,
    DatabaseSchemaService schemaService,
    NaturalLanguageSqlService naturalLanguageSql,
    SqlQueryService queryService,
    IConfiguration configuration,
    ILogger<ChatApiController> logger) : ControllerBase
{
    private const string OwnerCookie = "human-to-sql-owner";
    private static readonly JsonSerializerOptions StreamJsonOptions = new(JsonSerializerDefaults.Web);

    [HttpGet("status")]
    public IActionResult Status()
    {
        var databaseConfigured = !string.IsNullOrWhiteSpace(configuration.GetConnectionString("SqlServer"))
                                 || !string.IsNullOrWhiteSpace(configuration.GetConnectionString("DefaultConnection"));
        var key = configuration["OpenAI:ApiKey"];
        var aiConfigured = OpenAiKeyConfiguration.IsConfigured(key);
        return Ok(new
        {
            databaseConfigured,
            aiConfigured,
            message = !databaseConfigured ? "Configure the SQL Server connection string before using chat."
                : !aiConfigured ? "Set OpenAI:ApiKey with .NET user secrets to enable AI answers."
                : null
        });
    }

    [HttpGet]
    public async Task<IActionResult> List(CancellationToken cancellationToken)
    {
        var ownerId = GetOwnerId();
        try { return Ok(await chatHistory.GetChatsAsync(ownerId, cancellationToken)); }
        catch (SqlException ex)
        {
            logger.LogError(ex, "Unable to load chat history. Run the chat-history database migration.");
            return Conflict(new { error = "Chat history is not set up yet. Run Database/04-chat-history.sql, then restart the app." });
        }
    }

    [HttpPost]
    public async Task<IActionResult> Create(CancellationToken cancellationToken)
    {
        try
        {
            var id = await chatHistory.CreateChatAsync(GetOwnerId(), cancellationToken);
            return Ok(new ChatSummary(id, "New chat", DateTime.UtcNow, ""));
        }
        catch (SqlException ex)
        {
            logger.LogError(ex, "Unable to create a conversation.");
            return Conflict(new { error = "Chat history is not set up yet. Run Database/04-chat-history.sql, then restart the app." });
        }
    }

    [HttpGet("{conversationId:guid}/messages")]
    public async Task<IActionResult> Messages(Guid conversationId, CancellationToken cancellationToken)
    {
        var ownerId = GetOwnerId();
        if (!await chatHistory.OwnsChatAsync(ownerId, conversationId, cancellationToken)) return NotFound();
        return Ok(await chatHistory.GetMessagesAsync(ownerId, conversationId, 300, cancellationToken));
    }

    [HttpPost("{conversationId:guid}/messages")]
    [RequestSizeLimit(64 * 1024)]
    public async Task<IActionResult> Ask(Guid conversationId, [FromBody] AskChatRequest request, CancellationToken cancellationToken)
    {
        var ownerId = GetOwnerId();
        if (!await chatHistory.OwnsChatAsync(ownerId, conversationId, cancellationToken)) return NotFound();
        var question = request.Question?.Trim() ?? "";
        if (question.Length is 0 or > 1000) return BadRequest(new { error = "Enter a question with up to 1,000 characters." });

        string schema;
        try { schema = await schemaService.GetSchemaAsync(cancellationToken); }
        catch (SqlException ex)
        {
            logger.LogError(ex, "Unable to discover the database schema.");
            return Conflict(new { error = "Could not read the database schema. Check the SQL connection and permissions." });
        }
        catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message }); }

        var history = await chatHistory.GetMessagesAsync(ownerId, conversationId, 16, cancellationToken);
        var context = BuildContext(history);
        Response.ContentType = "text/event-stream; charset=utf-8";
        Response.Headers.CacheControl = "no-cache, no-transform";
        Response.Headers["X-Accel-Buffering"] = "no";
        await Response.StartAsync(cancellationToken);
        await WriteEventAsync("status", new { phase = "generating", message = "Generating a read-only query…" }, cancellationToken);

        SqlGenerationResult generated;
        try
        {
            generated = await naturalLanguageSql.GenerateStreamingAsync(question, schema, context,
                (kind, text) => WriteEventAsync("delta", new { kind, text }, cancellationToken), cancellationToken);
        }
        catch (InvalidOperationException ex)
        {
            await SaveAndStreamAsync(ownerId, conversationId, question, ex.Message, null, null, cancellationToken);
            return new EmptyResult();
        }
        catch (HttpRequestException ex)
        {
            logger.LogError(ex, "The AI service request failed.");
            await SaveAndStreamAsync(ownerId, conversationId, question, "Could not reach the AI service. Check network access and try again.", null, null, cancellationToken);
            return new EmptyResult();
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "The AI service request timed out.");
            await SaveAndStreamAsync(ownerId, conversationId, question, "The AI service took too long to respond. Try again.", null, null, cancellationToken);
            return new EmptyResult();
        }
        catch (JsonException ex)
        {
            logger.LogWarning(ex, "The AI service returned an invalid response.");
            await SaveAndStreamAsync(ownerId, conversationId, question, "The AI service returned an unexpected response. Try again.", null, null, cancellationToken);
            return new EmptyResult();
        }

        if (!string.IsNullOrWhiteSpace(generated.Clarification))
        {
            await SaveAndStreamAsync(ownerId, conversationId, question, generated.Clarification, null, null, cancellationToken);
            return new EmptyResult();
        }
        if (string.IsNullOrWhiteSpace(generated.Sql))
        {
            await SaveAndStreamAsync(ownerId, conversationId, question, "I couldn't form a query from that. Please rephrase it.", null, null, cancellationToken);
            return new EmptyResult();
        }
        if (!SqlSafetyValidator.TryValidate(generated.Sql, out var validationError))
        {
            await SaveAndStreamAsync(ownerId, conversationId, question, validationError, null, null, cancellationToken);
            return new EmptyResult();
        }

        await WriteEventAsync("status", new { phase = "executing", message = "Running the validated query…" }, cancellationToken);
        QueryResult queryResult;
        try { queryResult = await queryService.ExecuteAsync(generated.Sql, cancellationToken); }
        catch (SqlException ex)
        {
            logger.LogWarning(ex, "Generated SQL failed in conversation {ConversationId}.", conversationId);
            await SaveAndStreamAsync(ownerId, conversationId, question,
                "The generated query could not be run. Try rephrasing the question.", generated.Sql, null, cancellationToken);
            return new EmptyResult();
        }

        var answer = queryResult.Rows.Count == 0 ? "The query ran successfully but returned no rows."
            : queryResult.HasMoreRows ? "Showing the first 200 rows. Refine the question to narrow the result."
            : $"{queryResult.Rows.Count} row(s) returned.";
        await SaveAndStreamAsync(ownerId, conversationId, question, answer, generated.Sql, queryResult, cancellationToken);
        return new EmptyResult();
    }

    private async Task SaveAndStreamAsync(Guid ownerId, Guid conversationId, string question,
        string answer, string? sql, QueryResult? result, CancellationToken cancellationToken)
    {
        await chatHistory.SaveTurnAsync(ownerId, conversationId, question, answer, sql, result, cancellationToken);
        var saved = await chatHistory.GetMessagesAsync(ownerId, conversationId, 2, cancellationToken);
        await WriteEventAsync("complete", new ChatTurnResponse(saved[^2], saved[^1]), cancellationToken);
    }

    private async Task WriteEventAsync(string eventName, object payload, CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(payload, StreamJsonOptions);
        await Response.WriteAsync($"event: {eventName}\ndata: {json}\n\n", cancellationToken);
        await Response.Body.FlushAsync(cancellationToken);
    }

    private Guid GetOwnerId()
    {
        if (Request.Cookies.TryGetValue(OwnerCookie, out var value) && Guid.TryParse(value, out var ownerId))
            return ownerId;
        ownerId = Guid.NewGuid();
        Response.Cookies.Append(OwnerCookie, ownerId.ToString("D"), new CookieOptions
        {
            HttpOnly = true,
            IsEssential = true,
            Secure = Request.IsHttps,
            SameSite = SameSiteMode.Strict,
            MaxAge = TimeSpan.FromDays(30)
        });
        return ownerId;
    }

    private static string BuildContext(IEnumerable<ChatMessageView> messages)
    {
        var context = new StringBuilder();
        foreach (var message in messages)
        {
            context.Append(message.Role == "user" ? "User: " : "Assistant: ")
                .AppendLine(message.Content);
            if (message.Role == "assistant" && !string.IsNullOrWhiteSpace(message.GeneratedSql))
            {
                context.AppendLine($"Previous SQL: {message.GeneratedSql}");
                if (message.Rows.Count > 0)
                {
                    context.AppendLine("Previous result sample:");
                    foreach (var row in message.Rows.Take(5))
                        context.AppendLine(string.Join(" | ", message.Columns.Zip(row, (column, value) => $"{column}: {value}")));
                }
            }
        }
        var text = context.ToString();
        return text.Length <= 9000 ? text : text[^9000..];
    }
}
