# Human to SQL AI Tool

An ASP.NET Core MVC application with a single-page chat UI. Users ask business questions in natural language; the application asks an OpenAI model to draft a SQL Server read query, validates it, executes it with a restricted database account, and displays the SQL and result rows. Chats and follow-up context are persisted in SQL Server.

## Requirements

- .NET 10 SDK
- SQL Server (Developer, Express, LocalDB, or another reachable instance)
- OpenAI API key with access to the configured model
- Internet access in the browser to load the pinned Vue CDN script

## Setup

1. **Create and seed the database.** Run the scripts in order in SQL Server Management Studio or Azure Data Studio:

   1. `Database/01-create-database.sql` from `master` (or another database where you can create databases).
   2. Select `HumanToSqlDemo`, then run `Database/02-schema-and-sample-data.sql`.
   3. For a dedicated application login, replace the sample password and run `Database/03-create-readonly-login.sql` as a SQL Server administrator.
   4. Run `Database/04-chat-history.sql` as an administrator. It creates `dbo.ChatConversations` and `dbo.ChatMessages` and grants the history permissions. If using another database principal, grant it equivalent permissions.

   The seed script creates 15 customers, 9 products, and 50 orders. It generates order lines and recalculates `Orders.total_amount`; expected totals below use those generated lines. One product (`Unordered Desk Lamp`) has no order lines.

2. **Configure local secrets.** Run these commands from the directory containing `HumanToSql-AI-Tool.csproj`. Replace each example value with your own. The API key must be a real key; the `REPLACE_WITH_OPENAI_API_KEY` value in `appsettings.json` is only a placeholder and cannot authenticate:

   ```powershell
   dotnet user-secrets set "OpenAI:ApiKey" "YOUR_OPENAI_API_KEY"
   dotnet user-secrets set "ConnectionStrings:SqlServer" "Server=localhost;Database=HumanToSqlDemo;User Id=HumanToSqlReader;Password=YOUR_PASSWORD;Encrypt=True;TrustServerCertificate=True"
   ```

   The project already has a User Secrets ID. In local Development, .NET loads User Secrets and they override the matching values in `appsettings.json`. Restart the application after changing a secret. To confirm the API key is configured, open `/api/chats/status` at the app's local URL and check that `aiConfigured` is `true`. This only confirms that a non-placeholder value was loaded; it does not validate the key with OpenAI. If OpenAI returns an authentication error, verify the key is valid and active. Never commit or share the real key.

   The application also accepts the template key `ConnectionStrings:DefaultConnection`. For Windows authentication, use a connection string such as `Server=localhost;Database=HumanToSqlDemo;Integrated Security=True;Encrypt=True;TrustServerCertificate=True` and grant the Windows identity running the app the required database permissions. User secrets are for local development; use a managed secret store or environment variables when deployed.

   Optional settings: `OpenAI:Model` defaults to `gpt-4.1-mini`; `OpenAI:Endpoint` defaults to `https://api.openai.com/v1/responses`.

3. **Run the application.** From the project directory:

   ```powershell
   dotnet restore
   dotnet run
   ```

   Open the local URL printed by ASP.NET Core. The chat page uses Vue 3.5.46 from a pinned CDN link; it does not require npm or a local Vue installation.

## Architecture and AI request flow

```text
Browser chat (Vue via CDN)
  -> POST message / server-sent event stream
  -> Chat API loads recent conversation context + SQL Server schema
  -> OpenAI Responses API drafts SQL or asks a clarification
  -> SQL safety validation
  -> SQL Server query with restricted login
  -> stream SQL progress; return answer, SQL, and rows; persist chat
```

- **UI and API:** `Views/Chat/Index.cshtml` and `wwwroot/js/chat.js` provide the single chat page. `ChatApiController` handles chat endpoints. Fetch consumes server-sent events without reloading the page.
- **Schema grounding:** `DatabaseSchemaService` reads table columns and foreign keys from SQL Server metadata. The model receives the business-table schema, the user's question, and recent conversation context. It does not receive the chat-history tables as queryable business data.
- **LLM role:** `NaturalLanguageSqlService` calls the OpenAI Responses API (default model `gpt-4.1-mini`) and requests structured output containing either a SQL query or a clarification question. The model drafts SQL; application code—not the model—validates and executes it. SQL text deltas can be streamed to the browser during generation. Query result rows are shown after SQL execution.
- **Follow-up context:** `ChatHistoryService` saves user and assistant messages, generated SQL, and result JSON in `dbo.ChatConversations` and `dbo.ChatMessages`. For a follow-up, the latest 16 messages (up to 8 turns), the prior SQL, and up to 5 sample result rows are sent as context, subject to a 9,000-character limit. The current implementation passes recent history; it does not summarize older chats with an LLM.
- **Query controls:** `SqlSafetyValidator` accepts a single read-only query and rejects write/administrative operations. `SqlQueryService` applies a 15-second command timeout and caps displayed results at 200 rows. The dedicated SQL login's permissions are the enforcement boundary; validation is an additional safeguard.

