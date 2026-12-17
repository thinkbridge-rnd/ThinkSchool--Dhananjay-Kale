using OrderRefactoring_1.DTOs;
using OrderRefactoring_1.Models;

namespace OrderRefactoring_1.Services
{
    /// <summary>
    /// Total quantity requested for one product. It is a long so that
    /// combining duplicate lines cannot overflow.
    /// </summary>
    public record RequestedProduct(int ProductId, long Quantity);

    public interface IInventoryService
    {
        /// <summary>Merges lines that request the same product.</summary>
        List<RequestedProduct> CombineLines(
            IEnumerable<CreateOrderLine> lines);

        /// <summary>
        /// Checks existence, availability, stock and price, then creates the
        /// order items. It does not change any stock.
        /// </summary>
        List<OrderItem> CreateOrderItems(
            IReadOnlyCollection<RequestedProduct> requested,
            IEnumerable<Product> products);

        /// <summary>Takes the ordered quantities out of stock.</summary>
        void ReserveStock(IEnumerable<OrderItem> items);
    }
}
