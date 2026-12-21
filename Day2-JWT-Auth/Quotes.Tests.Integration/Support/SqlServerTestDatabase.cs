using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Quotes.Tests.Integration.Support;

/// <summary>
/// A throwaway database on the shared SQL Server container, created for one
/// test and dropped when it is disposed. Dispose the factory that uses it
/// first (declare this one before the factory in <c>using</c> order).
/// </summary>
public sealed class SqlServerTestDatabase : IAsyncDisposable
{
    private readonly SqlConnection _adminConnection;

    private SqlServerTestDatabase(SqlConnection adminConnection, string name, string connectionString)
    {
        _adminConnection = adminConnection;
        Name = name;
        ConnectionString = connectionString;
    }

    public string Name { get; }

    /// <summary>Connection string to this database, derived from the container's.</summary>
    public string ConnectionString { get; }

    public static async Task<SqlServerTestDatabase> CreateAsync(
        MsSqlContainerFixture fixture,
        CancellationToken cancellationToken = default)
    {
        // The name is generated here (never user input), so bracket-quoting is safe.
        var name = $"QuotesTest_{Guid.NewGuid():N}";

        var adminConnection = new SqlConnection(
            new SqlConnectionStringBuilder(fixture.ConnectionString) { InitialCatalog = "master" }
                .ConnectionString);
        try
        {
            await adminConnection.OpenAsync(cancellationToken);

            await using var create = adminConnection.CreateCommand();
            create.CommandText = $"CREATE DATABASE [{name}]";
            await create.ExecuteNonQueryAsync(cancellationToken);
        }
        catch
        {
            await adminConnection.DisposeAsync();
            throw;
        }

        var connectionString = new SqlConnectionStringBuilder(fixture.ConnectionString)
        {
            InitialCatalog = name
        }.ConnectionString;

        return new SqlServerTestDatabase(adminConnection, name, connectionString);
    }

    public async ValueTask DisposeAsync()
    {
        // Runs from `await using`, so it also runs when the test failed.
        // ROLLBACK IMMEDIATE closes the app's pooled connections to this database.
        try
        {
            await using var drop = _adminConnection.CreateCommand();
            drop.CommandText = $"""
                ALTER DATABASE [{Name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                DROP DATABASE [{Name}];
                """;
            await drop.ExecuteNonQueryAsync();
        }
        catch (SqlException exception)
        {
            throw new InvalidOperationException(
                $"Could not drop test database '{Name}'. If a test also failed, its own error is the root cause.",
                exception);
        }
        finally
        {
            await _adminConnection.DisposeAsync();
        }
    }
}

/// <summary>SQL Server error numbers asserted by the tests.</summary>
public static class SqlServerErrors
{
    /// <summary>Cannot insert duplicate key row in object with unique index.</summary>
    public const int DuplicateKeyInUniqueIndex = 2601;

    /// <summary>Violation of PRIMARY KEY or UNIQUE constraint.</summary>
    public const int UniqueConstraintViolation = 2627;

    /// <summary>The statement conflicted with a FOREIGN KEY (or other) constraint.</summary>
    public const int ConstraintConflict = 547;

    /// <summary>String or binary data would be truncated (SQL Server 2019+ message).</summary>
    public const int StringTruncated = 2628;

    /// <summary>
    /// The SQL Server error number behind <paramref name="exception"/>, whether it
    /// was thrown directly by SqlClient or wrapped by EF Core.
    /// </summary>
    public static int NumberOf(Exception exception) => exception switch
    {
        SqlException sql => sql.Number,
        DbUpdateException { InnerException: SqlException sql } => sql.Number,
        _ => throw new Xunit.Sdk.XunitException(
            $"Expected a SqlException, got {exception.GetType().Name}: {exception.Message}")
    };
}
