using ConfigurationApi.Options;
using ConfigurationApi.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();

// Bind the Jwt configuration section to the strongly typed options class.
builder.Services.Configure<JwtOptions>(
    builder.Configuration.GetSection("Jwt"));

// Register services according to their options lifetimes.
builder.Services.AddTransient<TokenService>();
builder.Services.AddScoped<JwtRequestSettingsService>();
builder.Services.AddSingleton<JwtMonitorService>();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();

// Demonstrates IOptions<T>.
app.MapGet("/configuration/options", (TokenService service) =>
    Results.Ok(service.GetConfigurationSummary()));

// Demonstrates IOptionsSnapshot<T>.
app.MapGet("/configuration/snapshot",
    (JwtRequestSettingsService service) =>
        Results.Ok(service.GetConfigurationSummary()));

// Demonstrates IOptionsMonitor<T>.
app.MapGet("/configuration/monitor", (JwtMonitorService service) =>
    Results.Ok(service.GetCurrentConfiguration()));

app.Run();

public partial class Program;
