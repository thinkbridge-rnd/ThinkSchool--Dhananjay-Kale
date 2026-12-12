using QuotesApi.Endpoints;
using QuotesApi.Infrastructure;
using Azure.Monitor.OpenTelemetry.AspNetCore;
using Azure.Identity;
using Azure.Extensions.AspNetCore.Configuration.Secrets;

var builder = WebApplication.CreateBuilder(args);
var keyVaultUri = builder.Configuration["KeyVault:VaultUri"];

if (!string.IsNullOrWhiteSpace(keyVaultUri))
{
    builder.Configuration.AddAzureKeyVault(
        new Uri(keyVaultUri),
        new DefaultAzureCredential());
}
builder.Services.AddOpenApi();
builder.Services.AddOpenTelemetry().UseAzureMonitor(options =>
{
    options.ConnectionString =
        builder.Configuration["AppInsightsConnectionString"];
});
builder.AddInfrastructure();
builder.AddJwtAuthentication();

var app = builder.Build();
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseAuthentication();
app.UseAuthorization();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}
if (string.IsNullOrWhiteSpace(
    builder.Configuration["AppInsightsConnectionString"]))
{
    throw new InvalidOperationException(
        "Application Insights connection string was not found in Key Vault.");
}
await app.ApplyDatabaseMigrationsAsync(app.Lifetime.ApplicationStopping);
await app.SeedDevelopmentUserAsync(app.Lifetime.ApplicationStopping);
app.MapAuthEndpoints();
app.MapQuoteEndpoints();
app.MapCollectionEndpoints();

app.Run();
public partial class Program { }