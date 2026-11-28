namespace HumanToSql_AI_Tool.Models;

public sealed record ChatSummary(Guid ConversationId, string Title, DateTime UpdatedAt, string Preview);

public sealed record ChatMessageView(
    long MessageId,
    string Role,
    string Content,
    string? GeneratedSql,
    List<string> Columns,
    List<List<string>> Rows,
    DateTime CreatedAt,
    bool HasMoreRows = false);

public sealed record AskChatRequest(string Question);

public sealed record ChatTurnResponse(ChatMessageView UserMessage, ChatMessageView AssistantMessage);
