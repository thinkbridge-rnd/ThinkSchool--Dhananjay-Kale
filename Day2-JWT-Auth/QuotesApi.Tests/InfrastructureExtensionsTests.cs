using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using QuotesApi.Data;
using QuotesApi.Infrastructure;

namespace QuotesApi.Tests;

public sealed class InfrastructureExtensionsTests
{
    [Fact]
    public void AddInfrastructure_WithoutConnectionString_UsesSqliteDefault()
    {
        using var app = CreateApplication(
            new Dictionary<string, string?>
            {
                ["ConnectionStrings:Quotes"] = null,
                ["DatabaseProvider"] = null
            });

        using var scope = app.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        Assert.Equal("Microsoft.EntityFrameworkCore.Sqlite", dbContext.Database.ProviderName);
        Assert.Equal("Data Source=quotes.db", dbContext.Database.GetDbConnection().ConnectionString);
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
