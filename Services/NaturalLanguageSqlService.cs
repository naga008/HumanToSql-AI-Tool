using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace HumanToSql_AI_Tool.Services;

public sealed record SqlGenerationResult(string? Sql, string? Clarification);

public sealed class NaturalLanguageSqlService(HttpClient httpClient, IConfiguration configuration)
{
    public async Task<SqlGenerationResult> GenerateStreamingAsync(
        string question,
        string schema,
        string? priorContext,
        Func<string, string, Task> onTextDelta,
        CancellationToken cancellationToken)
    {
        var apiKey = configuration["OpenAI:ApiKey"];
        if (!OpenAiKeyConfiguration.IsConfigured(apiKey))
            throw new InvalidOperationException("OpenAI API key is missing or still a placeholder. Set OpenAI:ApiKey with .NET user secrets, then restart the application.");

        var prompt = $$"""
            Convert the user's business question into one SQL Server read-only query using only the supplied dbo schema.
            Return a SQL query, or a short clarification if the question cannot be answered from this schema.
            Never include markdown. Use only SELECT statements (CTEs are allowed); never write data or access other schemas/system objects.
            For sales/revenue, use Orders.total_amount; for products ordered, use Order_Items. Use safe aliases.
            Limit output to at most 200 rows with TOP (200) unless the query is an aggregate.
            Interpret relative dates using today's date {{DateTime.UtcNow:yyyy-MM-dd}} (UTC).

            SCHEMA:
            {{schema}}

            RECENT CONVERSATION:
            {{priorContext ?? "(none)"}}

            USER QUESTION:
            {{question}}
            """;

        using var request = new HttpRequestMessage(HttpMethod.Post, configuration["OpenAI:Endpoint"] ?? "https://api.openai.com/v1/responses");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        request.Content = new StringContent(JsonSerializer.Serialize(new
        {
            model = configuration["OpenAI:Model"] ?? "gpt-4.1-mini",
            input = prompt,
            stream = true,
            text = new
            {
                format = new
                {
                    type = "json_schema",
                    name = "sql_generation",
                    strict = true,
                    schema = new
                    {
                        type = "object",
                        properties = new
                        {
                            sql = new { anyOf = new object[] { new { type = "string" }, new { type = "null" } } },
                            clarification = new { anyOf = new object[] { new { type = "string" }, new { type = "null" } } }
                        },
                        required = new[] { "sql", "clarification" },
                        additionalProperties = false
                    }
                }
            }
        }), Encoding.UTF8, "application/json");

        using var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"The AI service returned HTTP {(int)response.StatusCode}. Check the API key, model, and quota.");

        var rawOutput = new StringBuilder();
        var streamedFields = new StreamedFields();
        var completed = false;
        await using var responseStream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var reader = new StreamReader(responseStream);
        var eventData = new StringBuilder();

        async Task ProcessEventAsync()
        {
            if (eventData.Length == 0) return;
            var data = eventData.ToString().Trim();
            eventData.Clear();
            if (data == "[DONE]") { completed = true; return; }

            using var eventJson = JsonDocument.Parse(data);
            var root = eventJson.RootElement;
            var type = root.TryGetProperty("type", out var typeValue) ? typeValue.GetString() : null;
            if (type == "error" || type == "response.failed")
            {
                var message = root.TryGetProperty("message", out var eventMessage) ? eventMessage.GetString() : null;
                if (message is null && root.TryGetProperty("response", out var failedResponse)
                    && failedResponse.TryGetProperty("error", out var failedError)
                    && failedError.TryGetProperty("message", out var failedMessage))
                    message = failedMessage.GetString();
                throw new InvalidOperationException(string.IsNullOrWhiteSpace(message)
                    ? "The AI service could not complete the response." : $"The AI service could not complete the response: {message}");
            }

            if (type == "response.output_text.delta" && root.TryGetProperty("delta", out var deltaValue))
            {
                rawOutput.Append(deltaValue.GetString());
                await PublishNewFieldTextAsync(rawOutput.ToString(), onTextDelta, streamedFields);
            }
            else if (type == "response.output_text.done" && rawOutput.Length == 0
                     && root.TryGetProperty("text", out var fullText))
            {
                rawOutput.Append(fullText.GetString());
                await PublishNewFieldTextAsync(rawOutput.ToString(), onTextDelta, streamedFields);
            }
            else if (type == "response.incomplete")
            {
                throw new InvalidOperationException("The AI response ended before it was complete. Please try again.");
            }
            else if (type == "response.completed")
            {
                completed = true;
                if (rawOutput.Length == 0 && root.TryGetProperty("response", out var responseValue))
                {
                    var fullResponseText = ExtractOutputText(responseValue);
                    if (!string.IsNullOrWhiteSpace(fullResponseText))
                    {
                        rawOutput.Append(fullResponseText);
                        await PublishNewFieldTextAsync(rawOutput.ToString(), onTextDelta, streamedFields);
                    }
                }
            }
        }

