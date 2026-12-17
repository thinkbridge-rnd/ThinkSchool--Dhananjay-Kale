
using Microsoft.EntityFrameworkCore;
using OrderRefactoring_1.Data;
using OrderRefactoring_1.Exceptions;
using OrderRefactoring_1.Models;

namespace OrderRefactoring_1.Repositories
{
    public class OrderRepository : IOrderRepository
    {
        private readonly ApplicationDbContext _db;

        public OrderRepository(ApplicationDbContext db)
        {
            _db = db;
        }

        public async Task<Customer?> GetCustomerByIdAsync(
            int customerId,
            CancellationToken cancellationToken)
        {
            return await _db.Customers
                .FirstOrDefaultAsync(
                    c => c.Id == customerId,
                    cancellationToken);
        }

        public async Task<List<Product>> GetProductsByIdsAsync(
            List<int> productIds,
            CancellationToken cancellationToken)
        {
            return await _db.Products
                .Where(p => productIds.Contains(p.Id))
                .ToListAsync(cancellationToken);
        }

        public async Task SaveOrderAsync(
            Order order,
            CancellationToken cancellationToken)
        {
            await _db.Orders.AddAsync(order, cancellationToken);

            try
            {
                // Saves the order, product stock changes and customer
                // balance changes together in one transaction.
                await _db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException ex)
            {
                // Forget the outdated data, so a retry reads current values.
                _db.ChangeTracker.Clear();

                throw new OrderConcurrencyException(ex);
            }
        }
    }
}
