using OrderRefactoring_1.Models;

namespace OrderRefactoring_1.Services
{
    public interface ICustomerCreditService
    {
        /// <summary>Checks that the customer may place orders at all.</summary>
        void EnsureCanOrder(Customer customer);

        /// <summary>
        /// Adds the amount to the customer's balance, or throws
        /// OrderRuleException when it exceeds the available credit.
        /// </summary>
        void Charge(Customer customer, decimal amount);
    }
}
