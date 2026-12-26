using System.Data.Common;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Quotes.Tests.Integration.Support;

/// <summary>
/// Stops EF Core before it opens a connection to anything except the expected
/// throwaway database on the Testcontainers SQL Server.
///
/// The expected target must itself look like one made by
/// <see cref="SqlServerTestDatabase"/>: an explicit host and port, and a generated
/// QuotesTest_ name. A guard therefore cannot be created for a real database.
/// </summary>
internal sealed partial class SqlServerTestDatabaseGuard : DbConnectionInterceptor
{
    private readonly string _expectedServer;
    private readonly string _expectedDatabase;

    public SqlServerTestDatabaseGuard(string expectedConnectionString)
    {
        var expected = new SqlConnectionStringBuilder(expectedConnectionString);

        // Testcontainers always maps SQL Server to an explicit host port.
        if (!ServerWithPort().IsMatch(expected.DataSource))
            throw new UnexpectedIntegrationDatabaseException("the expected server has no explicit port");

        if (!GeneratedDatabaseName().IsMatch(expected.InitialCatalog))
            throw new UnexpectedIntegrationDatabaseException("the expected database is not a generated test database");

        _expectedServer = expected.DataSource;
        _expectedDatabase = expected.InitialCatalog;
    }

    public override InterceptionResult ConnectionOpening(
        DbConnection connection,
        ConnectionEventData eventData,
        InterceptionResult result)
    {
        Verify(connection);
        return result;
    }

    public override ValueTask<InterceptionResult> ConnectionOpeningAsync(
        DbConnection connection,
        ConnectionEventData eventData,
        InterceptionResult result,
        CancellationToken cancellationToken = default)
    {
        Verify(connection);
        return ValueTask.FromResult(result);
    }

    private void Verify(DbConnection connection)
    {
        if (connection is not SqlConnection)
            throw new UnexpectedIntegrationDatabaseException("the provider is not SQL Server");

        var actual = new SqlConnectionStringBuilder(connection.ConnectionString);

        // DataSource is "host,port", so this compares the port too.
        if (!string.Equals(actual.DataSource, _expectedServer, StringComparison.OrdinalIgnoreCase))
            throw new UnexpectedIntegrationDatabaseException("it is not the expected test server and port");

        if (!string.Equals(actual.InitialCatalog, _expectedDatabase, StringComparison.Ordinal))
            throw new UnexpectedIntegrationDatabaseException("it is not the database owned by this test factory");
    }

    [GeneratedRegex(@"\A[^,\\]+,[0-9]{1,5}\z")]
    private static partial Regex ServerWithPort();

    // Matches SqlServerTestDatabase.CreateAsync: QuotesTest_{Guid:N}.
    [GeneratedRegex(@"\AQuotesTest_[0-9a-f]{32}\z")]
    private static partial Regex GeneratedDatabaseName();
}

/// <summary>
/// The message carries only a fixed reason: never a server, database, user name,
/// password or connection string.
/// </summary>
internal sealed class UnexpectedIntegrationDatabaseException(string reason)
    : InvalidOperationException($"Integration database guard blocked a connection: {reason}.");
