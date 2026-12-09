using System.ComponentModel.DataAnnotations;

namespace QuotesApi.Contracts;

/// <summary>Payload for creating a quote.</summary>
public sealed record CreateQuoteRequest
{
    /// <summary>The person who said the quote.</summary>
    [StringLength(200)]
    public string? Author { get; init; }

    /// <summary>The quote text.</summary>
    [StringLength(1000)]
    public string? Text { get; init; }
}
public sealed record UpdateQuoteRequest
{
    /// <summary>The person who said the quote.</summary>
    [StringLength(200)]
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