using OrderRefactoring_1.DTOs;
using OrderRefactoring_1.Exceptions;
using OrderRefactoring_1.Services;

namespace OrderRefactoring_1.Tests.UnitTests;

public class OrderRequestValidatorTests
{
    private readonly OrderRequestValidator _validator = new();

    private static CreateOrderRequest ValidRequest() => new()
    {
        CustomerId = 1,
        ShippingAddress = "Pune, Maharashtra",
        Items = [new CreateOrderLine { ProductId = 1, Quantity = 1 }]
    };

    private void AssertRejected(CreateOrderRequest request, string message)
    {
        var exception = Assert.Throws<OrderValidationException>(
            () => _validator.Validate(request));
        Assert.Equal(message, exception.Message);
    }

    [Fact]
    public void Validate_ValidRequest_DoesNotThrow() =>
        _validator.Validate(ValidRequest());

    [Fact]
    public void Validate_NullRequest_Throws() =>
        AssertRejected(null!, "Request is required.");

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Validate_InvalidCustomerId_Throws(int customerId)
    {
        var request = ValidRequest();
        request.CustomerId = customerId;

        AssertRejected(request, "Customer id is required.");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Validate_NoItems_Throws(bool useNull)
    {
        var request = ValidRequest();
        request.Items = useNull ? null : [];

        AssertRejected(request, "At least one item must be supplied.");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public void Validate_MissingAddress_Throws(string? address)
    {
        var request = ValidRequest();
        request.ShippingAddress = address;

        AssertRejected(request, "Shipping address is required.");
    }

    // Surrounding spaces do not count towards the 8-250 character limit.
    [Theory]
    [InlineData(7, "Shipping address is too short.")]
    [InlineData(8, null)]
    [InlineData(250, null)]
    [InlineData(251, "Shipping address is too long.")]
    public void Validate_AddressLength_IsLimited(
        int length, string? expectedMessage)
    {
        var request = ValidRequest();
        request.ShippingAddress = $"  {new string('a', length)}  ";

        if (expectedMessage == null)
            _validator.Validate(request);
        else
            AssertRejected(request, expectedMessage);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    [InlineData(1, -1)]
    public void Validate_InvalidLine_Throws(int productId, int quantity)
    {
        var request = ValidRequest();
        request.Items!.Add(new CreateOrderLine
        {
            ProductId = productId,
            Quantity = quantity
        });

        AssertRejected(request, "Product ID and quantity must be valid.");
    }

    [Fact]
    public void Validate_NullLine_Throws()
    {
        var request = ValidRequest();
        request.Items!.Add(null!);

        AssertRejected(request, "Product ID and quantity must be valid.");
    }
}
