using System.Text.RegularExpressions;

namespace HumanToSql_AI_Tool.Services;

public static partial class SqlSafetyValidator
{
    private static readonly string[] Forbidden =
    [
        "INSERT", "UPDATE", "DELETE", "MERGE", "DROP", "ALTER", "CREATE", "TRUNCATE",
        "EXEC", "EXECUTE", "GRANT", "REVOKE", "DENY", "BACKUP", "RESTORE", "DBCC",
        "WAITFOR", "USE", "INTO", "OPENROWSET", "OPENDATASOURCE", "BULK", "SHUTDOWN"
    ];

    public static bool TryValidate(string sql, out string reason)
    {
        reason = "";
        if (string.IsNullOrWhiteSpace(sql) || sql.Length > 12_000)
        { reason = "The generated SQL is empty or too long."; return false; }
        // Blank quoted strings and comments before checking tokens so words inside values don't trigger false positives.
        var clean = SqlLiterals().Replace(sql, " ");
        clean = SqlComments().Replace(clean, " ").Trim();
        if (!Regex.IsMatch(clean, @"^(SELECT|WITH)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
        { reason = "Only read-only SELECT queries are allowed."; return false; }
        var withoutTrailingTerminator = clean.TrimEnd();
        if (withoutTrailingTerminator.EndsWith(';')) withoutTrailingTerminator = withoutTrailingTerminator[..^1];
        if (withoutTrailingTerminator.Contains(';'))
        { reason = "Only one SQL statement is allowed."; return false; }
        foreach (var keyword in Forbidden)
        {
            if (Regex.IsMatch(clean, $@"\b{Regex.Escape(keyword)}\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            { reason = "The generated query contains a disallowed SQL operation."; return false; }
        }
        if (Regex.IsMatch(clean, @"\b(OPENQUERY|OPENXML|XP_CMDSHELL|SP_EXECUTESQL|ChatConversations|ChatMessages)\b|\bsys\s*\.", RegexOptions.IgnoreCase))
        { reason = "The generated query references a restricted database object or feature."; return false; }
        return true;
    }

    [GeneratedRegex("N?'(?:''|[^'])*'|\"(?:\"\"|[^\"])*\"", RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex SqlLiterals();
    [GeneratedRegex(@"--[^\r\n]*|/\*[\s\S]*?\*/", RegexOptions.CultureInvariant)]
    private static partial Regex SqlComments();
}
