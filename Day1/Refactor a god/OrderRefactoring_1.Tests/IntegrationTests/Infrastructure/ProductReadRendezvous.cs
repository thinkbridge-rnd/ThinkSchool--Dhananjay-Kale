using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace OrderRefactoring_1.Tests.IntegrationTests.Infrastructure;

/// <summary>
/// Guarantees a race: the first two requests to read products wait here for
/// each other, so both hold the same stock and balance before either one
/// saves. Later reads, such as those of a retry, are not delayed.
/// </summary>
public sealed class ProductReadRendezvous : DbCommandInterceptor
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private readonly TaskCompletionSource _bothArrived = new(
        TaskCreationOptions.RunContinuationsAsynchronously);

    private int _productReads;

    public int ProductReads => Volatile.Read(ref _productReads);

    public override async ValueTask<DbDataReader> ReaderExecutedAsync(
        DbCommand command,
        CommandExecutedEventData eventData,
        DbDataReader result,
        CancellationToken cancellationToken = default)
    {
        await ArriveAsync(command);
        return result;
    }

    // The original controller uses synchronous EF Core methods.
    public override DbDataReader ReaderExecuted(
        DbCommand command,
        CommandExecutedEventData eventData,
        DbDataReader result)
    {
        ArriveAsync(command).GetAwaiter().GetResult();
        return result;
    }

    private Task ArriveAsync(DbCommand command)
    {
        if (!command.CommandText.Contains("FROM \"Products\""))
            return Task.CompletedTask;

        var arrival = Interlocked.Increment(ref _productReads);

        if (arrival == 2)
            _bothArrived.TrySetResult();

        return arrival <= 2
            ? _bothArrived.Task.WaitAsync(Timeout)
            : Task.CompletedTask;
    }
}
