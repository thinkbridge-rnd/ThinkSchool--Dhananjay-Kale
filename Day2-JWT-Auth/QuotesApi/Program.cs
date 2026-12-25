using System.Runtime.Loader;
using QuotesApi.Endpoints;
using QuotesApi.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

// Load the SQL Server migrations assembly before EF Core needs it.
var databaseProvider = builder.Configuration["DatabaseProvider"] ?? "Sqlite";

if (databaseProvider.Equals("SqlServer", StringComparison.OrdinalIgnoreCase))
{
    var migrationsAssemblyPath = Path.Combine(
        AppContext.BaseDirectory,
        "QuotesApi.SqlServerMigrations.dll");

    if (!File.Exists(migrationsAssemblyPath))
    {
        throw new FileNotFoundException(
            "SQL Server migrations assembly was not found.",
            migrationsAssemblyPath);
    }

    AssemblyLoadContext.Default.LoadFromAssemblyPath(
        migrationsAssemblyPath);
}

builder.Services.AddOpenApi();
builder.AddInfrastructure();
builder.AddJwtAuthentication();
builder.AddSerilogLogging();
builder.AddOpenTelemetryTracing();

var app = builder.Build();

app.UseCorrelatedRequestLogging();
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseAuthentication();
app.UseAuthorization();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

await app.ApplyDatabaseMigrationsAsync(app.Lifetime.ApplicationStopping);
await app.SeedDevelopmentUserAsync(app.Lifetime.ApplicationStopping);

app.MapAuthEndpoints();
app.MapQuoteEndpoints();
app.MapCollectionEndpoints();

app.Run();

public partial class Program { }
