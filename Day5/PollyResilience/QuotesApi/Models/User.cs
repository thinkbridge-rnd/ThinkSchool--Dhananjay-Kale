namespace QuotesApi.Models;

public sealed class User
{
    public const int MaxEmailLength = 256;

    public int Id { get; private set; }

    public string Email { get; private set; }

    // A BCrypt hash, never the plain-text password.
    public string PasswordHash { get; private set; }

    public User(string email, string passwordHash)
    {
        Email = NormalizeEmail(email);
        PasswordHash = passwordHash;
    }

    // Emails are stored and looked up trimmed and lower-case.
    public static string NormalizeEmail(string email) => email.Trim().ToLowerInvariant();
}
