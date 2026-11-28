namespace HumanToSql_AI_Tool.Models;

public sealed class QueryPageViewModel
{
    public string Question { get; set; } = "";
    public string? Sql { get; set; }
    public string? Message { get; set; }
    public List<string> Columns { get; set; } = [];
    public List<List<string>> Rows { get; set; } = [];
    public bool IsError { get; set; }
    public int TotalRows { get; set; }
    public static readonly string[] Suggestions =
    [
        "Show the top 10 customers by total sales",
        "What is the total revenue for each month this year?",
        "Which products have never been ordered?",
        "Show the average order value by city",
        "Which customers have placed more than 5 orders?",
        "Compare this month's revenue with last month's revenue",
        "Show customers from Odisha"
    ];
}
