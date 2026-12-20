namespace QuotesApi.Models;

/// <summary>
/// A quote. The entity owns its invariants: it can only be built through
/// <see cref="Create"/>, its Text never changes after creation, and it is
/// soft-deleted rather than removed.
/// </summary>
public sealed class Quote
{
    public const int AuthorMaxLength = 200;
    public const int TextMaxLength = 1000;

    // Used by EF Core when materializing rows.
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

    // Private setter exists only for EF Core; no domain operation writes Text after Create.
    public string Text { get; private set; } = string.Empty;
    public bool IsDeleted { get; private set; }

    /// <summary>
    /// The only way to create a quote. Returns a Failure, and no Quote, when any input is invalid.
    /// </summary>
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

    /// <summary>
    /// The domain's author rule, exposed so the API can turn a bad author into a
    /// validation response before loading the quote. The rule itself lives only here.
    /// </summary>
    public static QuoteError? ValidateAuthor(string? author)
    {
        if (string.IsNullOrWhiteSpace(author))
        {
            return new QuoteError("author", "Author is required.");
        }

        if (author.Length > AuthorMaxLength)
        {
            return new QuoteError("author", $"Author cannot exceed {AuthorMaxLength} characters.");
        }

        return null;
    }

    /// <summary>
    /// Changes the author. Throws, leaving the quote unchanged, if the author breaks the rule.
    /// </summary>
    public void UpdateAuthor(string? author)
    {
        var error = ValidateAuthor(author);
        if (error is not null)
        {
            throw new ArgumentException(error.Message, nameof(author));
        }

        Author = author!;
    }

    /// <summary>Marks the quote as deleted. Calling it again has no further effect.</summary>
    public void Delete() => IsDeleted = true;

    private static QuoteError? ValidateText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return new QuoteError("text", "Text is required.");
        }

        if (text.Length > TextMaxLength)
        {
            return new QuoteError("text", $"Text cannot exceed {TextMaxLength} characters.");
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
