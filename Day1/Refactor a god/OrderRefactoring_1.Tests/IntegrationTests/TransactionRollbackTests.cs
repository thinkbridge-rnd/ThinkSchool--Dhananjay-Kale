using System.Net;
using System.Net.Http.Json;
using OrderRefactoring_1.DTOs;
using OrderRefactoring_1.Tests.IntegrationTests.Infrastructure;

namespace OrderRefactoring_1.Tests.IntegrationTests;

/// <summary>Forces a real SQLite error in the middle of saving an order.</summary>
public sealed class TransactionRollbackTests
{
    // The order has two items. The trigger fails the second item's insert,
    // and only when it can already see the new stock of both products, the
    // new balance, the order and the first item. So if any of those was not
    // written before the failure, the order succeeds and the test fails.
    private const string FailAfterOtherWrites = """
        CREATE TRIGGER fail_second_item BEFORE INSERT ON OrderItems
        WHEN (SELECT COUNT(*) FROM OrderItems) = 1
         AND (SELECT StockQuantity FROM Products WHERE Id = 1) = 8
         AND (SELECT StockQuantity FROM Products WHERE Id = 2) = 9
         AND (SELECT CAST(CurrentBalance AS REAL)
              FROM Customers WHERE Id = 1) = 3540
         AND (SELECT COUNT(*) FROM Orders) = 1
        BEGIN
            SELECT RAISE(ABORT, 'forced failure');
        END
        """;

    [Fact]
    public async Task SecondItemFails_RollsBackFirstItemOrderStockAndCredit()
    {
        await using var factory = new SqliteFileApiFactory();
        await factory.InitializeDatabaseAsync(stock: 10);
        await factory.ExecuteSqlAsync(FailAfterOtherWrites);
        using var client = factory.CreateHttpsClient();
        var request = SqliteFileApiFactory.CreateRequest(quantity: 2);
        request.Items!.Add(new CreateOrderLine { ProductId = 2, Quantity = 1 });

        using var failed = await client.PostAsJsonAsync(
            "/api/orders", request);

        Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
        Assert.DoesNotContain(
            "forced failure", await failed.Content.ReadAsStringAsync());

        var state = await factory.ReadStateAsync();
        Assert.Equal(0, state.Orders);
        Assert.Equal(0, state.OrderItems);
        Assert.Equal([10, 10], state.Stock);
        Assert.Equal([0m, 0m], state.Balances);

        // Without the trigger the same request works, so nothing else was
        // wrong with it and the rollback left the database usable.
        await factory.ExecuteSqlAsync("DROP TRIGGER fail_second_item");

        using var succeeded = await client.PostAsJsonAsync(
            "/api/orders", request);

        Assert.Equal(HttpStatusCode.OK, succeeded.StatusCode);
        state = await factory.ReadStateAsync();
        Assert.Equal(1, state.Orders);
        Assert.Equal(2, state.OrderItems);
        Assert.Equal([8, 9], state.Stock);
        Assert.Equal([3540m, 0m], state.Balances);
    }
}