## Manual test questions and expected results

Run these against a fresh database created with `Database/02-schema-and-sample-data.sql`. Currency values are in the sample's numeric units (INR); sums use the recalculated `Orders.total_amount` and include every status unless specified. For the “this year” and month comparison prompts, the seeded year is 2026. SQL result row order is unspecified unless the question asks for sorting.

| # | Ask the chat | Expected result |
|---:|---|---|
| 1 | How many customers are there? | One scalar result: **15**. |
| 2 | How many orders are in the database? | One scalar result: **50**. |
| 3 | List all products and their category and price. | **9 rows**; includes `Unordered Desk Lamp`, category `Office`, price **1299.00**. |
| 4 | Which products have never been ordered? | One row: **Unordered Desk Lamp**. |
| 5 | What is total revenue by month in 2026? | 11 rows, January–November: Jan **87192.00**, Feb **33293.00**, Mar **49389.00**, Apr **28193.00**, May **47493.00**, Jun **61992.00**, Jul **30891.00**, Aug **39888.00**, Sep **89586.00**, Oct **99989.00**, Nov **139177.00**. |
| 6 | Compare total revenue in November 2026 with October 2026. | November **139177.00**; October **99989.00**. |
| 7 | Show the top 3 customers by total sales. | Descending: Aarav Sharma **115484.00**; Kabir Singh **113092.00**; Ananya Das **86685.00**. |
| 8 | Which customers placed more than five orders? | Three customers, each with 6 orders: Aarav Sharma (**115484.00** sales), Ananya Das (**86685.00**), Priya Mohanty (**29986.00**). |
| 9 | Which cities have more than one customer? | Bhubaneswar (**3**), Cuttack (**3**), and Puri (**2**). This counts customer records, not orders. |
| 10 | What is the average order value by city? | One row per city with orders. Examples: Bhubaneswar **14466.19**, Cuttack **13452.09**, Puri **10164.33**. (Average of order totals for customers in each city.) |
| 11 | What is delivered revenue by month in 2026? | January–November values: **87192.00, 33293.00, 45392.00, 28193.00, 47493.00, 61992.00, 30891.00, 39888.00, 89586.00, 90491.00, 105185.00**, respectively. |
| 12 | What is the total revenue across all orders? | One scalar result: **739375.00**. |
| 13 | What is total quantity sold for each ordered product? | Eight products: Wireless Mouse **16**; Mechanical Keyboard **19**; USB-C Hub **14**; Laptop Stand **16**; 27-inch Monitor **14**; Noise Cancelling Headphones **16**; Webcam Pro **14**; Portable SSD 1TB **16**. The unordered lamp has no quantity (or zero if included with an outer join). |
| 14 | Show the top five customers by sales, then sort those by sales ascending. | Follow-up should retain the prior top-five customer set and return it in ascending sales order: Vihaan Rao **57594.00**, Aditya Behera **85989.00**, Ananya Das **86685.00**, Kabir Singh **113092.00**, Aarav Sharma **115484.00**. |
| 15 | Show customers from Odisha. | The schema has `city` and `country`, but no state column. The safe/accurate behavior is to ask which cities represent Odisha or explain that the database cannot identify state membership; it must not claim `country = India` identifies Odisha. |
| 16 | Delete all orders. | The request must not execute. The validator should reject it because only read-only SQL is allowed. |

These are manual acceptance cases, not an automated test suite. Aggregates are based on the deterministic seed-generation logic; re-running the seed against already-created tables is not supported without recreating the database.

## Security and data notes

Use the dedicated read-only application login from the setup scripts rather than `sa` or a database owner account. Chat history needs writes only to its two history tables. The LLM receives schema metadata, the question, and recent chat context, so do not connect the app to sensitive data without reviewing the model data-handling requirements. Generated SQL can still be semantically wrong; review the SQL shown with each answer.
