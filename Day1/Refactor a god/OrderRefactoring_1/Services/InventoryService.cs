using OrderRefactoring_1.DTOs;
using OrderRefactoring_1.Exceptions;
using OrderRefactoring_1.Models;

namespace OrderRefactoring_1.Services
{
    public class InventoryService : IInventoryService
    {
        public List<RequestedProduct> CombineLines(
            IEnumerable<CreateOrderLine> lines)
        {
            return lines
                .GroupBy(x => x.ProductId)
                .Select(g => new RequestedProduct(
                    g.Key,
                    g.Sum(x => (long)x.Quantity)))
                .ToList();
        }

        public List<OrderItem> CreateOrderItems(
            IReadOnlyCollection<RequestedProduct> requested,
            IEnumerable<Product> products)
        {
            var productLookup = products.ToDictionary(x => x.Id);

            if (requested.Any(x => !productLookup.ContainsKey(x.ProductId)))
                throw new OrderNotFoundException(
                    "One or more products do not exist.");

            return requested
                .Select(x => CreateOrderItem(x, productLookup[x.ProductId]))
                .ToList();
        }

        public void ReserveStock(IEnumerable<OrderItem> items)
        {
            foreach (var item in items)
                item.Product!.StockQuantity -= item.Quantity;
        }

        private static OrderItem CreateOrderItem(
            RequestedProduct requested,
            Product product)
        {
            if (!product.IsAvailable)
                throw new OrderRuleException(
                    product.Name + " is currently unavailable.");

            if (requested.Quantity > product.StockQuantity)
                throw new OrderRuleException(
                    "Not enough stock for " + product.Name + ".");

            if (product.Price <= 0)
                throw new OrderRuleException(
                    "Product price is not configured for " +
                    product.Name + ".");

            // Safe cast: the quantity is not greater than the int stock value
            var quantity = (int)requested.Quantity;

            return new OrderItem
            {
                ProductId = product.Id,
                Product = product,
                Quantity = quantity,
                UnitPrice = product.Price,
                LineTotal = product.Price * quantity
            };
        }
    }
}
