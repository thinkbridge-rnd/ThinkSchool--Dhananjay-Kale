using OrderRefactoring_1.Exceptions;
using OrderRefactoring_1.Services;

namespace OrderRefactoring_1.Tests.UnitTests;

public class OrderPricingCalculatorTests
{
    private readonly OrderPricingCalculator _calculator = new();

    [Theory]
    [InlineData(null, 0, 0, false)]
    [InlineData("  ", 0, 0, false)]
    [InlineData("SAVE10", 0, 100, false)]
    [InlineData(" save5 ", 0, 50, false)]
    [InlineData("WELCOME", 0, 100, false)]
    [InlineData("WELCOME", 1, 0, false)] // only for a zero balance
    [InlineData("UNKNOWN", 0, 0, true)]
    public void Calculate_Coupon_SetsDiscount(
        string? coupon, int balance, int expectedDiscount, bool isUnknown)
    {
        var result = _calculator.Calculate(1000m, coupon, false, balance);

        Assert.Equal(expectedDiscount, result.Discount);
        Assert.Equal(isUnknown, result.IsCouponUnknown);
    }

    [Fact]
    public void Calculate_DiscountAboveSubTotal_IsLimitedToSubTotal()
    {
        var result = _calculator.Calculate(60m, "WELCOME", false, 0m);

        Assert.Equal(60m, result.Discount);
        Assert.Equal(0m, result.Tax);
        Assert.Equal(79m, result.GrandTotal);
    }

    [Theory]
    [InlineData(1999, false, 79)]
    [InlineData(2000, false, 0)]
    [InlineData(1999, true, 199)]
    [InlineData(2000, true, 199)]
    public void Calculate_Shipping_DependsOnAmountAndDelivery(
        int subTotal, bool express, int expectedShipping)
    {
        var result = _calculator.Calculate(subTotal, null, express, 0m);

        Assert.Equal(expectedShipping, result.Shipping);
    }

    [Fact]
    public void Calculate_Total_TaxesTheDiscountedAmount()
    {
        var result = _calculator.Calculate(1000m, "SAVE10", true, 0m);

        Assert.Equal(1000m, result.SubTotal);
        Assert.Equal(162m, result.Tax); // 18% of 900
        Assert.Equal(1261m, result.GrandTotal); // 900 + 162 + 199
    }

    [Theory]
    [InlineData(0, "Order amount must be positive.")]
    [InlineData(1000001, "Order amount is above the allowed limit.")]
    public void Calculate_AmountOutOfRange_Throws(
        int subTotal, string expectedMessage)
    {
        var exception = Assert.Throws<OrderValidationException>(
            () => _calculator.Calculate(subTotal, null, false, 0m));
        Assert.Equal(expectedMessage, exception.Message);
    }

    [Fact]
    public void Calculate_MaximumAmount_IsAccepted() =>
        Assert.Equal(
            1000000m,
            _calculator.Calculate(1000000m, null, false, 0m).SubTotal);
}
