using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Trace;
using QuotesApi.Auth;
using QuotesApi.Infrastructure;
using QuotesApi.Middleware;
using QuotesApi.Telemetry;

namespace QuotesApi.Tests;

/// <summary>
/// Runs the app's real JWT authentication, exception handler and telemetry
/// enrichment on an in-memory server. Program itself needs SQL Server and Key
/// Vault, so the pipeline is rebuilt here in the same order, with in-memory
/// processors standing in for the Azure Monitor exporter.
/// </summary>
public sealed class UserTelemetryTests : IAsyncLifetime
{
    private const string SigningKey = "unit-test-signing-key-that-is-long-enough-0123456789";
    private const string WrongKey = "a-different-signing-key-that-is-long-enough-01234567";

    private readonly CapturedLogs _logs = new();
    private readonly CapturedSpans _spans = new();
    private WebApplication _app = null!;

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jwt:Key"] = SigningKey,
            ["Jwt:Issuer"] = "QuotesApi",
            ["Jwt:Audience"] = "QuotesApi",
            ["Jwt:AccessTokenMinutes"] = "15",
            ["Entra:TenantId"] = "",
            ["Entra:Audience"] = ""
        });

        builder.Services.AddUserTelemetry();
        builder.Services.AddOpenTelemetry()
            .WithLogging(logging => logging.AddProcessor(_logs))
            .WithTracing(tracing => tracing
                .AddSource("Microsoft.AspNetCore")
                .AddProcessor(_spans));
        builder.Services.AddExceptionHandler<ApiExceptionHandler>();
        builder.Services.AddProblemDetails();
        builder.AddJwtAuthentication();

        _app = builder.Build();
        _app.UseExceptionHandler();
        _app.UseAuthentication();
        _app.UseUserTelemetry();
        _app.UseAuthorization();

        _app.MapGet("/open", (ILogger<UserTelemetryTests> logger) =>
            logger.LogInformation("Handled {Thing}", "open"));
        _app.MapGet("/explicit", (ILogger<UserTelemetryTests> logger) =>
            logger.LogInformation("Token owner {UserId}", 999));
        _app.MapGet("/throws", IResult () => throw new NotSupportedException("boom"));
        _app.MapGet("/forbidden", () => "never")
            .RequireAuthorization(policy => policy.RequireClaim("scope", "nobody.has.this"));

        await _app.StartAsync();
    }

    public async Task DisposeAsync() => await _app.DisposeAsync();

    [Theory]
    [InlineData("42")]
    [InlineData("7")]
    public async Task AuthenticatedRequest_AddsTokenSubjectToLogAndRequestSpan(string userId)
    {
        await SendAsync("/open", CreateToken(userId));

        var log = Assert.Single(_logs.Records, record => record.Has("Thing", "open"));
        Assert.Equal([userId], log.UserIds);
        Assert.Equal(userId, Assert.Single(_spans.UserIds));
    }

    [Fact]
    public async Task AnonymousRequest_HasNoUserId()
    {
        await SendAsync("/open", token: null);

        Assert.Contains(_logs.Records, record => record.Has("Thing", "open"));
        AssertNoUserId();
    }

    [Fact]
    public async Task TokenWithInvalidSignature_HasNoUserId()
    {
        await SendAsync("/open", CreateToken("42", WrongKey));

        Assert.Contains(_logs.Records, record => record.Has("Thing", "open"));
        AssertNoUserId();
    }

    [Fact]
    public async Task UserIdDoesNotLeakIntoLaterAnonymousRequest()
    {
        await SendAsync("/open", CreateToken("42"));
        await SendAsync("/open", token: null);

        var logs = _logs.Records.Where(record => record.Has("Thing", "open")).ToList();
        Assert.Equal(2, logs.Count);
        Assert.Equal(["42"], logs[0].UserIds);
        Assert.Empty(logs[1].UserIds);
        Assert.Equal(["42", null], _spans.UserIds);
    }

    [Fact]
    public async Task ExceptionHandlerLog_HasUserId()
    {
        var status = await SendAsync("/throws", CreateToken("42"));

        Assert.Equal(HttpStatusCode.InternalServerError, status);
        var log = Assert.Single(_logs.Records,
            record => record.Category == typeof(ApiExceptionHandler).FullName);
        Assert.Equal(["42"], log.UserIds);
    }

    [Fact]
    public async Task ForbiddenRequestSpan_HasUserId()
    {
        var status = await SendAsync("/forbidden", CreateToken("42"));

        Assert.Equal(HttpStatusCode.Forbidden, status);
        Assert.Equal("42", Assert.Single(_spans.UserIds));
    }

    [Fact]
    public async Task ExplicitlyLoggedUserId_IsNotDuplicatedOrOverwritten()
    {
        await SendAsync("/explicit", CreateToken("42"));

        var log = Assert.Single(_logs.Records,
            record => record.Category == typeof(UserTelemetryTests).FullName);
        Assert.Equal(["999"], log.UserIds);
    }

    [Fact]
    public async Task TokenAndEmail_AreNeverCaptured()
    {
        var token = CreateToken("42");
        await SendAsync("/open", token);

        var values = _logs.Records
            .SelectMany(record => record.Attributes)
            .Select(attribute => attribute.Value)
            .Concat(_spans.TagValues)
            .ToList();

        Assert.NotEmpty(values);
        Assert.DoesNotContain(values, value => value.Contains(token));
        Assert.DoesNotContain(values, value => value.Contains("user@example.com"));
    }

    private void AssertNoUserId()
    {
        Assert.All(_logs.Records, record => Assert.Empty(record.UserIds));
        Assert.Null(Assert.Single(_spans.UserIds));
    }

    private async Task<HttpStatusCode> SendAsync(string path, string? token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);

        if (token is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var spansBefore = _spans.UserIds.Count;
        using var response = await _app.GetTestClient().SendAsync(request);

        // The request span ends just after the response is returned.
        Assert.True(SpinWait.SpinUntil(
            () => _spans.UserIds.Count > spansBefore, TimeSpan.FromSeconds(5)));

        return response.StatusCode;
    }

    private static string CreateToken(string userId, string key = SigningKey) =>
        new Microsoft.IdentityModel.JsonWebTokens.JsonWebTokenHandler().CreateToken(
            new SecurityTokenDescriptor
            {
                Issuer = "QuotesApi",
                Audience = "QuotesApi",
                Subject = new ClaimsIdentity(
                [
                    new Claim("sub", userId),
                    new Claim("email", "user@example.com")
                ]),
                Expires = DateTime.UtcNow.AddMinutes(5),
                SigningCredentials = new SigningCredentials(
                    TokenService.CreateSigningKey(key),
                    SecurityAlgorithms.HmacSha256)
            });

    private sealed record CapturedLog(
        string? Category,
        List<KeyValuePair<string, string>> Attributes)
    {
        public List<string> UserIds =>
            [.. Attributes.Where(a => a.Key == "UserId").Select(a => a.Value)];

        public bool Has(string key, string value) =>
            Attributes.Contains(new(key, value));
    }

    // LogRecord instances are pooled, so values are copied while processing.
    private sealed class CapturedLogs : BaseProcessor<LogRecord>
    {
        public ConcurrentQueue<CapturedLog> Records { get; } = new();

        public override void OnEnd(LogRecord data) =>
            Records.Enqueue(new CapturedLog(
                data.CategoryName,
                [.. (data.Attributes ?? []).Select(a =>
                    new KeyValuePair<string, string>(a.Key, a.Value?.ToString() ?? ""))]));
    }

    private sealed class CapturedSpans : BaseProcessor<Activity>
    {
        public ConcurrentQueue<string?> UserIds { get; } = new();
        public ConcurrentQueue<string> TagValues { get; } = new();

        public override void OnEnd(Activity data)
        {
            foreach (var tag in data.TagObjects)
                TagValues.Enqueue(tag.Value?.ToString() ?? "");

            UserIds.Enqueue(data.GetTagItem("UserId")?.ToString());
        }
    }
}
