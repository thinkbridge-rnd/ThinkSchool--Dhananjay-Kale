namespace OrderRefactoring_1.Exceptions
{
    /// <summary>
    /// Base type for expected order failures. Messages are written for API
    /// clients, so they must never contain internal details.
    /// </summary>
    public abstract class OrderException : Exception
    {
        protected OrderException(string message) : base(message)
        {
        }
    }

    /// <summary>The request or the customer data is invalid (HTTP 400).</summary>
    public sealed class OrderValidationException : OrderException
    {
        public OrderValidationException(string message) : base(message)
        {
        }
    }

    /// <summary>The order breaks a business rule (HTTP 400).</summary>
    public sealed class OrderRuleException : OrderException
    {
        public OrderRuleException(string message) : base(message)
        {
        }
    }

    /// <summary>The customer or a product does not exist (HTTP 404).</summary>
    public sealed class OrderNotFoundException : OrderException
    {
        public OrderNotFoundException(string message) : base(message)
        {
        }
    }
}