        while (await reader.ReadLineAsync(cancellationToken) is { } line)
        {
            if (line.Length == 0)
            {
                await ProcessEventAsync();
                continue;
            }
            if (line.StartsWith("data:", StringComparison.Ordinal))
            {
                if (eventData.Length > 0) eventData.Append('\n');
                eventData.Append(line.AsSpan(5).TrimStart());
            }
        }
        await ProcessEventAsync();

        if (!completed) throw new InvalidOperationException("The AI response stream ended unexpectedly. Please try again.");
        if (rawOutput.Length == 0) throw new InvalidOperationException("The AI service returned no query.");
        using var result = JsonDocument.Parse(rawOutput.ToString());
        var output = result.RootElement;
        return new SqlGenerationResult(
            output.TryGetProperty("sql", out var sql) && sql.ValueKind == JsonValueKind.String ? sql.GetString() : null,
            output.TryGetProperty("clarification", out var clarification) && clarification.ValueKind == JsonValueKind.String ? clarification.GetString() : null);
    }

    private static async Task PublishNewFieldTextAsync(
        string rawJson,
        Func<string, string, Task> onTextDelta,
        StreamedFields streamed)
    {
        if (TryReadStringProperty(rawJson, "sql", out var sqlValue, out var sqlIsNull))
        {
            if (!sqlIsNull)
            {
                if (sqlValue.Length > streamed.Sql.Length)
                {
                    var newText = sqlValue[streamed.Sql.Length..];
                    streamed.Sql = sqlValue;
                    if (newText.Length > 0) await onTextDelta("sql", newText);
                }
                return;
            }
        }

        if (TryReadStringProperty(rawJson, "clarification", out var clarificationValue, out var clarificationIsNull)
            && !clarificationIsNull && clarificationValue.Length > streamed.Clarification.Length)
        {
            var newText = clarificationValue[streamed.Clarification.Length..];
            streamed.Clarification = clarificationValue;
            if (newText.Length > 0) await onTextDelta("clarification", newText);
        }
    }

    private static bool TryReadStringProperty(string json, string propertyName, out string value, out bool isNull)
    {
        value = "";
        isNull = false;
        var key = json.IndexOf($"\"{propertyName}\"", StringComparison.Ordinal);
        if (key < 0) return false;
        var position = key + propertyName.Length + 2;
        SkipWhitespace(json, ref position);
        if (position >= json.Length || json[position++] != ':') return false;
        SkipWhitespace(json, ref position);
        if (position >= json.Length) return false;
        if (json[position] == 'n')
        {
            if (json.Length - position >= 4 && json.AsSpan(position, 4).SequenceEqual("null".AsSpan())) isNull = true;
            return isNull;
        }
        if (json[position++] != '"') return false;

        var decoded = new StringBuilder();
        while (position < json.Length)
        {
            var character = json[position++];
            if (character == '"') { value = decoded.ToString(); return true; }
            if (character != '\\') { decoded.Append(character); continue; }
            if (position >= json.Length) break;
            var escaped = json[position++];
            switch (escaped)
            {
                case '"': decoded.Append('"'); break;
                case '\\': decoded.Append('\\'); break;
                case '/': decoded.Append('/'); break;
                case 'b': decoded.Append('\b'); break;
                case 'f': decoded.Append('\f'); break;
                case 'n': decoded.Append('\n'); break;
                case 'r': decoded.Append('\r'); break;
                case 't': decoded.Append('\t'); break;
                case 'u':
                    if (json.Length - position < 4) { value = decoded.ToString(); return true; }
                    if (ushort.TryParse(json.AsSpan(position, 4), System.Globalization.NumberStyles.HexNumber,
                        System.Globalization.CultureInfo.InvariantCulture, out var code)) decoded.Append((char)code);
                    position += 4;
                    break;
                default: decoded.Append(escaped); break;
            }
        }
        value = decoded.ToString();
        return true;
    }

    private static void SkipWhitespace(string text, ref int position)
    {
        while (position < text.Length && char.IsWhiteSpace(text[position])) position++;
    }

    private static string? ExtractOutputText(JsonElement response)
    {
        if (!response.TryGetProperty("output", out var output) || output.ValueKind != JsonValueKind.Array) return null;
        return output.EnumerateArray()
            .SelectMany(item => item.TryGetProperty("content", out var content) ? content.EnumerateArray() : [])
            .Where(item => item.TryGetProperty("type", out var type) && type.GetString() == "output_text")
            .Select(item => item.TryGetProperty("text", out var text) ? text.GetString() : null)
            .FirstOrDefault(text => !string.IsNullOrWhiteSpace(text));
    }

    private sealed class StreamedFields
    {
        public string Sql { get; set; } = "";
        public string Clarification { get; set; } = "";
    }
}
