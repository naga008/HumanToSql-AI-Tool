namespace HumanToSql_AI_Tool.Services;

public static class OpenAiKeyConfiguration
{
    public static bool IsConfigured(string? apiKey)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
            return false;

        var value = apiKey.Trim();
        return !value.StartsWith("REPLACE_WITH_", StringComparison.OrdinalIgnoreCase)
               && !value.StartsWith("YOUR_", StringComparison.OrdinalIgnoreCase)
               && !value.Contains("your api key", StringComparison.OrdinalIgnoreCase)
               && !value.Contains("placeholder", StringComparison.OrdinalIgnoreCase)
               && !value.Equals("dummy", StringComparison.OrdinalIgnoreCase);
    }
}
