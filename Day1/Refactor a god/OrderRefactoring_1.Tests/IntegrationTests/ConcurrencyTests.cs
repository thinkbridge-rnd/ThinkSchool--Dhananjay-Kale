using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Diagnostics;
using OrderRefactoring_1.DTOs;
using OrderRefactoring_1.Tests.IntegrationTests.Infrastructure;
using static OrderRefactoring_1.Tests.IntegrationTests.Infrastructure.SqliteFileApiFactory;

namespace OrderRefactoring_1.Tests.IntegrationTests;

/// <summary>
/// Competing HTTP requests against a real SQLite file. One unit costs 1259:
/// 1000 + 180 tax + 79 shipping.
/// </summary>
public sealed class ConcurrencyTests
{
    private const string OrdersUrl = "/api/orders";

    /// <summary>Each race is repeated on a new database.</summary>
    private const int Repetitions = 10;

    [Fact]
    public async Task TwoCustomers_LastUnit_OnlyOneOrderSucceeds()
    {
        for (var run = 0; run < Repetitions; run++)
        {
            var race = await RaceAsync(
                stock: 1,
                creditLimit: 500000m,
                CreateRequest(customerId: 1),
                CreateRequest(customerId: 2));

            race.AssertOneSucceededAndOtherFailedWith(
                "Not enough stock for Product 1.");
            Assert.Equal(1, race.State.Orders);
            Assert.Equal(1, race.State.OrderItems);
            Assert.Equal(0, race.State.Stock[0]);
            Assert.Equal(1259m, race.State.Balances.Sum());
        }
    }

    // Different products, so only the customer's credit is shared.
    [Fact]
    public async Task SameCustomer_CreditForOneOrder_OnlyOneOrderSucceeds()
    {
        for (var run = 0; run < Repetitions; run++)
        {
            var race = await RaceAsync(
                stock: 10,
                creditLimit: 1500m,
                CreateRequest(productId: 1),
                CreateRequest(productId: 2));

            race.AssertOneSucceededAndOtherFailedWith(
                "Order exceeds available customer credit.");
            Assert.Equal(1, race.State.Orders);
            Assert.Equal(1, race.State.OrderItems);
            Assert.Equal(19, race.State.Stock.Sum());
            Assert.Equal(1259m, race.State.Balances[0]);
        }
    }

    // Credit and stock suffice for both, but WELCOME needs a zero balance.
    [Fact]
    public async Task SameCustomer_WelcomeCouponTwice_IsDiscountedOnce()
    {
        for (var run = 0; run < Repetitions; run++)
        {
            var race = await RaceAsync(
                stock: 10,
                creditLimit: 500000m,
                CreateRequest(productId: 1, coupon: "WELCOME"),
                CreateRequest(productId: 2, coupon: "WELCOME"));

            Assert.All(
                race.Results,
                r => Assert.Equal(HttpStatusCode.OK, r.Status));
            Assert.Equal(
                [0m, 100m],
                race.Results
                    .Select(r => r.Body.GetProperty("discount").GetDecimal())
                    .Order());
            Assert.Equal(1141m + 1259m, race.State.Balances[0]);
        }
    }

    // A conflict alone is no reason to reject an order.
    [Fact]
    public async Task TwoCustomers_EnoughStock_BothSucceedAndNoUpdateIsLost()
    {
        for (var run = 0; run < Repetitions; run++)
        {
            var race = await RaceAsync(
                stock: 10,
                creditLimit: 500000m,
                CreateRequest(customerId: 1),
                CreateRequest(customerId: 2));

            Assert.All(
                race.Results,
                r => Assert.Equal(HttpStatusCode.OK, r.Status));
            Assert.Equal(2, race.State.Orders);
            Assert.Equal(8, race.State.Stock[0]);
            Assert.Equal([1259m, 1259m], race.State.Balances);
        }
    }

    // No controlled timing: 12 requests compete for 5 units. Some may use up
    // their attempts (409), but stock and orders must always agree.
    [Fact]
    public async Task ManyRequests_LimitedStock_NeverOversell()
    {
        for (var run = 0; run < Repetitions; run++)
        {
            await using var factory = new SqliteFileApiFactory();
            await factory.InitializeDatabaseAsync(stock: 5);
            using var client = factory.CreateHttpsClient();

            var results = await Task.WhenAll(Enumerable.Range(0, 12)
                .Select(i => PostAsync(
                    client, CreateRequest(customerId: 1 + i % 2))));

            var sold = results.Count(r => r.Status == HttpStatusCode.OK);
            var state = await factory.ReadStateAsync();

            Assert.InRange(sold, 1, 5);
            Assert.All(
                results.Where(r => r.Status != HttpStatusCode.OK),
                r => Assert.Contains(
                    r.Status,
                    new[] { HttpStatusCode.BadRequest, HttpStatusCode.Conflict }));
            Assert.Equal(sold, state.Orders);
            Assert.Equal(5 - sold, state.Stock[0]);
            Assert.Equal(sold * 1259m, state.Balances.Sum());
        }
    }

