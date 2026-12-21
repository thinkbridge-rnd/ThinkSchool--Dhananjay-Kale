using System.Security.Cryptography;
using Testcontainers.MsSql;
using Xunit;

namespace Quotes.Tests.Integration;

/// <summary>
/// One SQL Server 2022 container shared by every test in the
/// "SQL Server collection". Tests never share data: each one creates its own
/// database on this server (see <see cref="Support.SqlServerTestDatabase"/>).
/// The SA password is generated per run and the connection string is always
/// read from the running container, so nothing is hardcoded.
/// </summary>
public sealed class MsSqlContainerFixture : IAsyncLifetime
{
    public const string Image = "mcr.microsoft.com/mssql/server:2022-latest";

    public MsSqlContainer Container { get; } = new MsSqlBuilder(Image)
        .WithPassword(CreatePassword())
        .Build();

    /// <summary>Connection string of the running container (database: master).</summary>
    public string ConnectionString => Container.GetConnectionString();

    public async Task InitializeAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        await Container.StartAsync(timeout.Token);
    }

    public async Task DisposeAsync()
    {
        await Container.DisposeAsync();
    }

    // Meets the SQL Server password policy (upper, lower, digit, symbol, length >= 8).
    private static string CreatePassword() =>
        $"Tc!{Convert.ToHexString(RandomNumberGenerator.GetBytes(16))}a1";
}

[CollectionDefinition("SQL Server collection")]
public sealed class SqlServerCollection
    : ICollectionFixture<MsSqlContainerFixture>
{
}
