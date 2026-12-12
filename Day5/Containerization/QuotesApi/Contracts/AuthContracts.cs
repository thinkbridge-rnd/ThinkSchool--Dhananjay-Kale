using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace QuotesApi.Contracts;

/// <summary>Payload for logging in.</summary>
public sealed record LoginRequest
{
    [Required, EmailAddress, StringLength(256)]
    public required string Email { get; init; }

    [Required]
    public required string Password { get; init; }
}

/// <summary>Tokens returned after a successful login.</summary>
public sealed record LoginResponse(
    [property: JsonPropertyName("access_token")] string AccessToken,
    // Random value only: not stored and not redeemable (there is no refresh endpoint).
    [property: JsonPropertyName("refresh_token")] string RefreshToken,
    // Access-token lifetime in seconds.
    [property: JsonPropertyName("expires_in")] int ExpiresIn);
