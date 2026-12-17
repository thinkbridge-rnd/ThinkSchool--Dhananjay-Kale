using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.EntityFrameworkCore.Diagnostics;
using OrderRefactoring_1.DTOs;
using OrderRefactoring_1.Tests.IntegrationTests.Infrastructure;
using static OrderRefactoring_1.Tests.IntegrationTests.Infrastructure.SqliteFileApiFactory;

namespace OrderRefactoring_1.Tests.RegressionTests;

/// <summary>
/// The same scenarios for the original and the refactored controller; see
/// RegressionApiFactory. The tests check status codes and saved data, and one
/// test counts product queries. The response body is ignored, because it was
/// changed on purpose and is not a bug fix.
/// </summary>
public sealed class OrderRegressionTests
{
    private const string OrdersUrl = "/api/orders";

    // Behavior that both versions must share

    [Fact]
    public async Task Shared_ValidOrder_SavesOrderStockAndBalance()
    {
        await using var factory = await CreateFactoryAsync();

        Assert.Equal(
            HttpStatusCode.OK,
            await PostAsync(factory, CreateRequest(quantity: 2)));

        var state = await factory.ReadStateAsync();
        Assert.Equal(1, state.Orders);
        Assert.Equal(1, state.OrderItems);
        Assert.Equal([8, 10], state.Stock);
        Assert.Equal([2360m, 0m], state.Balances);
    }

    [Fact]
    public async Task Shared_UnknownCustomer_ReturnsNotFound()
    {
        await using var factory = await CreateFactoryAsync();

        Assert.Equal(
            HttpStatusCode.NotFound,
            await PostAsync(factory, CreateRequest(customerId: 999)));
        await AssertNothingSavedAsync(factory);
    }

    [Fact]
    public async Task Shared_InsufficientCredit_IsRejected()
    {
        await using var factory = await CreateFactoryAsync(creditLimit: 100m);

        Assert.Equal(
            HttpStatusCode.BadRequest,
            await PostAsync(factory, CreateRequest()));
        await AssertNothingSavedAsync(factory);
    }

    // Defects of the original

    [Fact]
    public async Task Defect_OneMoreThanStock_IsRejected()
    {
        await using var factory = await CreateFactoryAsync();

        Assert.Equal(
            HttpStatusCode.BadRequest,
            await PostAsync(factory, CreateRequest(quantity: 11)));
        await AssertNothingSavedAsync(factory);
    }

    [Fact]
    public async Task Defect_DuplicateLinesTogetherAboveStock_AreRejected()
    {
        await using var factory = await CreateFactoryAsync();
        var request = CreateRequest(quantity: 6);
        request.Items!.Add(new CreateOrderLine { ProductId = 1, Quantity = 6 });

        Assert.Equal(
            HttpStatusCode.BadRequest, await PostAsync(factory, request));
        await AssertNothingSavedAsync(factory);
    }

    [Fact]
    public async Task Defect_MissingShippingAddress_IsBadRequest()
    {
        await using var factory = await CreateFactoryAsync();
        var request = CreateRequest();
        request.ShippingAddress = null;

        Assert.Equal(
            HttpStatusCode.BadRequest, await PostAsync(factory, request));
    }

