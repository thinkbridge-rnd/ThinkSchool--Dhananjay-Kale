using OrderRefactoring_1.DTOs;

namespace OrderRefactoring_1.Services
{
    public interface IOrderRequestValidator
    {
        /// <summary>
        /// Checks the request on its own, without any database data.
        /// Throws OrderValidationException for the first problem found.
        /// </summary>
        void Validate(CreateOrderRequest request);
    }
}
