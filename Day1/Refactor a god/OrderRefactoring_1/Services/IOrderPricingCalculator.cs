namespace OrderRefactoring_1.Services
{
    /// <summary>All amounts of one order.</summary>
    public record OrderPricing(
        decimal SubTotal,
        decimal Discount,
        decimal Tax,
        decimal Shipping,
        decimal GrandTotal,
        bool IsCouponUnknown);

    public interface IOrderPricingCalculator
    {
        /// <param name="subTotal">Sum of all line totals.</param>
        /// <param name="couponCode">Optional coupon code.</param>
        /// <param name="expressDelivery">Whether express delivery is used.</param>
        /// <param name="customerBalance">
        /// Balance before this order. WELCOME requires a zero balance.
        /// </param>
        OrderPricing Calculate(
            decimal subTotal,
            string? couponCode,
            bool expressDelivery,
            decimal customerBalance);
    }
}
