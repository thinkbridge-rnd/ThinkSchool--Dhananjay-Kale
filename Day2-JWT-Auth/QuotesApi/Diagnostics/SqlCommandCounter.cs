using System.Data.Common;
using System.Diagnostics.Metrics;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace QuotesApi.Diagnostics;

/// <summary>
/// Counts the SQL commands that EF Core starts in this application, including startup
/// migrations and commands that fail. Opening connections and beginning or committing
/// transactions are not commands. Register as a singleton.
/// </summary>
public sealed class SqlCommandCounter : DbCommandInterceptor
{
    public const string MeterName = "QuotesApi";
    public const string InstrumentName = "quotesapi.sql.commands";

    private readonly Counter<long> _metric;
    private long _count;

    public SqlCommandCounter(IMeterFactory meterFactory)
    {
        _metric = meterFactory.Create(MeterName).CreateCounter<long>(
            InstrumentName, unit: "{command}", description: "SQL commands started by EF Core.");
    }

    /// <summary>Commands started so far. To measure one operation, compare the value before and after.</summary>
    public long Count => Interlocked.Read(ref _count);

    public override InterceptionResult<DbDataReader> ReaderExecuting(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        Increment();
        return result;
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        Increment();
        return ValueTask.FromResult(result);
    }

    public override InterceptionResult<object> ScalarExecuting(
        DbCommand command, CommandEventData eventData, InterceptionResult<object> result)
    {
        Increment();
        return result;
    }

    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<object> result,
        CancellationToken cancellationToken = default)
    {
        Increment();
        return ValueTask.FromResult(result);
    }

    public override InterceptionResult<int> NonQueryExecuting(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
    {
        Increment();
        return result;
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        Increment();
        return ValueTask.FromResult(result);
    }

    private void Increment()
    {
        Interlocked.Increment(ref _count);
        _metric.Add(1);
    }
}
