namespace QuotesApi.Models;

/// <summary>
/// An event waiting to be published to Service Bus (table OutboxMessages). It is saved in
/// the same transaction as the change it describes, so neither can exist without the other.
/// </summary>
public sealed class OutboxMessage
{
    public const int MaxEventTypeLength = 100;

    /// <summary>The Service Bus limit for a correlation ID.</summary>
    public const int MaxCorrelationIdLength = 128;

    public long Id { get; private set; }

    /// <summary>
    /// The Service Bus message ID. Every attempt to publish this row must use it, because
    /// consumers recognise duplicates by it.
    /// </summary>
    public Guid MessageId { get; private set; }

    public string EventType { get; private set; } = string.Empty;

    /// <summary>
    /// The exact message body. It is stored as bytes and never serialized again: consumers
    /// compare a hash of it and reject a known message ID with a different body.
    /// </summary>
    public byte[] Payload { get; private set; } = [];

    /// <summary>Correlation ID of the request that caused the event.</summary>
    public string CorrelationId { get; private set; } = string.Empty;

    /// <summary>UTC time when the event was recorded, not when it was published.</summary>
    public DateTime OccurredAt { get; private set; }

    /// <summary>UTC time from which the message may be published. A new message is due at once.</summary>
    public DateTime NextAttemptAt { get; private set; }

    /// <summary>Number of failed attempts to publish the message.</summary>
    public int AttemptCount { get; private set; }

    /// <summary>UTC time when the current claim expires, or null when the message is not claimed.</summary>
    public DateTime? LockedUntil { get; private set; }

    /// <summary>Identifies the current claim, or null when the message is not claimed.</summary>
    public Guid? LockId { get; private set; }

    /// <summary>UTC time when Service Bus accepted the message, or null while it is pending.</summary>
    public DateTime? PublishedAt { get; private set; }

    private OutboxMessage() { }

    public OutboxMessage(
        Guid messageId,
        string eventType,
        byte[] payload,
        string correlationId,
        DateTime occurredAt)
    {
        if (messageId == Guid.Empty)
            throw new ArgumentException("The message ID cannot be empty.", nameof(messageId));

        ValidateText(eventType, MaxEventTypeLength, nameof(eventType));

        ArgumentNullException.ThrowIfNull(payload);
        if (payload.Length == 0)
            throw new ArgumentException("The payload cannot be empty.", nameof(payload));

        ValidateText(correlationId, MaxCorrelationIdLength, nameof(correlationId));

        if (occurredAt.Kind != DateTimeKind.Utc)
            throw new ArgumentException("The time must be in UTC.", nameof(occurredAt));

        MessageId = messageId;
        EventType = eventType;
        Payload = payload.ToArray();
        CorrelationId = correlationId;
        OccurredAt = occurredAt;
        NextAttemptAt = occurredAt;
    }

    private static void ValidateText(string value, int maxLength, string parameterName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, parameterName);

        if (value.Length > maxLength)
            throw new ArgumentException($"The value cannot exceed {maxLength} characters.", parameterName);
    }
}
