using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;

namespace Quotes.Tests.Integration.Support;

/// <summary>
/// A connection that does not belong to SQL Server. Passed to EF Core with
/// <c>UseSqlServer(DbConnection)</c>, it proves that the guard rejects another
/// provider without needing a second provider package. It never connects;
/// <see cref="OpenAttempts"/> records whether anything got past the guard.
/// </summary>
internal sealed class OtherProviderConnection(string connectionString) : DbConnection
{
    public int OpenAttempts { get; private set; }

    [AllowNull]
    public override string ConnectionString { get; set; } = connectionString;

    public override string Database => string.Empty;

    public override string DataSource => string.Empty;

    public override string ServerVersion => string.Empty;

    public override ConnectionState State => ConnectionState.Closed;

    // DbConnection.OpenAsync calls Open, so this covers both.
    public override void Open()
    {
        OpenAttempts++;
        throw new NotSupportedException("This test connection cannot be opened.");
    }

    public override void Close()
    {
    }

    public override void ChangeDatabase(string databaseName) => throw new NotSupportedException();

    protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) =>
        throw new NotSupportedException();

    protected override DbCommand CreateDbCommand() => throw new NotSupportedException();
}
