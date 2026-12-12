namespace ConfigurationApi.Options;

public record JwtOptions
{
    public string Audience { get; init; } = string.Empty;

    public TimeSpan AccessTokenLifetime { get; init; }

    // Loaded from User Secrets or a production secret provider.
    public string SigningKey { get; init; } = string.Empty;
}
