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

    // Access tokens live 15 minutes (also set in appsettings.json). The range, one
    // minute to one day, only guards against misconfiguration: for example, "15"
    // means 15 days. Short-lived access tokens are what make refresh-token rotation
    // worthwhile.
    [Range(typeof(TimeSpan), "00:01:00", "1.00:00:00", ParseLimitsInInvariantCulture = true)]
    public TimeSpan AccessTokenLifetime { get; init; } = TimeSpan.FromMinutes(15);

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
