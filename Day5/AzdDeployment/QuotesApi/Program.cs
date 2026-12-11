using QuotesApi.Endpoints;
using QuotesApi.Infrastructure;
using Azure.Monitor.OpenTelemetry.AspNetCore;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddOpenTelemetry().UseAzureMonitor();
builder.Services.AddOpenApi();
builder.AddInfrastructure();
builder.AddJwtAuthentication();

var app = builder.Build();
app.MapGet("/health", () => Results.Ok(new
{
    status = "Healthy",
    service = "QuotesApi"
}));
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