using OrderRefactoring_1.Exceptions;
using OrderRefactoring_1.Models;
using OrderRefactoring_1.Services;

namespace OrderRefactoring_1.Tests.UnitTests;

public class CustomerCreditServiceTests
{
    private readonly CustomerCreditService _service = new();

    private static Customer CreateCustomer(
        decimal balance = 400m, decimal limit = 1000m) => new()
    {
        Id = 1,
        Email = "customer@example.com",
        IsActive = true,
        CreditLimit = limit,
        CurrentBalance = balance
    };

    [Fact]
    public void EnsureCanOrder_BalanceAtLimit_DoesNotThrow() =>
        _service.EnsureCanOrder(CreateCustomer(balance: 1000m));

    [Fact]
    public void EnsureCanOrder_InactiveCustomer_Throws()
    {
        var customer = CreateCustomer();
        customer.IsActive = false;

        var exception = Assert.Throws<OrderRuleException>(
            () => _service.EnsureCanOrder(customer));
        Assert.Equal("Customer account is inactive.", exception.Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public void EnsureCanOrder_MissingEmail_Throws(string? email)
    {
        var customer = CreateCustomer();
        customer.Email = email!;

        var exception = Assert.Throws<OrderValidationException>(
            () => _service.EnsureCanOrder(customer));
        Assert.Equal("Customer email is missing.", exception.Message);
    }

    [Fact]
    public void EnsureCanOrder_BalanceAboveLimit_Throws()
    {
        var exception = Assert.Throws<OrderRuleException>(
            () => _service.EnsureCanOrder(CreateCustomer(balance: 1001m)));
        Assert.Equal("Customer credit limit exceeded.", exception.Message);
    }

    [Fact]
    public void Charge_ExactlyAvailableCredit_UpdatesBalance()
    {
        var customer = CreateCustomer();

        _service.Charge(customer, 600m);

        Assert.Equal(1000m, customer.CurrentBalance);
    }

    [Fact]
    public void Charge_AboveAvailableCredit_ThrowsAndKeepsBalance()
    {
        var customer = CreateCustomer();

        var exception = Assert.Throws<OrderRuleException>(
            () => _service.Charge(customer, 600.01m));

        Assert.Equal(
            "Order exceeds available customer credit.", exception.Message);
        Assert.Equal(400m, customer.CurrentBalance);
    }
}
