
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OrderRefactoring_1.DTOs;
using OrderRefactoring_1.Services.Discounts;

namespace OrderRefactoring_1.Tests.IntegrationTests;

public class OrderApiTests : IClassFixture<OrderApiFactory>
{
    private readonly OrderApiFactory _factory;
    private readonly HttpClient _client;

    public OrderApiTests(OrderApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task PostOrder_ValidRequest_ReturnsSuccess()
    {
        var request = new CreateOrderRequest
        {
            CustomerId = 1,
            ShippingAddress = "Pune, Maharashtra",
            Items = new List<CreateOrderLine>
            {
                new() { ProductId = 1, Quantity = 2 }
            }
        };

        var response = await _client.PostAsJsonAsync(
            "/api/orders", request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var result = await response.Content
            .ReadFromJsonAsync<CreateOrderResponse>();

        Assert.NotNull(result);
        Assert.True(result.Success);
        Assert.Equal(1, result.CustomerId);
        Assert.Equal(2, result.ItemCount);
    }

    // Uses the real Program.cs DI container, so this fails if the
    // SAVE10 IDiscountStrategy registration is removed.
    [Fact]
    public async Task PostOrder_Save10Coupon_AppliesDiscountFromRegisteredStrategy()
    {
        var request = new CreateOrderRequest
        {
            CustomerId = 1,
            ShippingAddress = "Pune, Maharashtra",
            CouponCode = "SAVE10",
            Items = new List<CreateOrderLine>
            {
                new() { ProductId = 1, Quantity = 2 }
            }
        };

        var response = await _client.PostAsJsonAsync(
            "/api/orders", request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var result = await response.Content
            .ReadFromJsonAsync<CreateOrderResponse>();

        Assert.NotNull(result);
        Assert.True(result.Success);
        Assert.Equal("Order created successfully.", result.Message);
        Assert.Equal(100000m, result.SubTotal);
        Assert.Equal(result.SubTotal * 0.10m, result.Discount);
        Assert.Equal(10000m, result.Discount);
        Assert.Equal(106200m, result.GrandTotal);
    }

    [Fact]
    public void Services_AllDiscountStrategies_AreRegistered()
    {
        using var scope = _factory.Services.CreateScope();

        var couponCodes = scope.ServiceProvider
            .GetServices<IDiscountStrategy>()
            .Select(strategy => strategy.CouponCode)
            .Order();

        Assert.Equal(
            new[] { "SAVE10", "SAVE5", "WELCOME" },
            couponCodes);
    }

    [Fact]
    public async Task PostOrder_NegativeQuantity_ReturnsBadRequest()
    {
        var request = new CreateOrderRequest
        {
            CustomerId = 1,
            ShippingAddress = "Pune, Maharashtra",
            Items = new List<CreateOrderLine>
            {
                new() { ProductId = 1, Quantity = -1 }
            }
        };

        var response = await _client.PostAsJsonAsync(
            "/api/orders", request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(
            "Product ID and quantity must be valid.",
            await response.Content.ReadAsStringAsync());
    }
}

public class OrderApiFactory : WebApplicationFactory<Program>
{
    private readonly string _databasePath = Path.Combine(
        Path.GetTempPath(),
        $"OrderTests_{Guid.NewGuid():N}.db");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");

        builder.ConfigureAppConfiguration((context, configuration) =>
        {
            configuration.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["ConnectionStrings:DefaultConnection"] =
                        $"Data Source={_databasePath}"
                });
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        if (disposing)
        {
            // Release pooled connections so the file can be deleted.
            SqliteConnection.ClearAllPools();
            File.Delete(_databasePath);
        }
    }
}
