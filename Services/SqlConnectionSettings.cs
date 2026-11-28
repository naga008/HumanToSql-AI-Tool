namespace HumanToSql_AI_Tool.Services;

public static class SqlConnectionSettings
{
    public static string GetConnectionString(IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("SqlServer")
                              ?? configuration.GetConnectionString("DefaultConnection");
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException("SQL Server is not configured. Add ConnectionStrings:SqlServer or ConnectionStrings:DefaultConnection.");
        return connectionString;
    }
}
