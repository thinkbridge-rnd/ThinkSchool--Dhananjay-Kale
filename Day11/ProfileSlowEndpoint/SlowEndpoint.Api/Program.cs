
using Microsoft.EntityFrameworkCore;
using SlowEndpoint.Api.Data;
using SlowEndpoint.Api.Endpoints;
using Microsoft.Extensions.Logging;

var builder = WebApplication.CreateBuilder(args);

var configuredDatabase = builder.Configuration
    .GetConnectionString("PerformanceDatabase")
    ?? throw new InvalidOperationException(
        "PerformanceDatabase connection string is missing.");

var databasePath = Path.Combine(
    builder.Environment.ContentRootPath,
    configuredDatabase);

builder.Services.AddDbContext<PerformanceDbContext>(options =>
{
    options.UseSqlite($"Data Source={databasePath}");
});

var app = builder.Build();

await using (var scope = app.Services.CreateAsyncScope())
{
    var dbContext = scope.ServiceProvider
        .GetRequiredService<PerformanceDbContext>();

    await DatabaseSeeder.SeedAsync(dbContext);
}

app.MapGet("/", () => Results.Ok(new
{
    Application = "Day11 Slow Endpoint Profiling API",
    Status = "Running"
}));

app.MapPerformanceEndpoints();
app.Run();