    [Fact]
    public async Task Defect_NullOrderLine_IsBadRequest()
    {
        await using var factory = await CreateFactoryAsync();
        using var client = factory.CreateHttpsClient();
        using var content = new StringContent(
            """{"customerId":1,"shippingAddress":"Pune, Maharashtra","items":[null]}""",
            Encoding.UTF8,
            "application/json");

        using var response = await client.PostAsync(OrdersUrl, content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Defect_DatabaseErrorDuringCustomerLookup_IsServerError()
    {
        await using var factory = await CreateFactoryAsync();
        await factory.ExecuteSqlAsync(
            "ALTER TABLE Customers RENAME TO CustomersUnavailable");

        Assert.Equal(
            HttpStatusCode.InternalServerError,
            await PostAsync(factory, CreateRequest()));
    }

    [Fact]
    public async Task Defect_StockUpdateFails_SavesNothing()
    {
        await using var factory = await CreateFactoryAsync();
        await factory.ExecuteSqlAsync(
            """
            CREATE TRIGGER fail_stock BEFORE UPDATE ON Products
            BEGIN SELECT RAISE(ABORT, 'forced failure'); END
            """);

        Assert.Equal(
            HttpStatusCode.InternalServerError,
            await PostAsync(factory, CreateRequest()));
        await AssertNothingSavedAsync(factory);
    }

    [Fact]
    public async Task Defect_TwoOrdersForLastUnit_SellItOnce()
    {
        await using var factory = await CreateFactoryAsync(
            stock: 1, interceptor: new ProductReadRendezvous());

        await PostTogetherAsync(
            factory,
            CreateRequest(customerId: 1),
            CreateRequest(customerId: 2));

        Assert.Equal(1, (await factory.ReadStateAsync()).Orders);
    }

    [Fact]
    public async Task Defect_TwoOrdersForSameCredit_SpendItOnce()
    {
        await using var factory = await CreateFactoryAsync(
            creditLimit: 1500m, interceptor: new ProductReadRendezvous());

        await PostTogetherAsync(
            factory,
            CreateRequest(productId: 1),
            CreateRequest(productId: 2));

        Assert.Equal(1, (await factory.ReadStateAsync()).Orders);
    }

    [Fact]
    public async Task Defect_ProductQueries_DoNotGrowWithOrderLines()
    {
        var productRead = new ProductReadCallback();
        await using var factory = await CreateFactoryAsync(
            interceptor: productRead);
        var twoLines = CreateRequest(productId: 1);
        twoLines.Items!.Add(new CreateOrderLine { ProductId = 2, Quantity = 1 });

        await PostAsync(factory, CreateRequest());
        var queriesForOneLine = productRead.Count;
        await PostAsync(factory, twoLines);

        Assert.Equal(queriesForOneLine, productRead.Count - queriesForOneLine);
    }

    // A capability the original never had, rather than a wrong calculation

    [Fact]
    public async Task Missing_ClientCancelsBeforeSave_SavesNothing()
    {
        using var clientCancellation = new CancellationTokenSource();
        var productRead = new ProductReadCallback();
        await using var factory = await CreateFactoryAsync(
            interceptor: productRead);
        using var client = factory.CreateHttpsClient();
        productRead.Action =
            () => factory.Monitor.CancelAndWaitForServer(clientCancellation);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => client.PostAsJsonAsync(
                OrdersUrl, CreateRequest(), clientCancellation.Token));

        await factory.Monitor.StatusCode; // the server has finished
        await AssertNothingSavedAsync(factory);
    }

    private static async Task<RegressionApiFactory> CreateFactoryAsync(
        int stock = 10,
        decimal creditLimit = 500000m,
        IInterceptor? interceptor = null)
    {
        var factory = interceptor == null
            ? new RegressionApiFactory()
            : new RegressionApiFactory(interceptor);
        await factory.InitializeDatabaseAsync(stock, creditLimit);
        return factory;
    }

    private static async Task<HttpStatusCode> PostAsync(
        RegressionApiFactory factory, CreateOrderRequest request)
    {
        using var client = factory.CreateHttpsClient();
        using var response = await client.PostAsJsonAsync(OrdersUrl, request);
        return response.StatusCode;
    }

    // Task.Run: the original blocks its thread during database calls.
    private static Task PostTogetherAsync(
        RegressionApiFactory factory, params CreateOrderRequest[] requests) =>
        Task.WhenAll(requests.Select(
            request => Task.Run(() => PostAsync(factory, request))));

    private static async Task AssertNothingSavedAsync(
        RegressionApiFactory factory)
    {
        var state = await factory.ReadStateAsync();
        Assert.Equal(0, state.Orders);
        Assert.Equal(0, state.OrderItems);
        Assert.Equal([10, 10], state.Stock);
        Assert.Equal([0m, 0m], state.Balances);
    }

    /// <summary>
    /// Counts product queries and runs an action right after the first one.
    /// </summary>
    private sealed class ProductReadCallback : DbCommandInterceptor
    {
        private Action? _action;

        public Action? Action { set => _action = value; }

        public int Count { get; private set; }

        public override DbDataReader ReaderExecuted(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result)
        {
            if (command.CommandText.Contains("FROM \"Products\""))
            {
                Count++;
                Interlocked.Exchange(ref _action, null)?.Invoke();
            }

            return result;
        }

        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(
                ReaderExecuted(command, eventData, result));
    }
}
