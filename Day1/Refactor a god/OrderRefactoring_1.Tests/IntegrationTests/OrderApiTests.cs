using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using OrderRefactoring_1.Data;
using OrderRefactoring_1.DTOs;
using OrderRefactoring_1.Models;
using OrderRefactoring_1.Repositories;

namespace OrderRefactoring_1.Tests.IntegrationTests;

/// <summary>
/// Sends real HTTP requests through routing, model binding, controller,
/// service, repository and EF Core. xUnit creates a new instance of this
/// class per test, so every test gets its own database.
/// </summary>
public sealed class OrderApiTests : IAsyncLifetime
{
    private const string OrdersUrl = "/api/orders";

    private readonly OrderApiFactory _factory = new();

    public Task InitializeAsync() => _factory.InitializeDatabaseAsync();

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task PostOrder_ValidRequest_ReturnsOkAndPersistsOrder()
    {
        using var client = CreateClient(_factory);

        using var response = await client.PostAsJsonAsync(
            OrdersUrl, CreateRequest(quantity: 2));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content
            .ReadFromJsonAsync<CreateOrderResponse>();

        Assert.NotNull(body);
        Assert.True(body.Success);
        Assert.True(body.OrderId > 0);
        Assert.Equal(1, body.CustomerId);
        Assert.Equal("Test Customer", body.CustomerName);
        Assert.Equal("Pending", body.Status);
        Assert.Equal(2, body.ItemCount);
        Assert.Equal(2000m, body.SubTotal);
        Assert.Equal(360m, body.Tax);
        Assert.Equal(0m, body.Shipping);
        Assert.Equal(2360m, body.GrandTotal);

        var item = Assert.Single(body.Items);
        Assert.Equal("Keyboard", item.ProductName);

        // A new scope reads what was really saved, not tracked entities.
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider
            .GetRequiredService<ApplicationDbContext>();

        var order = await db.Orders.Include(o => o.Items).SingleAsync();
        Assert.Equal(body.OrderId, order.Id);
        Assert.Equal(2360m, order.GrandTotal);
        Assert.Equal(2, Assert.Single(order.Items).Quantity);
        Assert.Equal(8, (await db.Products.SingleAsync()).StockQuantity);
        Assert.Equal(2360m, (await db.Customers.SingleAsync()).CurrentBalance);
    }

    // Stock is 10. The original controller accepted 11 (off-by-one bug).
    [Fact]
    public async Task PostOrder_OneMoreThanStock_ReturnsBadRequestAndSavesNothing()
    {
        using var client = CreateClient(_factory);

        using var response = await client.PostAsJsonAsync(
            OrdersUrl, CreateRequest(quantity: 11));

        await AssertErrorAsync(
            response,
            HttpStatusCode.BadRequest,
            "Not enough stock for Keyboard.");
        await AssertNothingSavedAsync();
    }

    [Fact]
    public async Task PostOrder_UnknownCustomer_ReturnsNotFound()
    {
        using var client = CreateClient(_factory);
        var request = CreateRequest(quantity: 1);
        request.CustomerId = 999;

        using var response = await client.PostAsJsonAsync(OrdersUrl, request);

        await AssertErrorAsync(
            response, HttpStatusCode.NotFound, "Customer was not found.");
    }

    // The original controller dereferenced a null shipping address.
    [Fact]
    public async Task PostOrder_MissingShippingAddress_ReturnsBadRequest()
    {
        using var client = CreateClient(_factory);
        var request = CreateRequest(quantity: 1);
        request.ShippingAddress = null;

        using var response = await client.PostAsJsonAsync(OrdersUrl, request);

        await AssertErrorAsync(
            response,
            HttpStatusCode.BadRequest,
            "Shipping address is required.");
    }

