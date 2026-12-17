using OrderRefactoring_1.DTOs;
using OrderRefactoring_1.Exceptions;

namespace OrderRefactoring_1.Services
{
    public class OrderRequestValidator : IOrderRequestValidator
    {
        private const int MinimumAddressLength = 8;
        private const int MaximumAddressLength = 250;

        public void Validate(CreateOrderRequest request)
        {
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

            var addressLength = request.ShippingAddress.Trim().Length;

            if (addressLength < MinimumAddressLength)
                throw new OrderValidationException(
                    "Shipping address is too short.");

            if (addressLength > MaximumAddressLength)
                throw new OrderValidationException(
                    "Shipping address is too long.");

            if (request.Items.Any(x =>
                x == null || x.ProductId <= 0 || x.Quantity <= 0))
            {
                throw new OrderValidationException(
                    "Product ID and quantity must be valid.");
            }
        }
    }
}
