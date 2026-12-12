using System.Text;

namespace QuotesApi.Models;

public sealed class Quote
{
	public const int MaxAuthorLength = 200;
	public const int MaxTextLength = 1000;

	public int Id { get; private set; }

	public string Author { get; private set; }

	// Getter-only: Text is set once in the constructor and can never change.
	public string Text { get; }

	public bool IsDeleted { get; private set; }

	// Used by Create and by EF Core (constructor binding matches parameter names to properties).
	private Quote(string author, string text)
	{
		Author = author;
		Text = text;
	}

	public static Result<Quote> Create(string? author, string? text)
	{
		author = NormalizeAuthor(author);
		text = text?.Trim();

		var error = ValidateAuthor(author) ?? ValidateText(text);
		if (error is not null)
			return Result<Quote>.Failure(error);

		return Result<Quote>.Success(new Quote(author!, text!));
	}

	public Result<Quote> ChangeAuthor(string? author)
	{
		author = NormalizeAuthor(author);

		var error = ValidateAuthor(author);
		if (error is not null)
			return Result<Quote>.Failure(error);

		Author = author!;
		return Result<Quote>.Success(this);
	}

	public void Delete() => IsDeleted = true;

	// Trims and collapses any run of whitespace (spaces, tabs, line breaks) into a single space.
	private static string? NormalizeAuthor(string? author) =>
		author is null
			? null
			: string.Join(' ', author.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

	private static DomainError? ValidateAuthor(string? author) =>
		Validate(nameof(Author), author, MaxAuthorLength, allowLineBreaks: false);

	private static DomainError? ValidateText(string? text) =>
		Validate(nameof(Text), text, MaxTextLength, allowLineBreaks: true);

	// Expects an already-normalized value.
	private static DomainError? Validate(string field, string? value, int maxLength, bool allowLineBreaks)
	{
		if (string.IsNullOrWhiteSpace(value) || value.Length > maxLength)
			return new DomainError(field, $"{field} must be between 1 and {maxLength} characters.");

		// Rejects punctuation-only ("...") and invisible-only ("​") values.
		// Rune handles every script, including characters outside the Basic Multilingual Plane.
		if (!value.EnumerateRunes().Any(Rune.IsLetterOrDigit))
			return new DomainError(field, $"{field} must contain at least one letter or digit.");

		if (value.Any(c => char.IsControl(c) && !(allowLineBreaks && c is '\n' or '\r' or '\t')))
			return new DomainError(field, $"{field} must not contain control characters.");

		return null;
	}
}
