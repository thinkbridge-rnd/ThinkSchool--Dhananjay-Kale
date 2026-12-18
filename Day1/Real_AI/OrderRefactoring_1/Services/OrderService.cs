
using OrderRefactoring_1.DTOs;
using OrderRefactoring_1.Models;
using OrderRefactoring_1.Repositories;
using OrderRefactoring_1.Services.Discounts;

namespace OrderRefactoring_1.Services
{
    public class OrderService : IOrderService
    {
        private readonly IOrderRepository _repository;
        private readonly ILogger<OrderService> _logger;
        private readonly IEnumerable<IDiscountStrategy> _discountStrategies;

        private const decimal TaxRate = 0.18m;
        private const decimal ExpressShipping = 199m;
        private const decimal StandardShipping = 79m;
        private const decimal FreeShippingLimit = 2000m;
        private const decimal MaximumOrderAmount = 1000000m;

        // Discount strategies are supplied by DI; register new
        // IDiscountStrategy implementations in Program.cs.
        public OrderService(
            IOrderRepository repository,
            ILogger<OrderService> logger,
            IEnumerable<IDiscountStrategy> discountStrategies)
        {
            _repository = repository;
            _logger = logger;
            _discountStrategies = discountStrategies;
        }

        public async Task<CreateOrderResponse> CreateOrderAsync(
            CreateOrderRequest request,
            CancellationToken cancellationToken)
        {
            // 1. Validate request
            if (request == null)
                throw new ArgumentException("Request is required.");

            if (request.CustomerId <= 0)
                throw new ArgumentException(
                    "Customer id is required.");

            if (request.Items == null || request.Items.Count == 0)
                throw new ArgumentException(
                    "At least one item must be supplied.");

            if (string.IsNullOrWhiteSpace(request.ShippingAddress))
                throw new ArgumentException(
                    "Shipping address is required.");

            var shipTo = request.ShippingAddress.Trim();

            if (shipTo.Length < 8)
                throw new ArgumentException(
                    "Shipping address is too short.");

            if (shipTo.Length > 250)
                throw new ArgumentException(
                    "Shipping address is too long.");

            if (request.Items.Any(x =>
                x is null || x.ProductId <= 0 || x.Quantity <= 0))
            {
                throw new ArgumentException(
                    "Product ID and quantity must be valid.");
            }

            cancellationToken.ThrowIfCancellationRequested();

            // 2. Get customer
            var customer = await _repository.GetCustomerByIdAsync(
                request.CustomerId,
                cancellationToken);

            if (customer == null)
                throw new KeyNotFoundException(
                    "Customer was not found.");

            if (!customer.IsActive)
                throw new InvalidOperationException(
                    "Customer account is inactive.");

            // Corrected null-safe email validation
            if (string.IsNullOrWhiteSpace(customer.Email))
                throw new ArgumentException(
                    "Customer email is missing.");

            if (customer.CurrentBalance > customer.CreditLimit)
                throw new InvalidOperationException(
                    "Customer credit limit exceeded.");

            // 3. Combine duplicate product requests. Summed as long so
            // a huge total fails the stock check instead of overflowing.
            var requestedItems = request.Items
                .GroupBy(x => x.ProductId)
                .Select(g => new
                {
                    ProductId = g.Key,
                    Quantity = g.Sum(x => (long)x.Quantity)
                })
                .ToList();

            var productIds = requestedItems
                .Select(x => x.ProductId)
                .ToList();

            // 4. Fetch all products in one query
            var products = await _repository.GetProductsByIdsAsync(
                productIds,
                cancellationToken);

            var productLookup = products.ToDictionary(x => x.Id);

            if (productLookup.Count != productIds.Count)
                throw new KeyNotFoundException(
                    "One or more products do not exist.");

            decimal subTotal = 0;
            int itemCount = 0;

            var orderItems = new List<OrderItem>();
            var productNames = new List<string>();

            // 5. Validate products and calculate subtotal
            foreach (var line in requestedItems)
            {
                var product = productLookup[line.ProductId];

                if (!product.IsAvailable)
                    throw new InvalidOperationException(
                        product.Name + " is currently unavailable.");

                // Fixed off-by-one bug
                if (line.Quantity > product.StockQuantity)
                    throw new InvalidOperationException(
                        "Not enough stock for " + product.Name + ".");

                if (product.Price <= 0)
                    throw new InvalidOperationException(
                        "Product price is not configured for " +
                        product.Name + ".");

                // Safe cast: quantity is at most StockQuantity here
                var quantity = (int)line.Quantity;

                decimal lineTotal = product.Price * quantity;

                subTotal += lineTotal;
                itemCount += quantity;

                orderItems.Add(new OrderItem
                {
                    ProductId = product.Id,
                    Product = product,
                    Quantity = quantity,
                    UnitPrice = product.Price,
                    LineTotal = lineTotal
                });

                productNames.Add(product.Name);

                // Update tracked product stock
                product.StockQuantity -= quantity;
            }

            // 6. Validate order amount
            if (subTotal <= 0)
                throw new ArgumentException(
                    "Order amount must be positive.");

            if (subTotal > MaximumOrderAmount)
                throw new ArgumentException(
                    "Order amount is above the allowed limit.");

            // 7. Calculate coupon discount
            var warnings = new List<string>();

            decimal discountAmount = CalculateDiscount(
                request.CouponCode,
                subTotal,
                customer.CurrentBalance,
                warnings);

            // 8. Calculate tax
            decimal taxableAmount = subTotal - discountAmount;

            decimal taxAmount = taxableAmount * TaxRate;

            // 9. Calculate shipping
            decimal shipping;

            if (request.ExpressDelivery)
            {
                shipping = ExpressShipping;
            }
            else if (subTotal >= FreeShippingLimit)
            {
                shipping = 0;
            }
            else
            {
                shipping = StandardShipping;
            }

            // 10. Calculate final total
            decimal total = taxableAmount + taxAmount + shipping;

            // 11. Check available customer credit
            decimal availableCredit =
                customer.CreditLimit - customer.CurrentBalance;

            if (total > availableCredit)
            {
                throw new InvalidOperationException(
                    "Order exceeds available customer credit.");
            }

            // 12. Create order
            var now = DateTime.UtcNow;

            var order = new Order
            {
                CustomerId = customer.Id,
                Customer = customer,
                CreatedOn = now,
                Status = "Pending",
                ShippingAddress = shipTo,
                SubTotal = subTotal,
                Discount = discountAmount,
                Tax = taxAmount,
                ShippingCharge = shipping,
                GrandTotal = total,
                Notes = request.Notes ?? "",
                Items = orderItems
            };

            // 13. Update customer balance
            customer.CurrentBalance += total;

            // 14. Save all changes together
            await _repository.SaveOrderAsync(
                order,
                cancellationToken);

            // 15. Log successful order
            _logger.LogInformation(
                "Order {OrderId} created for customer {CustomerId}",
                order.Id,
                customer.Id);

            // 16. Return strongly typed response
            return new CreateOrderResponse
            {
                Success = true,

                Message = warnings.Count > 0
                    ? "Order created successfully. Some optional information was ignored."
                    : "Order created successfully.",

                OrderId = order.Id,
                CustomerId = customer.Id,
                CustomerName = customer.Name,
                CreatedOn = order.CreatedOn,
                Status = order.Status,
                ShippingAddress = order.ShippingAddress,

                Items = orderItems.Select(item =>
                    new OrderItemResponse
                    {
                        ProductId = item.ProductId,
                        ProductName = item.Product?.Name ?? "Unknown",
                        Quantity = item.Quantity,
                        UnitPrice = item.UnitPrice,
                        LineTotal = item.LineTotal
                    }).ToList(),

                ItemCount = itemCount,
                ProductNames = productNames,

                SubTotal = subTotal,
                Discount = discountAmount,
                Tax = taxAmount,
                Shipping = shipping,
                GrandTotal = total
            };
        }

        // Finds the strategy for the coupon and keeps its discount
        // between 0 and the subtotal, whatever the strategy returns.
        private decimal CalculateDiscount(
            string? couponCode,
            decimal subTotal,
            decimal customerCurrentBalance,
            List<string> warnings)
        {
            if (string.IsNullOrWhiteSpace(couponCode))
                return 0;

            var coupon = couponCode.Trim();

            var strategy = _discountStrategies.FirstOrDefault(s =>
                string.Equals(
                    s.CouponCode,
                    coupon,
                    StringComparison.OrdinalIgnoreCase));

            if (strategy == null)
            {
                warnings.Add("Coupon code is not valid.");
                return 0;
            }

            var discount = strategy.CalculateDiscount(
                subTotal,
                customerCurrentBalance);

            return Math.Clamp(discount, 0, subTotal);
        }
    }
}
