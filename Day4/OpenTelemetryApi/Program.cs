using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using OpenTelemetryApi.Data;
using OpenTelemetryApi.Diagnostics;
using OpenTelemetryApi.Models;
using OpenTelemetryApi.Services;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();

builder.Host.UseSerilog((context, services, loggerConfiguration) =>
{
    loggerConfiguration
        .MinimumLevel.Information()
        .Enrich.FromLogContext()
        .Enrich.With<ActivityTraceEnricher>()
        .WriteTo.Console(
        outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] [TraceId={TraceId} SpanId={SpanId}] {Message:lj}{NewLine}{Exception}");
});

// SQLite database
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlite("Data Source=opentelemetry.db"));

// Custom activity source
builder.Services.AddSingleton(
    new ActivitySource(RecommendationService.ActivitySourceName));

// Outbound HTTP client
builder.Services.AddHttpClient("external", client =>
{
    client.Timeout = TimeSpan.FromSeconds(10);
});

// Recommendation service
builder.Services.AddScoped<RecommendationService>();

// OpenTelemetry tracing
builder.Services.AddOpenTelemetry()
    .ConfigureResource(resource =>
        resource.AddService("OpenTelemetryApi"))
    .WithTracing(tracing =>
        tracing
            .AddAspNetCoreInstrumentation()
            .AddEntityFrameworkCoreInstrumentation()
            .AddHttpClientInstrumentation()
            .AddSource(RecommendationService.ActivitySourceName)
            .AddOtlpExporter(options =>
            {
                options.Endpoint = new Uri("http://localhost:4317");
            }));

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

// Create database and seed demonstration data.
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

    await db.Database.EnsureCreatedAsync();

    if (!await db.Recommendations.AnyAsync())
    {
        db.Recommendations.AddRange(
            new RecommendationItem
            {
                UserId = "user-101",
                Name = "Laptop",
                Score = 95
            },
            new RecommendationItem
            {
                UserId = "user-101",
                Name = "Wireless Headphones",
                Score = 88
            },
            new RecommendationItem
            {
                UserId = "user-101",
                Name = "Keyboard",
                Score = 80
            });

        await db.SaveChangesAsync();
    }
}

app.MapGet("/", () => Results.Ok(new
{
    Service = "OpenTelemetryApi",
    Status = "Running",
    TraceCollector = "Jaeger"
}));

app.MapGet("/recommendations/{userId}",
    async (
        string userId,
        RecommendationService service,
        CancellationToken cancellationToken) =>
    {
        var result = await service.GetRecommendationsAsync(
            userId,
            cancellationToken);

        return Results.Ok(result);
    });

app.MapGet("/health", () => Results.Ok(new
{
    Status = "Healthy"
}));

app.Run();

