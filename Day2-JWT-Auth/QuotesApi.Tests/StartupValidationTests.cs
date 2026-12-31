using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;

namespace QuotesApi.Tests;

/// <summary>
/// Starts the real Program with invalid configuration. Startup stops before any
/// database or Azure connection, so these tests need neither.
/// </summary>
public sealed class StartupValidationTests
{
    // Nothing listens here: reaching the migrations would fail with a SqlException.
    private const string UnreachableSqlServer =
        "Server=tcp:127.0.0.1,1;Database=None;User Id=none;Password=none;Connect Timeout=1;ConnectRetryCount=0;TrustServerCertificate=True";

    [Theory]
    [InlineData("Jwt:Key", "too-short", "Jwt:Key must be at least 32 bytes")]
    [InlineData("Jwt:Issuer", "", "The Issuer field is required")]
    [InlineData("Jwt:Audience", "", "The Audience field is required")]
    [InlineData("Jwt:AccessTokenLifetime", "00:00:00", "AccessTokenLifetime must be between")]
    [InlineData("Jwt:AccessTokenLifetime", "15", "AccessTokenLifetime must be between")] // 15 days
    [InlineData("Jwt:AccessTokenMinutes", "30", "Use Jwt:AccessTokenLifetime")]
    [InlineData("BackgroundJobs:RetryAfterSeconds", "0", "RetryAfterSeconds must be between 1 and 3600")]
    public void Startup_WithInvalidOptions_FailsBeforeDatabaseWork(string key, string value, string expectedMessage)
    {
        var errors = StartAndGetErrors("Development", (key, value));

        var validationError = Assert.Single(errors.OfType<OptionsValidationException>().Distinct());
        Assert.Contains(expectedMessage, validationError.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(errors, error => error is SqlException);
    }

    [Fact]
    public void Startup_WithUnreadableJwtLifetime_FailsBeforeDatabaseWork()
    {
        // The binder rejects a value of the wrong type before validation runs.
        var errors = StartAndGetErrors("Development", ("Jwt:AccessTokenLifetime", "abc"));

        Assert.Contains(errors, error =>
            error is InvalidOperationException
            && error.Message.Contains("Jwt:AccessTokenLifetime", StringComparison.Ordinal));
        Assert.DoesNotContain(errors, error => error is SqlException);
    }

    [Fact]
    public void Startup_WithValidOptions_ReachesTheDatabase()
    {
        // Proves that the tests above would notice options being validated too late.
        var errors = StartAndGetErrors("Development");

        Assert.Contains(errors, error => error is SqlException);
    }

    [Fact]
    public void Startup_InProductionWithMigrationsDisabled_DoesNotNeedTheDatabase()
    {
        var errors = StartAndGetErrors("Production", ("Database:ApplyMigrationsOnStartup", "false"));

        Assert.Empty(errors);
    }

    [Fact]
    public void Startup_WithUnreadableMigrationSetting_FailsBeforeDatabaseWork()
    {
        var errors = StartAndGetErrors("Production", ("Database:ApplyMigrationsOnStartup", "abc"));

        Assert.Contains(errors, error =>
            error is InvalidOperationException
            && error.Message.Contains("Database:ApplyMigrationsOnStartup", StringComparison.Ordinal));
        Assert.DoesNotContain(errors, error => error is SqlException);
    }

    [Fact]
    public void Startup_InProductionWithMalformedVaultUri_FailsBeforeInfrastructureIsRegistered()
    {
        // AddInfrastructure would reject the blank connection string if it ran first.
        var errors = StartAndGetErrors(
            "Production", ("KeyVault:VaultUri", "http://vault.example"), ("ConnectionStrings:Quotes", ""));

        Assert.Contains(errors, error =>
            error is InvalidOperationException
            && error.Message.StartsWith("KeyVault:VaultUri must be an absolute HTTPS URI", StringComparison.Ordinal));
    }

    private static List<Exception> StartAndGetErrors(
        string environment, params (string Key, string Value)[] overrides)
    {
        using var baseFactory = new WebApplicationFactory<global::Program>();
        using var factory = baseFactory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            builder.UseSetting("DatabaseProvider", "SqlServer");
            builder.UseSetting("ConnectionStrings:Quotes", UnreachableSqlServer);
            builder.UseSetting("ConnectionStrings:Redis", string.Empty);
            builder.UseSetting("KeyVault:VaultUri", string.Empty);
            builder.UseSetting("ServiceBus:Enabled", "false");
            builder.UseSetting("OpenTelemetry:Otlp:Endpoint", string.Empty);

            foreach (var (key, value) in AuthTestHelpers.JwtSettings)
                builder.UseSetting(key, value);

            foreach (var (key, value) in overrides)
                builder.UseSetting(key, value);
        });

        var errors = new List<Exception>();
        for (var error = Record.Exception(() => factory.CreateClient()); error is not null; error = error.InnerException)
            errors.Add(error);

        return errors;
    }
}
