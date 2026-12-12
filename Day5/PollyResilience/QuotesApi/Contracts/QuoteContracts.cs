using System.ComponentModel.DataAnnotations;

namespace QuotesApi.Contracts;

/// <summary>Payload for creating a quote.</summary>
public sealed record CreateQuoteRequest
{
    /// <summary>The person who said the quote.</summary>
    [Required, StringLength(200, MinimumLength = 1)]
    public required string Author { get; init; }

    /// <summary>The quote text.</summary>
    [Required, StringLength(1000, MinimumLength = 1)]
    public required string Text { get; init; }
}

/// <summary>Payload for updating a quote. Text cannot be changed after creation.</summary>
public sealed record UpdateQuoteRequest
{
    /// <summary>The person who said the quote.</summary>
    [Required, StringLength(200, MinimumLength = 1)]
    public required string Author { get; init; }
}

/// <summary>A quote returned by the API.</summary>
public sealed record QuoteResponse(int Id, string Author, string Text);

/// <summary>A page of quotes and its pagination metadata.</summary>
public sealed record QuotePageResponse(
    IReadOnlyList<QuoteResponse> Items,
    int Page,
    int Size,
    int TotalCount);