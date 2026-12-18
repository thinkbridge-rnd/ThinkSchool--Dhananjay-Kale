using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using OrderRefactoring_1.Tests.IntegrationTests.Infrastructure;

namespace OrderRefactoring_1.Tests.IntegrationTests;

/// <summary>
/// Cancels while SQLite is executing a statement. A trigger calls the SQL
/// function on_write() from inside the statement, so the moment is exact and
/// does not depend on timing.
/// </summary>
public sealed class DatabaseCancellationTests
{
    private const string OrdersUrl = "/api/orders";

    [Theory]
    [InlineData("UPDATE", "Products")]
    [InlineData("UPDATE", "Customers")]
    [InlineData("INSERT", "Orders")]
    [InlineData("INSERT", "OrderItems")]
    public async Task ClientCancelsDuringWrite_StopsAndSavesNothing(
        string operation, string table)
    {
        using var clientCancellation = new CancellationTokenSource();
        var callback = new WriteCallback();
        await using var factory = await CreateFactoryAsync(
            callback, operation, table);
        using var client = factory.CreateHttpsClient();
        callback.Action =
            () => factory.Monitor.CancelAndWaitForServer(clientCancellation);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => client.PostAsJsonAsync(
                OrdersUrl,
                SqliteFileApiFactory.CreateRequest(),
                clientCancellation.Token));

        // 499 means ASP.NET Core saw a cancelled request, not a failure.
        Assert.Equal(
            StatusCodes.Status499ClientClosedRequest,
            await factory.Monitor.StatusCode);
        Assert.Equal(1, callback.Calls);

        var state = await factory.ReadStateAsync();
        Assert.Equal(0, state.Orders);
        Assert.Equal(0, state.OrderItems);
        Assert.Equal([10, 10], state.Stock);
        Assert.Equal([0m, 0m], state.Balances);
    }

    // Control: the trigger and function alone do not stop an order.
    [Fact]
    public async Task SameTriggerWithoutCancellation_SavesOrder()
    {
        var callback = new WriteCallback();
        await using var factory = await CreateFactoryAsync(
            callback, "INSERT", "OrderItems");
        using var client = factory.CreateHttpsClient();

        using var response = await client.PostAsJsonAsync(
            OrdersUrl, SqliteFileApiFactory.CreateRequest());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, callback.Calls);
        Assert.Equal(1, (await factory.ReadStateAsync()).Orders);
    }

    // Documents a provider limitation: the token does not interrupt a
    // running statement. All 1000 rows are processed although the first one
    // cancels; the cancellation is only reported afterwards.
    [Fact]
    public async Task SqliteProvider_RunningStatement_IsNotInterrupted()
    {
        await using var factory = new SqliteFileApiFactory();
        await using var db = factory.OpenDatabase();
        await db.Database.OpenConnectionAsync();
        using var cancellation = new CancellationTokenSource();
        var rows = 0;

        ((SqliteConnection)db.Database.GetDbConnection()).CreateFunction(
            "on_row",
            () =>
            {
                cancellation.Cancel();
                return ++rows;
            });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => db.Database.SqlQueryRaw<long>(
                """
                WITH RECURSIVE n(x) AS (
                    SELECT 1 UNION ALL SELECT x + 1 FROM n WHERE x < 1000)
                SELECT SUM(on_row()) AS Value FROM n
                """).ToListAsync(cancellation.Token));

        Assert.Equal(1000, rows);
    }

    private static async Task<SqliteFileApiFactory> CreateFactoryAsync(
        WriteCallback callback, string operation, string table)
    {
        var factory = new SqliteFileApiFactory(callback);
        await factory.InitializeDatabaseAsync(stock: 10);
        await factory.ExecuteSqlAsync(
            $"CREATE TRIGGER call_on_write AFTER {operation} ON {table} " +
            "BEGIN SELECT on_write(); END");
        return factory;
    }

    /// <summary>Adds on_write() to every connection the API opens.</summary>
    private sealed class WriteCallback : DbConnectionInterceptor
    {
        public Action? Action { get; set; }

        public int Calls { get; private set; }

        public override Task ConnectionOpenedAsync(
            DbConnection connection,
            ConnectionEndEventData eventData,
            CancellationToken cancellationToken = default)
        {
            ((SqliteConnection)connection).CreateFunction("on_write", () =>
            {
                Calls++;
                Action?.Invoke();
                return 0;
            });

            return Task.CompletedTask;
        }
    }
}
