
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using QuotesApi.Data;
using Xunit;

namespace Quotes.Tests.Integration;

[Collection("SQL Server collection")]
public sealed class SqlServerIntegrationTests
{
    private readonly MsSqlContainerFixture _fixture;

    public SqlServerIntegrationTests(MsSqlContainerFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task SqlServerStartup_AppliesMigrations()
    {
        var databaseName = $"QuotesTest_{Guid.NewGuid():N}";

        var adminBuilder =
            new SqlConnectionStringBuilder(_fixture.Container.GetConnectionString())
            {
                InitialCatalog = "master"
            };

        await using var adminConnection =
            new SqlConnection(adminBuilder.ConnectionString);

        await adminConnection.OpenAsync();

        await using (var createCommand = adminConnection.CreateCommand())
        {
            createCommand.CommandText = $"CREATE DATABASE [{databaseName}]";
            await createCommand.ExecuteNonQueryAsync();
        }

        try
        {
            var databaseBuilder =
                new SqlConnectionStringBuilder(_fixture.Container.GetConnectionString())
                {
                    InitialCatalog = databaseName
                };

            using var factory =
                new IntegrationWebApplicationFactory(databaseBuilder.ConnectionString);

            using var client = factory.CreateClient();

            using var scope = factory.Services.CreateScope();

            var dbContext =
                scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

            var migrations =
                await dbContext.Database.GetAppliedMigrationsAsync();

            Assert.NotEmpty(migrations);
            Assert.True(await dbContext.Database.CanConnectAsync());
        }
        finally
        {
            await using var dropCommand = adminConnection.CreateCommand();

            dropCommand.CommandText = $"""
                ALTER DATABASE [{databaseName}]
                SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                DROP DATABASE [{databaseName}];
                """;

            await dropCommand.ExecuteNonQueryAsync();
        }
    }
}
