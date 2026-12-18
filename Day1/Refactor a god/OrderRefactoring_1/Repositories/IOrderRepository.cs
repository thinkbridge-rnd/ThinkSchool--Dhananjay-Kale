
using OrderRefactoring_1.Models;

namespace OrderRefactoring_1.Repositories
{
    public interface IOrderRepository
    {
        Task<Customer?> GetCustomerByIdAsync(
            int customerId,
            CancellationToken cancellationToken);

        Task<List<Product>> GetProductsByIdsAsync(
            List<int> productIds,
            CancellationToken cancellationToken);

        /// <summary>
        /// Saves the order with its stock and balance changes, all or nothing.
        /// Throws OrderConcurrencyException when another order changed the
        /// same stock or balance first. The data must then be loaded again.
        /// </summary>
        Task SaveOrderAsync(
            Order order,
            CancellationToken cancellationToken);
    }
}
