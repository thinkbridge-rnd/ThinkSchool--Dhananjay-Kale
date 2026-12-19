namespace QuotesApi.Features.Authors.Models;

public record AuthorSummaryDto(
    int Id,
    string Name,
    int QuoteCount,
    string? MostRecentQuote,
    DateTime? MostRecentQuoteCreatedAtUtc);