
using Microsoft.EntityFrameworkCore;
using QuotesApi.Data;
using QuotesApi.Middleware;
using QuotesApi.Repositories;
using QuotesApi.Abstractions;

namespace QuotesApi.Infrastructure;

public static class InfrastructureExtensions
{
    public static WebApplicationBuilder AddInfrastructure(this WebApplicationBuilder builder)
    {
        var connectionString = builder.Configuration.GetConnectionString("Quotes")
            ?? "Data Source=quotes.db";

        var databaseProvider = builder.Configuration["DatabaseProvider"] ?? "Sqlite";

        builder.Services.AddDbContext<ApplicationDbContext>(options =>
        {
            if (databaseProvider.Equals("SqlServer", StringComparison.OrdinalIgnoreCase))
            {
                options.UseSqlServer(
                    connectionString,
                    sql => sql.MigrationsAssembly("QuotesApi.SqlServerMigrations"));
            }
            else
            {
                options.UseSqlite(connectionString);
            }
        });

        builder.Services.AddSingleton<IClock, SystemClock>();
        builder.Services.AddScoped<IQuoteRepository, QuoteRepository>();
        builder.Services.AddScoped<ICollectionRepository, CollectionRepository>();
        builder.Services.AddTransient<ICollectionNameFormatter, CollectionNameFormatter>();
        builder.Services.AddValidation();
        builder.Services.AddExceptionHandler<ApiExceptionHandler>();
        builder.Services.AddProblemDetails();

        return builder;
    }

    public static async Task ApplyDatabaseMigrationsAsync(
        this WebApplication app,
        CancellationToken cancellationToken)
    {
        await using var scope = app.Services.CreateAsyncScope();

        var dbContext = scope.ServiceProvider
            .GetRequiredService<ApplicationDbContext>();

        await dbContext.Database.MigrateAsync(cancellationToken);
    }
}