    [Fact]
    public async Task PostOrder_NullOrderLine_ReturnsBadRequest()
    {
        using var client = CreateClient(_factory);
        using var content = new StringContent(
            """{"customerId":1,"shippingAddress":"Pune, Maharashtra","items":[null]}""",
            Encoding.UTF8,
            "application/json");

        using var response = await client.PostAsync(OrdersUrl, content);

        await AssertErrorAsync(
            response,
            HttpStatusCode.BadRequest,
            "Product ID and quantity must be valid.");
    }

    [Fact]
    public async Task PostOrder_DuplicateLinesOverflowInt_ReturnsBadRequest()
    {
        using var client = CreateClient(_factory);
        var request = CreateRequest(quantity: int.MaxValue);
        request.Items!.Add(new CreateOrderLine { ProductId = 1, Quantity = 1 });

        using var response = await client.PostAsJsonAsync(OrdersUrl, request);

        await AssertErrorAsync(
            response,
            HttpStatusCode.BadRequest,
            "Not enough stock for Keyboard.");
        await AssertNothingSavedAsync();
    }

    [Fact]
    public async Task PostOrder_DatabaseFailure_ReturnsProblemDetailsWithoutInternals()
    {
        var repository = new Mock<IOrderRepository>();
        repository
            .Setup(r => r.GetCustomerByIdAsync(
                It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new DbUpdateException("secret database detail"));

        await using var failingFactory = _factory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
                services.AddScoped(_ => repository.Object)));
        using var client = CreateClient(failingFactory);

        using var response = await client.PostAsJsonAsync(
            OrdersUrl, CreateRequest(quantity: 1));

