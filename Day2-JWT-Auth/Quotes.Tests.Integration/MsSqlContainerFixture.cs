using Testcontainers.MsSql;
using Xunit;

namespace Quotes.Tests.Integration;

public sealed class MsSqlContainerFixture : IAsyncLifetime
{
    public MsSqlContainer Container { get; } = new MsSqlBuilder()
        .WithImage("mcr.microsoft.com/mssql/server:2022-latest")
        .WithPassword("Strong_Test_Password123!")
        .Build();

    public async Task InitializeAsync()
    {
        await Container.StartAsync();
    }

    public async Task DisposeAsync()
    {
        await Container.DisposeAsync();
    }
}

[CollectionDefinition("SQL Server collection")]
public sealed class SqlServerCollection
    : ICollectionFixture<MsSqlContainerFixture>
{
}