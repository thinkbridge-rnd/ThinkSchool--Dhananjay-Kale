
using OrderRefactoring_1.DTOs;
using OrderRefactoring_1.Exceptions;
using OrderRefactoring_1.Models;
using OrderRefactoring_1.Repositories;

namespace OrderRefactoring_1.Services
{
    public class OrderService : IOrderService
    {
        private readonly IOrderRepository _repository;
        private readonly ILogger<OrderService> _logger;

        private const decimal TaxRate = 0.18m;
        private const decimal ExpressShipping = 199m;
        private const decimal StandardShipping = 79m;
        private const decimal FreeShippingLimit = 2000m;
        private const decimal MaximumOrderAmount = 1000000m;
        private const decimal Save10Rate = 0.10m;
        private const decimal Save5Rate = 0.05m;
        private const decimal WelcomeDiscount = 100m;
        private const int MinimumAddressLength = 8;
        private const int MaximumAddressLength = 250;

        public OrderService(
            IOrderRepository repository,
            ILogger<OrderService> logger)
        {
            _repository = repository;
            _logger = logger;
        }

        public async Task<CreateOrderResponse> CreateOrderAsync(
            CreateOrderRequest request,
            CancellationToken cancellationToken)
        {
            // 1. Validate request
            if (request == null)
                throw new OrderValidationException("Request is required.");

            if (request.CustomerId <= 0)
                throw new OrderValidationException(
                    "Customer id is required.");

            if (request.Items == null || request.Items.Count == 0)
                throw new OrderValidationException(
                    "At least one item must be supplied.");

            if (string.IsNullOrWhiteSpace(request.ShippingAddress))
                throw new OrderValidationException(
                    "Shipping address is required.");

            var shipTo = request.ShippingAddress.Trim();

            if (shipTo.Length < MinimumAddressLength)
                throw new OrderValidationException(
                    "Shipping address is too short.");

            if (shipTo.Length > MaximumAddressLength)
                throw new OrderValidationException(
                    "Shipping address is too long.");

            if (request.Items.Any(x =>
                x == null || x.ProductId <= 0 || x.Quantity <= 0))
            {
                throw new OrderValidationException(
                    "Product ID and quantity must be valid.");
            }

            cancellationToken.ThrowIfCancellationRequested();

            // 2. Get customer
            var customer = await _repository.GetCustomerByIdAsync(
                request.CustomerId,
                cancellationToken);

            if (customer == null)
                throw new OrderNotFoundException(
                    "Customer was not found.");

            if (!customer.IsActive)
                throw new OrderRuleException(
                    "Customer account is inactive.");

            // Corrected null-safe email validation
            if (string.IsNullOrWhiteSpace(customer.Email))
                throw new OrderValidationException(
                    "Customer email is missing.");

            if (customer.CurrentBalance > customer.CreditLimit)
                throw new OrderRuleException(
                    "Customer credit limit exceeded.");

            // 3. Combine duplicate product requests
            var requestedItems = request.Items
                .GroupBy(x => x.ProductId)
                .Select(g => new
                {
                    ProductId = g.Key,
                    // long prevents overflow when duplicate lines are combined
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
                throw new OrderNotFoundException(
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
                    throw new OrderRuleException(
                        product.Name + " is currently unavailable.");

                // Fixed off-by-one bug
                if (line.Quantity > product.StockQuantity)
                    throw new OrderRuleException(
                        "Not enough stock for " + product.Name + ".");

                if (product.Price <= 0)
                    throw new OrderRuleException(
                        "Product price is not configured for " +
                        product.Name + ".");

                // Safe cast: quantity is not greater than the int stock value
                int quantity = (int)line.Quantity;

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
                throw new OrderValidationException(
                    "Order amount must be positive.");

            if (subTotal > MaximumOrderAmount)
                throw new OrderValidationException(
                    "Order amount is above the allowed limit.");

            // 7. Calculate coupon discount
            decimal discountAmount = 0;
            var warnings = new List<string>();

            if (!string.IsNullOrWhiteSpace(request.CouponCode))
            {
                var coupon = request.CouponCode.Trim().ToUpperInvariant();

                switch (coupon)
                {
                    case "SAVE10":
                        discountAmount = subTotal * Save10Rate;
                        break;

                    case "SAVE5":
                        discountAmount = subTotal * Save5Rate;
                        break;

                    case "WELCOME":
                        if (customer.CurrentBalance == 0)
                            discountAmount = WelcomeDiscount;
                        break;

                    default:
                        warnings.Add("Coupon code is not valid.");
                        break;
                }
            }

            discountAmount = Math.Clamp(
                discountAmount, 0, subTotal);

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
                throw new OrderRuleException(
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
    }
}
