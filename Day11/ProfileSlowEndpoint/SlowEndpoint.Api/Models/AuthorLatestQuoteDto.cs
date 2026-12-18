namespace SlowEndpoint.Api.Models;

public class AuthorLatestQuoteDto
{
    public int AuthorId { get; set; }

    public string AuthorName { get; set; } = string.Empty;

    public int? LatestQuoteId { get; set; }

    public string? LatestQuoteText { get; set; }

    public DateTime? LatestQuoteCreatedAt { get; set; }
}