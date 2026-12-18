
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using OrderRefactoring_1.DTOs;
using OrderRefactoring_1.Exceptions;
using OrderRefactoring_1.Models;
using OrderRefactoring_1.Repositories;
using OrderRefactoring_1.Services;

namespace OrderRefactoring_1.Tests.UnitTests;

public class OrderServiceTests
{
    private readonly Mock<IOrderRepository> _repository = new();

    private OrderService CreateService()
    {
        return new OrderService(
            _repository.Object,
            new OrderRequestValidator(),
            new CustomerCreditService(),
            new InventoryService(),
            new OrderPricingCalculator(),
            NullLogger<OrderService>.Instance);
    }

    private void SetupValidData(
        decimal creditLimit = 500000,
        int stock = 10)
    {
        _repository
            .Setup(r => r.GetCustomerByIdAsync(
                1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Customer
            {
                Id = 1,
                Name = "Ganesh",
                Email = "ganesh@gmail.com",
                IsActive = true,
                CreditLimit = creditLimit,
                CurrentBalance = 0
            });

        _repository
            .Setup(r => r.GetProductsByIdsAsync(
                It.IsAny<List<int>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Product>
            {
                new Product
                {
                    Id = 1,
                    Name = "Laptop",
                    Price = 50000,
                    StockQuantity = stock,
                    IsAvailable = true
                }
            });

        _repository
            .Setup(r => r.SaveOrderAsync(
                It.IsAny<Order>(),
                It.IsAny<CancellationToken>()))
            .Callback<Order, CancellationToken>((order, token) =>
            {
                order.Id = 100;
            })
            .Returns(Task.CompletedTask);
    }

    private CreateOrderRequest ValidRequest(int quantity = 2)
    {
        return new CreateOrderRequest
        {
            CustomerId = 1,
            ShippingAddress = "Pune, Maharashtra",
            Items = new List<CreateOrderLine>
            {
                new CreateOrderLine
                {
                    ProductId = 1,
                    Quantity = quantity
                }
            }
        };
    }

    [Fact]
    public async Task CreateOrderAsync_ValidRequest_ReturnsSuccess()
    {
        SetupValidData();

        var service = CreateService();

        var result = await service.CreateOrderAsync(
            ValidRequest(),
            CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(100, result.OrderId);
        Assert.Equal(1, result.CustomerId);
        Assert.Equal(2, result.ItemCount);
        Assert.Equal(100000m, result.SubTotal);
        Assert.Equal(118000m, result.GrandTotal);
        Assert.Equal(DateTimeKind.Utc, result.CreatedOn.Kind);

        _repository.Verify(
            r => r.SaveOrderAsync(
                It.IsAny<Order>(),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task CreateOrderAsync_QuantityExceedsStock_ThrowsException()
    {
        // Enough credit for 11 items, so only the stock rule can reject it.
        SetupValidData(creditLimit: 1000000, stock: 10);

        var service = CreateService();

        var exception = await Assert.ThrowsAsync<OrderRuleException>(
            () => service.CreateOrderAsync(
                ValidRequest(quantity: 11),
                CancellationToken.None));

        Assert.Equal("Not enough stock for Laptop.", exception.Message);

        _repository.Verify(
            r => r.SaveOrderAsync(
                It.IsAny<Order>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task CreateOrderAsync_InsufficientCredit_ThrowsException()
    {
        SetupValidData(creditLimit: 100000);

        var service = CreateService();

        var exception = await Assert.ThrowsAsync<OrderRuleException>(
            () => service.CreateOrderAsync(
                ValidRequest(quantity: 2),
                CancellationToken.None));

        Assert.Equal(
            "Order exceeds available customer credit.", exception.Message);

        _repository.Verify(
            r => r.SaveOrderAsync(
                It.IsAny<Order>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    // Subtotal is 100000 and the customer balance is 0.
    [Theory]
    [InlineData("SAVE10", 10000)]
    [InlineData("save5", 5000)]
    [InlineData("WELCOME", 100)]
    [InlineData("UNKNOWN", 0)]
    public async Task CreateOrderAsync_Coupon_AppliesExpectedDiscount(
        string coupon, int expectedDiscount)
    {
        SetupValidData();
        var request = ValidRequest();
        request.CouponCode = coupon;

        var result = await CreateService().CreateOrderAsync(
            request, CancellationToken.None);

        Assert.Equal(expectedDiscount, result.Discount);
        Assert.Equal(
            (100000m - expectedDiscount) * 1.18m, result.GrandTotal);
    }

    [Fact]
    public async Task CreateOrderAsync_ForwardsCallerTokenToEveryRepositoryCall()
    {
        SetupValidData();
        using var source = new CancellationTokenSource();

        await CreateService().CreateOrderAsync(ValidRequest(), source.Token);

        // Matching source.Token exactly fails if any other token is passed.
        _repository.Verify(
            r => r.GetCustomerByIdAsync(1, source.Token), Times.Once);
        _repository.Verify(
            r => r.GetProductsByIdsAsync(
                It.IsAny<List<int>>(), source.Token),
            Times.Once);
        _repository.Verify(
            r => r.SaveOrderAsync(It.IsAny<Order>(), source.Token),
            Times.Once);
    }

    // Each attempt must load the customer and products again.
    [Theory]
    [InlineData(2, true)]
    [InlineData(3, false)]
    public async Task CreateOrderAsync_SaveConflicts_AreRetriedTwice(
        int conflicts, bool succeeds)
    {
        SetupValidData();
        var saves = 0;
        _repository
            .Setup(r => r.SaveOrderAsync(
                It.IsAny<Order>(), It.IsAny<CancellationToken>()))
            .Returns(() => ++saves <= conflicts
                ? Task.FromException(
                    new OrderConcurrencyException(new Exception()))
                : Task.CompletedTask);

        var create = () => CreateService().CreateOrderAsync(
            ValidRequest(quantity: 1), CancellationToken.None);

        if (succeeds)
            Assert.True((await create()).Success);
        else
            await Assert.ThrowsAsync<OrderConcurrencyException>(create);

        _repository.Verify(
            r => r.GetCustomerByIdAsync(1, It.IsAny<CancellationToken>()),
            Times.Exactly(3));
        _repository.Verify(
            r => r.GetProductsByIdsAsync(
                It.IsAny<List<int>>(), It.IsAny<CancellationToken>()),
            Times.Exactly(3));
    }
}
