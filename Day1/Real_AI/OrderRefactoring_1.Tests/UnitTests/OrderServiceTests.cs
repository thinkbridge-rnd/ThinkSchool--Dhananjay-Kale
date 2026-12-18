
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using OrderRefactoring_1.DTOs;
using OrderRefactoring_1.Models;
using OrderRefactoring_1.Repositories;
using OrderRefactoring_1.Services;
using OrderRefactoring_1.Services.Discounts;

namespace OrderRefactoring_1.Tests.UnitTests;

public class OrderServiceTests
{
    private const string InvalidItemMessage =
        "Product ID and quantity must be valid.";

    private readonly Mock<IOrderRepository> _repository = new();

    private OrderService CreateService()
    {
        return CreateService(
            new Save10DiscountStrategy(),
            new Save5DiscountStrategy(),
            new WelcomeDiscountStrategy());
    }

    private OrderService CreateService(
        params IDiscountStrategy[] strategies)
    {
        return new OrderService(
            _repository.Object,
            NullLogger<OrderService>.Instance,
            strategies);
    }

    private void SetupValidData(
        decimal creditLimit = 500000,
        int stock = 10,
        decimal currentBalance = 0)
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
                CurrentBalance = currentBalance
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

        _repository.Verify(
            r => r.SaveOrderAsync(
                It.IsAny<Order>(),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Theory]
    [InlineData("SAVE10", 10000)]
    [InlineData(" save10 ", 10000)]
    [InlineData("SAVE5", 5000)]
    [InlineData("WELCOME", 100)]
    public async Task CreateOrderAsync_ValidCoupon_AppliesDiscount(
        string couponCode,
        decimal expectedDiscount)
    {
        SetupValidData();

        var request = ValidRequest();
        request.CouponCode = couponCode;

        var result = await CreateService().CreateOrderAsync(
            request,
            CancellationToken.None);

        Assert.Equal(expectedDiscount, result.Discount);
        Assert.Equal("Order created successfully.", result.Message);
    }

    [Fact]
    public async Task CreateOrderAsync_WelcomeCouponWithPositiveBalance_NoDiscount()
    {
        SetupValidData(currentBalance: 1000);

        var request = ValidRequest();
        request.CouponCode = "WELCOME";

        var result = await CreateService().CreateOrderAsync(
            request,
            CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(0m, result.Discount);
        Assert.Equal("Order created successfully.", result.Message);
    }

    [Fact]
    public async Task CreateOrderAsync_UnknownCoupon_NoDiscountWithWarning()
    {
        SetupValidData();

        var request = ValidRequest();
        request.CouponCode = "BOGUS";

        var result = await CreateService().CreateOrderAsync(
            request,
            CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(0m, result.Discount);
        Assert.Equal(
            "Order created successfully. Some optional information was ignored.",
            result.Message);
    }

    // A strategy OrderService has never seen is applied without changing
    // the service, and its result is kept between 0 and the subtotal.
    [Theory]
    [InlineData(2500, 2500)]
    [InlineData(150000, 100000)]
    [InlineData(-500, 0)]
    public async Task CreateOrderAsync_NewStrategy_AppliesDiscountWithinLimits(
        decimal strategyDiscount,
        decimal expectedDiscount)
    {
        SetupValidData();

        var strategy = new Mock<IDiscountStrategy>();
        strategy.Setup(s => s.CouponCode).Returns("NEWCODE");
        strategy
            .Setup(s => s.CalculateDiscount(100000m, 0m))
            .Returns(strategyDiscount);

        var request = ValidRequest();
        request.CouponCode = "NEWCODE";

        var result = await CreateService(strategy.Object)
            .CreateOrderAsync(request, CancellationToken.None);

        Assert.Equal(expectedDiscount, result.Discount);
        Assert.Equal(
            (100000m - expectedDiscount) * 1.18m,
            result.GrandTotal);
    }

    [Fact]
    public async Task CreateOrderAsync_QuantityExceedsStock_ThrowsException()
    {
        SetupValidData(stock: 10);

        var service = CreateService();

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.CreateOrderAsync(
                ValidRequest(quantity: 11),
                CancellationToken.None));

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

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.CreateOrderAsync(
                ValidRequest(quantity: 2),
                CancellationToken.None));

        _repository.Verify(
            r => r.SaveOrderAsync(
                It.IsAny<Order>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    // Test: validation rejects orders with negative quantity
    [Fact]
    public async Task CreateOrderAsync_NegativeQuantity_ThrowsException()
    {
        SetupValidData();

        var service = CreateService();

        var exception = await Assert.ThrowsAsync<ArgumentException>(
            () => service.CreateOrderAsync(
                ValidRequest(quantity: -1),
                CancellationToken.None));

        Assert.Equal(InvalidItemMessage, exception.Message);

        _repository.Verify(
            r => r.SaveOrderAsync(
                It.IsAny<Order>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    // Test: validation rejects orders with zero quantity
    [Fact]
    public async Task CreateOrderAsync_ZeroQuantity_ThrowsException()
    {
        SetupValidData();

        var service = CreateService();

        var exception = await Assert.ThrowsAsync<ArgumentException>(
            () => service.CreateOrderAsync(
                ValidRequest(quantity: 0),
                CancellationToken.None));

        Assert.Equal(InvalidItemMessage, exception.Message);

        _repository.Verify(
            r => r.SaveOrderAsync(
                It.IsAny<Order>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    // Test: validation rejects orders with invalid product ID
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task CreateOrderAsync_InvalidProductId_ThrowsException(
        int productId)
    {
        SetupValidData();

        var service = CreateService();
        var request = ValidRequest();
        request.Items![0].ProductId = productId;

        var exception = await Assert.ThrowsAsync<ArgumentException>(
            () => service.CreateOrderAsync(
                request,
                CancellationToken.None));

        Assert.Equal(InvalidItemMessage, exception.Message);

        _repository.Verify(
            r => r.SaveOrderAsync(
                It.IsAny<Order>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task CreateOrderAsync_NullItem_ThrowsValidationException()
    {
        SetupValidData();

        var request = ValidRequest();
        request.Items!.Add(null!);

        var exception = await Assert.ThrowsAsync<ArgumentException>(
            () => CreateService().CreateOrderAsync(
                request,
                CancellationToken.None));

        Assert.Equal(InvalidItemMessage, exception.Message);

        _repository.Verify(
            r => r.SaveOrderAsync(
                It.IsAny<Order>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    // Duplicate lines are combined, so their total can exceed int range.
    [Fact]
    public async Task CreateOrderAsync_CombinedQuantityOverflowsInt_ThrowsStockException()
    {
        SetupValidData();

        var request = ValidRequest(quantity: int.MaxValue);
        request.Items!.Add(new CreateOrderLine
        {
            ProductId = 1,
            Quantity = int.MaxValue
        });

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => CreateService().CreateOrderAsync(
                request,
                CancellationToken.None));

        Assert.Equal("Not enough stock for Laptop.", exception.Message);

        _repository.Verify(
            r => r.SaveOrderAsync(
                It.IsAny<Order>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }
}
