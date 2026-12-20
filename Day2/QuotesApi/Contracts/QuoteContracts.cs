namespace QuotesApi.Contracts;

// No validation attributes here: the Quote entity owns the author/text rules, and the
// endpoints translate its QuoteError into a ValidationProblem.

/// <summary>Payload for creating a quote.</summary>
public sealed record CreateQuoteRequest
{
    /// <summary>The person who said the quote.</summary>
    public string? Author { get; init; }

    /// <summary>The quote text.</summary>
    public string? Text { get; init; }
}

/// <summary>Payload for updating a quote. Only the author can change; Text is immutable.</summary>
public sealed record UpdateQuoteRequest
{
    /// <summary>The person who said the quote.</summary>
    public string? Author { get; init; }
}

/// <summary>A quote returned by the API.</summary>
public sealed record QuoteResponse(int Id, string Author, string Text);

/// <summary>A page of quotes and its pagination metadata.</summary>
public sealed record QuotePageResponse(
    IReadOnlyList<QuoteResponse> Items,
    int Page,
    int Size,
    int TotalCount);