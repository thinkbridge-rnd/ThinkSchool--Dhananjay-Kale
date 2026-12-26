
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
        var connectionString = GetSqlServerConnectionString(builder.Configuration);

        builder.Services.AddDbContext<ApplicationDbContext>(options =>
            options.UseSqlServer(
                connectionString,
                sql => sql.MigrationsAssembly("QuotesApi.SqlServerMigrations")));

        builder.Services.AddSingleton<IClock, SystemClock>();
        builder.Services.AddScoped<IQuoteRepository, QuoteRepository>();
        builder.Services.AddScoped<ICollectionRepository, CollectionRepository>();
        builder.Services.AddTransient<ICollectionNameFormatter, CollectionNameFormatter>();
        builder.Services.AddValidation();
        builder.Services.AddExceptionHandler<ApiExceptionHandler>();
        builder.Services.AddProblemDetails();

        return builder;
    }

    /// <summary>
    /// SQL Server is the only supported provider. Anything else stops startup here,
    /// before a connection is opened. Messages never contain the connection string.
    /// </summary>
    private static string GetSqlServerConnectionString(IConfiguration configuration)
    {
        var databaseProvider = configuration["DatabaseProvider"];

        if (string.IsNullOrWhiteSpace(databaseProvider))
        {
            throw new InvalidOperationException(
                "DatabaseProvider is not configured. Set it to 'SqlServer', the only supported provider.");
        }

        if (!databaseProvider.Equals("SqlServer", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"DatabaseProvider '{databaseProvider}' is not supported. Set it to 'SqlServer', the only supported provider.");
        }

        var connectionString = configuration.GetConnectionString("Quotes");

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "ConnectionStrings:Quotes is not configured. Set a SQL Server connection string with " +
                "user-secrets (Development) or the ConnectionStrings__Quotes environment variable.");
        }

        return connectionString;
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