        Assert.Equal(
            HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal(
            "application/problem+json",
            response.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain(
            "secret database detail",
            await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task PostOrder_UnknownProduct_ReturnsNotFound()
    {
        using var client = CreateClient(_factory);
        var request = CreateRequest(quantity: 1);
        request.Items![0].ProductId = 999;

        using var response = await client.PostAsJsonAsync(OrdersUrl, request);

        await AssertErrorAsync(
            response,
            HttpStatusCode.NotFound,
            "One or more products do not exist.");
        await AssertNothingSavedAsync();
    }

    [Fact]
    public async Task PostOrder_InsufficientCredit_ReturnsBadRequestAndSavesNothing()
    {
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider
                .GetRequiredService<ApplicationDbContext>();
            (await db.Customers.SingleAsync()).CreditLimit = 100m;
            await db.SaveChangesAsync();
        }

        using var client = CreateClient(_factory);

        using var response = await client.PostAsJsonAsync(
            OrdersUrl, CreateRequest(quantity: 1));

        await AssertErrorAsync(
            response,
            HttpStatusCode.BadRequest,
            "Order exceeds available customer credit.");
        await AssertNothingSavedAsync();
    }

    // Frameworks throw these types too, so they must not be treated as
    // business errors. Development is included because it is the
    // environment most likely to reveal exception details.
    [Theory]
    [InlineData("Testing", typeof(InvalidOperationException))]
    [InlineData("Development", typeof(InvalidOperationException))]
    [InlineData("Testing", typeof(ArgumentException))]
    [InlineData("Testing", typeof(KeyNotFoundException))]
    public async Task PostOrder_UnexpectedException_ReturnsSafeProblemDetails(
        string environment, Type exceptionType)
    {
        const string secret = "secret internal detail";
        var exception = (Exception)Activator.CreateInstance(
            exceptionType, secret)!;

        var repository = new Mock<IOrderRepository>();
        repository
            .Setup(r => r.GetCustomerByIdAsync(
                It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(exception);

        await using var failingFactory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            builder.ConfigureTestServices(services =>
                services.AddScoped(_ => repository.Object));
        });
        using var client = CreateClient(failingFactory);

        using var response = await client.PostAsJsonAsync(
            OrdersUrl, CreateRequest(quantity: 1));
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(
            HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal(
            "application/problem+json",
            response.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain(secret, body);
        Assert.DoesNotContain(exceptionType.Name, body);
        Assert.DoesNotContain("OrderService", body); // a stack trace frame
        Assert.DoesNotContain("   at ", body);
    }

    // The fake save waits for cancellation, so no timing is involved. The
    // timeout is only reached when the request token was not forwarded.
    [Fact]
    public async Task PostOrder_ClientCancels_CancelsEveryRepositoryToken()
    {
        var timeout = TimeSpan.FromSeconds(10);
        var tokens = new List<CancellationToken>();
        var saveStarted = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var saveCancelled = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var testEnded = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);

        var repository = new Mock<IOrderRepository>();
        repository
            .Setup(r => r.GetCustomerByIdAsync(
                It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .Callback<int, CancellationToken>((_, token) => tokens.Add(token))
            .ReturnsAsync(new Customer
            {
                Id = 1,
                Email = "customer@example.com",
                IsActive = true,
                CreditLimit = 500000m
            });
        repository
            .Setup(r => r.GetProductsByIdsAsync(
                It.IsAny<List<int>>(), It.IsAny<CancellationToken>()))
            .Callback<List<int>, CancellationToken>(
                (_, token) => tokens.Add(token))
            .ReturnsAsync(
            [
                new Product
                {
                    Id = 1,
                    Price = 1000m,
                    StockQuantity = 10,
                    IsAvailable = true
                }
            ]);
        repository
            .Setup(r => r.SaveOrderAsync(
                It.IsAny<Order>(), It.IsAny<CancellationToken>()))
            .Returns(async (Order _, CancellationToken token) =>
            {
                tokens.Add(token);
                using var registration = token.Register(
                    () => saveCancelled.TrySetResult());
                saveStarted.SetResult();
                await Task.WhenAny(saveCancelled.Task, testEnded.Task);
                token.ThrowIfCancellationRequested();
            });

        await using var spyFactory = _factory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
                services.AddScoped(_ => repository.Object)));
        using var client = CreateClient(spyFactory);
        using var clientCancellation = new CancellationTokenSource();

        try
        {
            var request = client.PostAsJsonAsync(
                OrdersUrl,
                CreateRequest(quantity: 1),
                clientCancellation.Token);

            await saveStarted.Task.WaitAsync(timeout);
            Assert.Equal(3, tokens.Count);
            Assert.All(
                tokens, t => Assert.False(t.IsCancellationRequested));

            clientCancellation.Cancel();

            // Checked before the request: the test server only completes a
            // cancelled request once the API has stopped working on it.
            await saveCancelled.Task.WaitAsync(timeout);
            Assert.All(
                tokens, t => Assert.True(t.IsCancellationRequested));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => request);
        }
        finally
        {
            testEnded.TrySetResult();
        }
    }

    private static HttpClient CreateClient(
        WebApplicationFactory<Program> factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            // HTTPS avoids the API's HTTP-to-HTTPS redirection.
            BaseAddress = new Uri("https://localhost")
        });

    private static CreateOrderRequest CreateRequest(int quantity) => new()
    {
        CustomerId = 1,
        ShippingAddress = "Pune, Maharashtra",
        Items = [new CreateOrderLine { ProductId = 1, Quantity = quantity }]
    };

    private static async Task AssertErrorAsync(
        HttpResponseMessage response,
        HttpStatusCode expectedStatus,
        string expectedMessage)
    {
        Assert.Equal(expectedStatus, response.StatusCode);

        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(body.GetProperty("success").GetBoolean());
        Assert.Equal(
            expectedMessage, body.GetProperty("message").GetString());
    }

    private async Task AssertNothingSavedAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider
            .GetRequiredService<ApplicationDbContext>();

        Assert.Empty(await db.Orders.ToListAsync());
        Assert.Equal(10, (await db.Products.SingleAsync()).StockQuantity);
        Assert.Equal(0m, (await db.Customers.SingleAsync()).CurrentBalance);
    }
}
