namespace SlowEndpoint.Api.Models;

public sealed class Quote
{
    public int Id { get; set; }

    public int AuthorId { get; set; }

    public string Text { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; }

    public Author Author { get; set; } = null!;
}