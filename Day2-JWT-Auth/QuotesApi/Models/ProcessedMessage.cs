namespace QuotesApi.Models;

/// <summary>
/// Records that one consumer processed one message (table ProcessedMessages), together
/// with the result. (ConsumerName, MessageId) is unique, so each consumer processes its
/// own copy of a message once.
/// </summary>
public sealed class ProcessedMessage
{
    public const int MaxConsumerNameLength = 100;

    /// <summary>The Service Bus limit for a message ID.</summary>
    public const int MaxMessageIdLength = 128;

    /// <summary>Size of a SHA-256 hash in bytes.</summary>
    public const int PayloadHashLength = 32;

    public const int MaxResultLength = 200;

    public long Id { get; private set; }

    public string ConsumerName { get; private set; } = string.Empty;

    public string MessageId { get; private set; } = string.Empty;

    /// <summary>SHA-256 of the raw message body. Detects a message ID reused for another payload.</summary>
    public byte[] PayloadHash { get; private set; } = [];

    /// <summary>What the handler produced. Never contains the quote text.</summary>
    public string Result { get; private set; } = string.Empty;

    /// <summary>
    /// UTC time on the consumer's clock when the handler finished. This is not when the
    /// message was published or accepted by Service Bus.
    /// </summary>
    public DateTime ProcessedAt { get; private set; }

    private ProcessedMessage() { }

    /// <summary>Claims the message, before the handler has run.</summary>
    public ProcessedMessage(string consumerName, string messageId, byte[] payloadHash, DateTime claimedAt)
    {
        ConsumerName = consumerName;
        MessageId = messageId;
        PayloadHash = payloadHash;
        ProcessedAt = claimedAt;
    }

    public void Complete(string result, DateTime processedAt)
    {
        Result = result;
        ProcessedAt = processedAt;
    }
}
