using OrderRefactoring_1.DTOs;
using OrderRefactoring_1.Exceptions;
using OrderRefactoring_1.Models;
using OrderRefactoring_1.Services;

namespace OrderRefactoring_1.Tests.UnitTests;

public class InventoryServiceTests
{
    private readonly InventoryService _service = new();

    private static Product CreateProduct(int id = 1) => new()
    {
        Id = id,
        Name = "Keyboard",
        Price = 1000m,
        StockQuantity = 10,
        IsAvailable = true
    };

    [Fact]
    public void CombineLines_DuplicateProducts_AreAddedWithoutOverflow()
    {
        var result = _service.CombineLines(
        [
            new CreateOrderLine { ProductId = 1, Quantity = int.MaxValue },
            new CreateOrderLine { ProductId = 2, Quantity = 3 },
            new CreateOrderLine { ProductId = 1, Quantity = 1 }
        ]);

        Assert.Equal(
            [
                new RequestedProduct(1, int.MaxValue + 1L),
                new RequestedProduct(2, 3)
            ],
            result);
    }

    [Fact]
    public void CreateOrderItems_WholeStock_CreatesItemAndKeepsStock()
    {
        var product = CreateProduct();

        var item = Assert.Single(_service.CreateOrderItems(
            [new RequestedProduct(1, 10)], [product]));

        Assert.Equal(1, item.ProductId);
        Assert.Equal(10, item.Quantity);
        Assert.Equal(1000m, item.UnitPrice);
        Assert.Equal(10000m, item.LineTotal);
        Assert.Equal(10, product.StockQuantity);
    }

    [Fact]
    public void CreateOrderItems_UnknownProduct_Throws()
    {
        var exception = Assert.Throws<OrderNotFoundException>(
            () => _service.CreateOrderItems(
                [new RequestedProduct(1, 1), new RequestedProduct(2, 1)],
                [CreateProduct()]));
        Assert.Equal(
            "One or more products do not exist.", exception.Message);
    }

    [Fact]
    public void CreateOrderItems_OneMoreThanStock_Throws() =>
        AssertRejected(
            CreateProduct(), quantity: 11, "Not enough stock for Keyboard.");

    [Fact]
    public void CreateOrderItems_UnavailableProduct_Throws()
    {
        var product = CreateProduct();
        product.IsAvailable = false;

        AssertRejected(
            product, quantity: 1, "Keyboard is currently unavailable.");
    }

    [Fact]
    public void CreateOrderItems_ProductWithoutPrice_Throws()
    {
        var product = CreateProduct();
        product.Price = 0;

        AssertRejected(
            product,
            quantity: 1,
            "Product price is not configured for Keyboard.");
    }

    [Fact]
    public void ReserveStock_ReducesEachProduct()
    {
        var first = CreateProduct(1);
        var second = CreateProduct(2);

        _service.ReserveStock(
        [
            new OrderItem { Product = first, Quantity = 4 },
            new OrderItem { Product = second, Quantity = 10 }
        ]);

        Assert.Equal(6, first.StockQuantity);
        Assert.Equal(0, second.StockQuantity);
    }

    private void AssertRejected(Product product, int quantity, string message)
    {
        var exception = Assert.Throws<OrderRuleException>(
            () => _service.CreateOrderItems(
                [new RequestedProduct(1, quantity)], [product]));
        Assert.Equal(message, exception.Message);
    }
}
