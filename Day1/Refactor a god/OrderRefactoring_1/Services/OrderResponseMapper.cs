using OrderRefactoring_1.DTOs;
using OrderRefactoring_1.Models;

namespace OrderRefactoring_1.Services
{
    /// <summary>Converts a saved order into the API response.</summary>
    internal static class OrderResponseMapper
    {
        public static CreateOrderResponse ToResponse(
            Order order,
            Customer customer,
            bool isCouponUnknown)
        {
            return new CreateOrderResponse
            {
                Success = true,

                Message = isCouponUnknown
                    ? "Order created successfully. Some optional information was ignored."
                    : "Order created successfully.",

                OrderId = order.Id,
                CustomerId = customer.Id,
                CustomerName = customer.Name,
                CreatedOn = order.CreatedOn,
                Status = order.Status,
                ShippingAddress = order.ShippingAddress,

                Items = order.Items.Select(item => new OrderItemResponse
                {
                    ProductId = item.ProductId,
                    ProductName = item.Product!.Name,
                    Quantity = item.Quantity,
                    UnitPrice = item.UnitPrice,
                    LineTotal = item.LineTotal
                }).ToList(),

                ItemCount = order.Items.Sum(x => x.Quantity),
                ProductNames = order.Items
                    .Select(x => x.Product!.Name)
                    .ToList(),

                SubTotal = order.SubTotal,
                Discount = order.Discount,
                Tax = order.Tax,
                Shipping = order.ShippingCharge,
                GrandTotal = order.GrandTotal
            };
        }
    }
}
