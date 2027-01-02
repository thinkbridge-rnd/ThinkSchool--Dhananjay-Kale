using System.Runtime.Loader;
using QuotesApi.Configuration;
using QuotesApi.Endpoints;
using QuotesApi.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.AddKeyVaultConfiguration(); // first, so everything below can read its secrets

builder.Services.AddOpenApi();
builder.AddInfrastructure(); // stops here if the database configuration is invalid
builder.AddQuotePageCaching();

// Load the SQL Server migrations assembly before EF Core needs it.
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

builder.AddJwtAuthentication();
builder.AddSerilogLogging();
builder.AddOpenTelemetryTracing();
builder.AddSqlCommandCounter();
builder.AddBackgroundJobs();
builder.AddServiceBusMessaging();
builder.AddApiHealthChecks();

var app = builder.Build();

app.ValidateStartupOptions(); // stops here, before any database work, if options are invalid

app.UseCorrelatedRequestLogging();
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseAuthentication();
app.UseAuthorization();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

if (app.Configuration.GetValue("Database:ApplyMigrationsOnStartup", defaultValue: true))
{
    await app.ApplyDatabaseMigrationsAsync(app.Lifetime.ApplicationStopping);
}

await app.SeedDevelopmentUserAsync(app.Lifetime.ApplicationStopping);

app.MapAuthEndpoints();
app.MapQuoteEndpoints();
app.MapCollectionEndpoints();
app.MapBackgroundJobEndpoints();
app.MapMessagingEndpoints();
app.MapHealthEndpoints();

app.Run();

public partial class Program { }
