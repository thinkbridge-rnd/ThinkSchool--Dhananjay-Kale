
using Serilog;
using Serilog.Context;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();

// Configure Serilog from appsettings.json.
builder.Logging.ClearProviders();
builder.Host.UseSerilog((context, services, configuration) =>
    configuration
        .ReadFrom.Configuration(context.Configuration)
        .ReadFrom.Services(services)
        .Enrich.FromLogContext());

var app = builder.Build();

// Push the same TraceId into every log generated during this request.
app.Use(async (context, next) =>
{
    using (LogContext.PushProperty("TraceId", context.TraceIdentifier))
    {
        await next();
    }
});

// Log HTTP request completion.
app.UseSerilogRequestLogging();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}


var summaries = new[]
{
    "Freezing", "Bracing", "Chilly", "Cool", "Mild",
    "Warm", "Balmy", "Hot", "Sweltering", "Scorching"
};

app.MapGet("/weatherforecast", (ILogger<Program> logger) =>
{
    logger.LogInformation("Generating weather forecast");

    var forecast = Enumerable.Range(1, 5).Select(index =>
        new WeatherForecast(
            DateOnly.FromDateTime(DateTime.Now.AddDays(index)),
            Random.Shared.Next(-20, 55),
            summaries[Random.Shared.Next(summaries.Length)]
        ))
        .ToArray();

    logger.LogInformation("Generated {ForecastCount} weather forecasts",
        forecast.Length);

    return forecast;
})
.WithName("GetWeatherForecast");

// Demonstrates structured logging and request correlation.
app.MapGet("/logging-demo", (ILogger<Program> logger, HttpContext context) =>
{
    var userId = "demo-user";
    var quoteId = Guid.NewGuid();

    logger.LogInformation(
        "Started logging demo for user {UserId}", userId);

    logger.LogInformation(
        "Preparing quote {QuoteId} for user {UserId}", quoteId, userId);

    logger.LogInformation(
        "Validating quote {QuoteId}", quoteId);

    logger.LogInformation(
        "Created quote {QuoteId} for user {UserId}", quoteId, userId);

    return Results.Ok(new
    {
        Message = "Structured logging demonstration completed",
        QuoteId = quoteId,
        UserId = userId,
        TraceId = context.TraceIdentifier
    });
})
.WithName("LoggingDemo");

app.Run();

record WeatherForecast(DateOnly Date, int TemperatureC, string? Summary)
{
    public int TemperatureF => 32 + (int)(TemperatureC / 0.5556);
}

public partial class Program { }
