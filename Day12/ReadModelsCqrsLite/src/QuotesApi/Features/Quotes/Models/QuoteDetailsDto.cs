namespace QuotesApi.Features.Quotes.Models;

public record QuoteDetailsDto(
    int Id,
    string Text,
    int AuthorId,
    string AuthorName,
    DateTime CreatedAtUtc);