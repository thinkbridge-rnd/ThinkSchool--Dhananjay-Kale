using System.Text.Json;

namespace QuotesApi.Messaging;

/// <summary>
/// The message body. It has no timestamp or other changing value: publishing the same
/// quote again with the same message ID must give identical bytes, because consumers
/// compare a hash of the body.
/// </summary>
public sealed record QuotePublishedEvent
{
    public const string Subject = "QuotePublished";
    public const int CurrentSchemaVersion = 1;

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public required int SchemaVersion { get; init; }

    public required int QuoteId { get; init; }

    public static QuotePublishedEvent ForQuote(int quoteId) =>
        new() { SchemaVersion = CurrentSchemaVersion, QuoteId = quoteId };

    public byte[] Serialize() => JsonSerializer.SerializeToUtf8Bytes(this, SerializerOptions);

    /// <summary>Reads and validates a message body.</summary>
    /// <exception cref="PoisonMessageException">The body is not a valid event.</exception>
    public static QuotePublishedEvent Parse(ReadOnlySpan<byte> body)
    {
        QuotePublishedEvent? quoteEvent;
        try
        {
            quoteEvent = JsonSerializer.Deserialize<QuotePublishedEvent>(body, SerializerOptions);
        }
        catch (JsonException)
        {
            quoteEvent = null;
        }

        if (quoteEvent is null)
        {
            throw new PoisonMessageException(
                PoisonMessageException.InvalidPayload,
                "The message body is not a valid QuotePublished JSON document.");
        }

        if (quoteEvent.SchemaVersion != CurrentSchemaVersion)
        {
            throw new PoisonMessageException(
                PoisonMessageException.UnsupportedSchemaVersion,
                $"Only schema version {CurrentSchemaVersion} is supported.");
        }

        if (quoteEvent.QuoteId <= 0)
        {
            throw new PoisonMessageException(
                PoisonMessageException.InvalidQuoteId,
                "The quote ID must be greater than zero.");
        }

        return quoteEvent;
    }
}
