namespace CollectionsApi.Domain;

/// <summary>
/// Marks exceptions raised by a business rule. Their messages are safe to return to clients,
/// unlike an InvalidOperationException thrown by EF Core or the DI container.
/// </summary>
public interface IBusinessRuleViolation;

/// <summary>A supplied value is not valid for a collection.</summary>
public sealed class InvalidCollectionDataException(string message)
    : ArgumentException(message), IBusinessRuleViolation;

/// <summary>The operation is not allowed in the collection's current state.</summary>
public sealed class CollectionRuleException(string message)
    : InvalidOperationException(message), IBusinessRuleViolation;

/// <summary>
/// The quote is not in the collection. Not a broken rule but a missing resource, so it does
/// not carry the marker and is reported as 404 instead of 400.
/// </summary>
public sealed class QuoteNotInCollectionException(int quoteId)
    : InvalidOperationException($"Quote {quoteId} is not in the collection.");
