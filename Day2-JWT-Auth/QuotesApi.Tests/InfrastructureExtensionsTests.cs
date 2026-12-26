using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using QuotesApi.Data;
using QuotesApi.Infrastructure;

namespace QuotesApi.Tests;

public sealed class InfrastructureExtensionsTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public void AddInfrastructure_WithoutConnectionString_FailsWithClearError(string? connectionString)
    {
        var error = Assert.Throws<InvalidOperationException>(() => CreateApplication(
            new Dictionary<string, string?>
            {
                ["ConnectionStrings:Quotes"] = connectionString,
                ["DatabaseProvider"] = "SqlServer"
            }));

        Assert.StartsWith("ConnectionStrings:Quotes is not configured.", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, "DatabaseProvider is not configured.")]
    [InlineData("   ", "DatabaseProvider is not configured.")]
    [InlineData("Sqlite", "DatabaseProvider 'Sqlite' is not supported.")]
    [InlineData("PostgreSQL", "DatabaseProvider 'PostgreSQL' is not supported.")]
    public void AddInfrastructure_WithoutSupportedProvider_FailsWithClearError(
        string? provider,
        string expectedMessage)
    {
        var error = Assert.Throws<InvalidOperationException>(() => CreateApplication(
            new Dictionary<string, string?>
            {
                ["ConnectionStrings:Quotes"] = "Server=provider-test.invalid;Password=provider-secret",
                ["DatabaseProvider"] = provider
            }));

        Assert.StartsWith(expectedMessage, error.Message, StringComparison.Ordinal);
        Assert.Contains("'SqlServer'", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("provider-test", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("provider-secret", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AddInfrastructure_WithSqlServerProvider_UsesConfiguredConnection()
    {
        const string connectionString =
            "Server=localhost;Database=Quotes;User Id=test;Password=test;TrustServerCertificate=True";
        using var app = CreateApplication(
            new Dictionary<string, string?>
            {
                ["ConnectionStrings:Quotes"] = connectionString,
                ["DatabaseProvider"] = "SqlServer"
            });

        using var scope = app.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        Assert.Equal("Microsoft.EntityFrameworkCore.SqlServer", dbContext.Database.ProviderName);
        Assert.Equal("localhost", dbContext.Database.GetDbConnection().DataSource);
        Assert.Equal("Quotes", dbContext.Database.GetDbConnection().Database);
    }

    private static WebApplication CreateApplication(
        Dictionary<string, string?> settings)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Configuration.AddInMemoryCollection(settings);
        builder.AddInfrastructure();
        return builder.Build();
    }
}
