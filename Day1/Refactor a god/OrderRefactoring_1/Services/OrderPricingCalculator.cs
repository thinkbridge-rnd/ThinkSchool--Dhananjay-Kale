using OrderRefactoring_1.Exceptions;

namespace OrderRefactoring_1.Services
{
    public class OrderPricingCalculator : IOrderPricingCalculator
    {
        private const decimal MaximumOrderAmount = 1000000m;
        private const decimal TaxRate = 0.18m;

        private const decimal ExpressShipping = 199m;
        private const decimal StandardShipping = 79m;
        private const decimal FreeShippingLimit = 2000m;

        private const string Save10Coupon = "SAVE10";
        private const string Save5Coupon = "SAVE5";
        private const string WelcomeCoupon = "WELCOME";
        private const decimal Save10Rate = 0.10m;
        private const decimal Save5Rate = 0.05m;
        private const decimal WelcomeDiscount = 100m;

        public OrderPricing Calculate(
            decimal subTotal,
            string? couponCode,
            bool expressDelivery,
            decimal customerBalance)
        {
            if (subTotal <= 0)
                throw new OrderValidationException(
                    "Order amount must be positive.");

            if (subTotal > MaximumOrderAmount)
                throw new OrderValidationException(
                    "Order amount is above the allowed limit.");

            var couponDiscount = CalculateDiscount(
                subTotal, couponCode, customerBalance);

            var discount = Math.Min(couponDiscount ?? 0, subTotal);
            var taxableAmount = subTotal - discount;
            var tax = taxableAmount * TaxRate;
            var shipping = CalculateShipping(subTotal, expressDelivery);

            return new OrderPricing(
                subTotal,
                discount,
                tax,
                shipping,
                taxableAmount + tax + shipping,
                IsCouponUnknown: couponDiscount == null);
        }

        /// <summary>Returns null when the coupon code is unknown.</summary>
        private static decimal? CalculateDiscount(
            decimal subTotal,
            string? couponCode,
            decimal customerBalance)
        {
            if (string.IsNullOrWhiteSpace(couponCode))
                return 0;

            return couponCode.Trim().ToUpperInvariant() switch
            {
                Save10Coupon => subTotal * Save10Rate,
                Save5Coupon => subTotal * Save5Rate,
                WelcomeCoupon => customerBalance == 0 ? WelcomeDiscount : 0,
                _ => null
            };
        }

        private static decimal CalculateShipping(
            decimal subTotal,
            bool expressDelivery)
        {
            if (expressDelivery)
                return ExpressShipping;

            return subTotal >= FreeShippingLimit ? 0 : StandardShipping;
        }
    }
}
