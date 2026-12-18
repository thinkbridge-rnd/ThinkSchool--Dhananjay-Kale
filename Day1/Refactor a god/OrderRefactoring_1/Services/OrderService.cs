using OrderRefactoring_1.DTOs;
using OrderRefactoring_1.Exceptions;
using OrderRefactoring_1.Models;
using OrderRefactoring_1.Repositories;

namespace OrderRefactoring_1.Services
{
    /// <summary>
    /// Coordinates order creation. The rules themselves live in the
    /// validator, credit, inventory and pricing components.
    /// </summary>
    public class OrderService : IOrderService
    {
        private const int MaximumAttempts = 3;

        private readonly IOrderRepository _repository;
        private readonly IOrderRequestValidator _validator;
        private readonly ICustomerCreditService _credit;
        private readonly IInventoryService _inventory;
        private readonly IOrderPricingCalculator _pricing;
        private readonly ILogger<OrderService> _logger;

        public OrderService(
            IOrderRepository repository,
            IOrderRequestValidator validator,
            ICustomerCreditService credit,
            IInventoryService inventory,
            IOrderPricingCalculator pricing,
            ILogger<OrderService> logger)
        {
            _repository = repository;
            _validator = validator;
            _credit = credit;
            _inventory = inventory;
            _pricing = pricing;
            _logger = logger;
        }

        public async Task<CreateOrderResponse> CreateOrderAsync(
            CreateOrderRequest request,
            CancellationToken cancellationToken)
        {
            _validator.Validate(request);

            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    return await PlaceOrderAsync(request, cancellationToken);
                }
                catch (OrderConcurrencyException)
                    when (attempt < MaximumAttempts)
                {
                    _logger.LogInformation(
                        "Order attempt {Attempt} for customer {CustomerId} conflicted with another order. Retrying.",
                        attempt,
                        request.CustomerId);
                }
            }
        }

        /// <summary>
        /// One complete attempt. A retry loads everything again, so stock,
        /// credit and coupon eligibility are rechecked with current data.
        /// </summary>
        private async Task<CreateOrderResponse> PlaceOrderAsync(
            CreateOrderRequest request,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var customer = await _repository.GetCustomerByIdAsync(
                request.CustomerId,
                cancellationToken);

            if (customer == null)
                throw new OrderNotFoundException("Customer was not found.");

            _credit.EnsureCanOrder(customer);

            var requested = _inventory.CombineLines(request.Items!);

            var products = await _repository.GetProductsByIdsAsync(
                requested.Select(x => x.ProductId).ToList(),
                cancellationToken);

            var items = _inventory.CreateOrderItems(requested, products);

            var pricing = _pricing.Calculate(
                items.Sum(x => x.LineTotal),
                request.CouponCode,
                request.ExpressDelivery,
                customer.CurrentBalance);

            _credit.Charge(customer, pricing.GrandTotal);
            _inventory.ReserveStock(items);

            var order = CreateOrder(request, customer, items, pricing);

            // Saves the order, stock and balance in one transaction
            await _repository.SaveOrderAsync(order, cancellationToken);

            _logger.LogInformation(
                "Order {OrderId} created for customer {CustomerId}",
                order.Id,
                customer.Id);

            return OrderResponseMapper.ToResponse(
                order, customer, pricing.IsCouponUnknown);
        }

        private static Order CreateOrder(
            CreateOrderRequest request,
            Customer customer,
            List<OrderItem> items,
            OrderPricing pricing)
        {
            return new Order
            {
                CustomerId = customer.Id,
                Customer = customer,
                CreatedOn = DateTime.UtcNow,
                Status = "Pending",
                ShippingAddress = request.ShippingAddress!.Trim(),
                SubTotal = pricing.SubTotal,
                Discount = pricing.Discount,
                Tax = pricing.Tax,
                ShippingCharge = pricing.Shipping,
                GrandTotal = pricing.GrandTotal,
                Notes = request.Notes ?? "",
                Items = items
            };
        }
    }
}