    // Before each save a separate connection really changes the stock.
    [Theory]
    [InlineData(2, HttpStatusCode.OK, 3)]
    [InlineData(3, HttpStatusCode.Conflict, 3)]
    public async Task RepeatedConflicts_AreRetriedThenReturnConflict(
        int conflicts, HttpStatusCode expectedStatus, int expectedAttempts)
    {
        var competitor = new CompetingStockChange(conflicts);
        await using var factory = new SqliteFileApiFactory(competitor);
        competitor.ConnectionString = factory.ConnectionString;
        await factory.InitializeDatabaseAsync(stock: 10);
        using var client = factory.CreateHttpsClient();

        var result = await PostAsync(client, CreateRequest());

        Assert.Equal(expectedStatus, result.Status);
        Assert.Equal(expectedAttempts, competitor.Saves);

        var state = await factory.ReadStateAsync();
        var sold = expectedStatus == HttpStatusCode.OK ? 1 : 0;
        Assert.Equal(sold, state.Orders);
        Assert.Equal(sold, state.OrderItems);
        Assert.Equal(10 - conflicts - sold, state.Stock[0]);
        Assert.Equal(sold * 1259m, state.Balances[0]);

        if (expectedStatus == HttpStatusCode.Conflict)
        {
            Assert.False(result.Body.GetProperty("success").GetBoolean());
            Assert.Equal(
                "The order conflicted with other orders. Please try again.",
                result.Body.GetProperty("message").GetString());
        }
    }

    // SQLite allows one writer per database. A writer that holds the lock
    // longer than the timeout causes a 500, not a 409, and nothing is saved.
    [Fact]
    public async Task DatabaseLockedPastTimeout_ReturnsServerErrorAndSavesNothing()
    {
        await using var factory = new SqliteFileApiFactory
        {
            LockTimeoutSeconds = 1
        };
        await factory.InitializeDatabaseAsync();
        using var client = factory.CreateHttpsClient();

        await using (var connection =
            new SqliteConnection(factory.ConnectionString))
        {
            await connection.OpenAsync();
            // Microsoft.Data.Sqlite uses BEGIN IMMEDIATE: the write lock is
            // taken at once, even without any write.
            await using var writer = await connection.BeginTransactionAsync();

            var blocked = await PostAsync(client, CreateRequest());
            Assert.Equal(
                HttpStatusCode.InternalServerError, blocked.Status);
        }

        Assert.Equal(0, (await factory.ReadStateAsync()).Orders);

        var afterRelease = await PostAsync(client, CreateRequest());
        Assert.Equal(HttpStatusCode.OK, afterRelease.Status);
    }

    private static async Task<RaceResult> RaceAsync(
        int stock,
        decimal creditLimit,
        CreateOrderRequest first,
        CreateOrderRequest second)
    {
        var rendezvous = new ProductReadRendezvous();
        await using var factory = new SqliteFileApiFactory(rendezvous);
        await factory.InitializeDatabaseAsync(stock, creditLimit);
        using var client = factory.CreateHttpsClient();

        var results = await Task.WhenAll(
            PostAsync(client, first), PostAsync(client, second));

        // Two first attempts and one retry: the conflict really happened.
        Assert.Equal(3, rendezvous.ProductReads);

        return new RaceResult(results, await factory.ReadStateAsync());
    }

    private static async Task<OrderResult> PostAsync(
        HttpClient client, CreateOrderRequest request)
    {
        using var response = await client.PostAsJsonAsync(OrdersUrl, request);

        return new OrderResult(
            response.StatusCode,
            await response.Content.ReadFromJsonAsync<JsonElement>());
    }

    private sealed record OrderResult(HttpStatusCode Status, JsonElement Body);

    private sealed record RaceResult(OrderResult[] Results, DatabaseState State)
    {
        public void AssertOneSucceededAndOtherFailedWith(string message)
        {
            Assert.Single(Results, r => r.Status == HttpStatusCode.OK);

            var rejected = Assert.Single(
                Results, r => r.Status == HttpStatusCode.BadRequest);
            Assert.Equal(
                message, rejected.Body.GetProperty("message").GetString());
        }
    }

    /// <summary>Sells one unit elsewhere just before the API saves.</summary>
    private sealed class CompetingStockChange(int conflicts)
        : SaveChangesInterceptor
    {
        public string ConnectionString { get; set; } = "";

        public int Saves { get; private set; }

        public override async ValueTask<InterceptionResult<int>>
            SavingChangesAsync(
                DbContextEventData eventData,
                InterceptionResult<int> result,
                CancellationToken cancellationToken = default)
        {
            if (++Saves <= conflicts)
            {
                await using var connection =
                    new SqliteConnection(ConnectionString);
                await connection.OpenAsync(cancellationToken);
                await using var command = connection.CreateCommand();
                command.CommandText =
                    "UPDATE Products SET StockQuantity = StockQuantity - 1 WHERE Id = 1";
                await command.ExecuteNonQueryAsync(cancellationToken);
            }

            return result;
        }
    }
}
