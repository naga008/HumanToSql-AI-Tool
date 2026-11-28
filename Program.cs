namespace HumanToSql_AI_Tool
{
    public class Program
    {
        public static void Main(string[] args)
        {
            var builder = WebApplication.CreateBuilder(args);

            // Add services to the container.
            builder.Services.AddControllersWithViews();
            builder.Services.AddHttpClient<HumanToSql_AI_Tool.Services.NaturalLanguageSqlService>(client =>
                client.Timeout = TimeSpan.FromSeconds(45));
            builder.Services.AddScoped<HumanToSql_AI_Tool.Services.DatabaseSchemaService>();
            builder.Services.AddScoped<HumanToSql_AI_Tool.Services.SqlQueryService>();
            builder.Services.AddScoped<HumanToSql_AI_Tool.Services.ChatHistoryService>();

            var app = builder.Build();

            // Configure the HTTP request pipeline.
            if (!app.Environment.IsDevelopment())
            {
                app.UseExceptionHandler("/Home/Error");
            }
            app.UseRouting();

            app.UseAuthorization();

            app.MapStaticAssets();
            app.MapControllers();
            app.MapControllerRoute(
                name: "default",
                pattern: "{controller=Home}/{action=Index}/{id?}")
                .WithStaticAssets();

            app.Run();
        }
    }
}
