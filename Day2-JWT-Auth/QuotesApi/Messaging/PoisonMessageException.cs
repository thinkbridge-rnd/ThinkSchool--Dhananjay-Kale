namespace QuotesApi.Messaging;

/// <summary>
/// The message can never be processed, so retrying is pointless and it is dead-lettered
/// at once. Reason and description are visible in the dead-letter queue and must not
/// contain message content.
/// </summary>
public sealed class PoisonMessageException(string reason, string description) : Exception(description)
{
    public const string InvalidPayload = "InvalidPayload";
    public const string InvalidMessageId = "InvalidMessageId";
    public const string UnsupportedSchemaVersion = "UnsupportedSchemaVersion";
    public const string InvalidQuoteId = "InvalidQuoteId";
    public const string MessageIdPayloadConflict = "MessageIdPayloadConflict";

    public string Reason { get; } = reason;

    public string Description { get; } = description;
}
