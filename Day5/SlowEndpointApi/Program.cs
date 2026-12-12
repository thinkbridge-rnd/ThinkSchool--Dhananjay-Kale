
using System.Diagnostics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

var builder = WebApplication.CreateBuilder(args);

const string serviceName = "SlowEndpointApi";
const string activitySourceName = "SlowEndpointApi.Diagnostics";

var activitySource = new ActivitySource(activitySourceName);

builder.Services.AddOpenTelemetry()
    .ConfigureResource(resource =>
        resource.AddService(serviceName))
    .WithTracing(tracing => tracing
        .AddAspNetCoreInstrumentation()
        .AddSource(activitySourceName)
        .AddOtlpExporter(options =>
        {
            options.Endpoint = new Uri("http://localhost:4317");
        }));

var app = builder.Build();

app.MapGet("/recommendations/{userId}", (string userId) =>
{
    using var activity = activitySource.StartActivity("load-recommendations");

    activity?.SetTag("user.id", userId);
    activity?.SetTag("operation.type", "recommendation-loading");


    var recommendations = new[]
    {
        new { Id = 1, Name = "Cloud Computing" },
        new { Id = 2, Name = "Distributed Systems" },
        new { Id = 3, Name = "Performance Engineering" }
    };

    activity?.SetTag("recommendations.count", recommendations.Length);

    return Results.Ok(new
    {
        UserId = userId,
        Recommendations = recommendations,
        Message = "Recommendations loaded successfully"
    });
})
.WithName("GetRecommendations");

app.Run();
