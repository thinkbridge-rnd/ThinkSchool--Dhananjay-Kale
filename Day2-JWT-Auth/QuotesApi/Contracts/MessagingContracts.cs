namespace QuotesApi.Contracts;

/// <summary>Optional payload for publishing a quote event.</summary>
public sealed record PublishQuoteRequest
{
    /// <summary>
    /// The message ID to use. Send the ID of an earlier attempt to retry it safely.
    /// Omit it to get a new one.
    /// </summary>
    public Guid? MessageId { get; init; }
}

/// <summary>A message that Service Bus accepted. Its consumers may not have processed it yet.</summary>
public sealed record MessageAcceptedResponse(Guid MessageId);
