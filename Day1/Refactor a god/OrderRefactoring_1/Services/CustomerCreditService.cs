using OrderRefactoring_1.Exceptions;
using OrderRefactoring_1.Models;

namespace OrderRefactoring_1.Services
{
    public class CustomerCreditService : ICustomerCreditService
    {
        public void EnsureCanOrder(Customer customer)
        {
            if (!customer.IsActive)
                throw new OrderRuleException(
                    "Customer account is inactive.");

            if (string.IsNullOrWhiteSpace(customer.Email))
                throw new OrderValidationException(
                    "Customer email is missing.");

            if (customer.CurrentBalance > customer.CreditLimit)
                throw new OrderRuleException(
                    "Customer credit limit exceeded.");
        }

        public void Charge(Customer customer, decimal amount)
        {
            var availableCredit =
                customer.CreditLimit - customer.CurrentBalance;

            if (amount > availableCredit)
                throw new OrderRuleException(
                    "Order exceeds available customer credit.");

            customer.CurrentBalance += amount;
        }
    }
}
