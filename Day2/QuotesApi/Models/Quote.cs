namespace QuotesApi.Models;

public sealed class Quote
{
    private Quote()
    {
    }

    private Quote(string author, string text)
    {
        Author = author;
        Text = text;
    }

    public int Id { get; private set; }
    public string Author { get; private set; } = string.Empty;
    public string Text { get; private set; } = string.Empty;
    public bool IsDeleted { get; private set; }

    public static QuoteCreationResult Create(string? author, string? text)
    {
        var authorError = ValidateAuthor(author);
        if (authorError is not null)
        {
            return new QuoteCreationResult.Failure(authorError);
        }

        var textError = ValidateText(text);
        if (textError is not null)
        {
            return new QuoteCreationResult.Failure(textError);
        }

        return new QuoteCreationResult.Success(new Quote(author!, text!));
    }

    public static QuoteError? ValidateAuthor(string? author)
    {
        if (string.IsNullOrWhiteSpace(author))
        {
            return new QuoteError("author", "Author is required.");
        }

        if (author.Length > 200)
        {
            return new QuoteError("author", "Author cannot exceed 200 characters.");
        }

        return null;
    }

    public void UpdateAuthor(string? author)
    {
        var error = ValidateAuthor(author);
        if (error is not null)
        {
            throw new ArgumentException(error.Message, nameof(author));
        }

        Author = author!;
    }

    public void Delete() => IsDeleted = true;

    private static QuoteError? ValidateText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return new QuoteError("text", "Text is required.");
        }

        if (text.Length > 1000)
        {
            return new QuoteError("text", "Text cannot exceed 1000 characters.");
        }

        return null;
    }
}

public sealed record QuoteError(string Field, string Message);

public abstract record QuoteCreationResult
{
    private QuoteCreationResult()
    {
    }

    public sealed record Success(Quote Quote) : QuoteCreationResult;
    public sealed record Failure(QuoteError Error) : QuoteCreationResult;
}
