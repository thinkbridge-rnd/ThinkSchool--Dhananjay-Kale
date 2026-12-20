using QuotesApi.Endpoints;
using QuotesApi.Infrastructure;

var builder = WebApplication.CreateBuilder(args);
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