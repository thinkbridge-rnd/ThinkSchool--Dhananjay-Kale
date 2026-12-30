using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Quotes.Tests.Integration.Support;
using Xunit;

namespace Quotes.Tests.Integration;

[Collection("SQL Server collection")]
public sealed class SqlServerIntegrationTests
{
    // QuotesApi.SqlServerMigrations holds the application's only migration set.
    // A deleted or renamed migration fails this test.
    private static readonly string[] ExpectedSqlServerMigrations =
    [
        "20261209184550_InitialSqlServer",
        "20261229084820_AddProcessedMessages",
        "20261230073401_AddOutboxMessages"
    ];

    private readonly MsSqlContainerFixture _fixture;

    public SqlServerIntegrationTests(MsSqlContainerFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task SqlServerStartup_AppliesSqlServerMigrationSet_WithNoPendingModelChanges()
    {
        await using var database = await SqlServerTestDatabase.CreateAsync(_fixture);
        using var factory = new IntegrationWebApplicationFactory(database.ConnectionString);
        using var client = factory.CreateClient(); // starts Program, which runs MigrateAsync

        await factory.WithDbContextAsync(async db =>
        {
            // The app really runs on SQL Server, on this test's own database in the
            // container.
            Assert.Equal("Microsoft.EntityFrameworkCore.SqlServer", db.Database.ProviderName);
            var connection = Assert.IsType<SqlConnection>(db.Database.GetDbConnection());
            Assert.Equal(database.Name, connection.Database);
            Assert.Equal(
                new SqlConnectionStringBuilder(_fixture.ConnectionString).DataSource,
                connection.DataSource);

            // SQL Server 2022 is major version 16.
            Assert.Equal("16", await db.Database.SqlQuery<string>(
                $"SELECT CAST(SERVERPROPERTY('ProductMajorVersion') AS nvarchar(16)) AS Value").SingleAsync());

            // Migrations come from the separate assembly configured by
            // AddInfrastructure, not from QuotesApi itself.
            Assert.Equal(
                "QuotesApi.SqlServerMigrations",
                db.GetService<IMigrationsAssembly>().Assembly.GetName().Name);

            var applied = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
            Assert.Equal(ExpectedSqlServerMigrations, applied);
            Assert.Equal(db.Database.GetMigrations().ToArray(), applied);
            Assert.Empty(await db.Database.GetPendingMigrationsAsync());
            Assert.False(
                db.Database.HasPendingModelChanges(),
                "The EF model has changes that the SQL Server migration set does not capture.");

            var tables = await db.Database
                .SqlQueryRaw<string>(
                    "SELECT TABLE_NAME AS Value FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_TYPE = 'BASE TABLE'")
                .ToListAsync();
            Assert.Equal(
                new[] { "__EFMigrationsHistory", "CollectionItems", "Collections", "OutboxMessages", "ProcessedMessages", "Quotes", "RefreshTokens", "Users" }
                    .Order(StringComparer.Ordinal),
                tables.Order(StringComparer.Ordinal));

            // The development seeder ran against the migrated schema.
            Assert.Equal(
                [IntegrationWebApplicationFactory.TestEmail],
                await db.Users.Select(user => user.Email).ToArrayAsync());
        });
    }
}
