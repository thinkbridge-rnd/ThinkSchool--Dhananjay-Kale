using System.ComponentModel.DataAnnotations;
using System.Text;

namespace QuotesApi.Auth;

/// <summary>Settings from the "Jwt" configuration section.</summary>
public sealed class JwtOptions : IValidatableObject
{
    public const string SectionName = "Jwt";

    // HS256 needs a key of at least 256 bits.
    public const int MinimumKeyBytes = 32;

    [Required]
    public string Issuer { get; init; } = string.Empty;

    [Required]
    public string Audience { get; init; } = string.Empty;

    // Never put this in appsettings.json or code: use user-secrets or the Jwt__Key environment variable.
    [Required]
    public string Key { get; init; } = string.Empty;

    // Access tokens live 15 minutes (also set in appsettings.json). The range only
    // guards against misconfiguration; short-lived access tokens are what make
    // refresh-token rotation worthwhile.
    [Range(1, 1440)]
    public int AccessTokenMinutes { get; init; } = 15;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Encoding.UTF8.GetByteCount(Key) < MinimumKeyBytes)
        {
            yield return new ValidationResult(
                $"Jwt:Key must be at least {MinimumKeyBytes} bytes (256 bits).",
                [nameof(Key)]);
        }
    }
}
