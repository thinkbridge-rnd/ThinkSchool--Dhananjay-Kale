using ConfigurationApi.Options;
using Microsoft.Extensions.Options;

namespace ConfigurationApi.Services;

public sealed class TokenService(IOptions<JwtOptions> options)
{
    private readonly JwtOptions _options = options.Value;

    public JwtConfigurationSummary GetConfigurationSummary()
    {
        return new JwtConfigurationSummary(
            _options.Audience,
            _options.AccessTokenLifetime,
            !string.IsNullOrWhiteSpace(_options.SigningKey));
    }
}

public sealed record JwtConfigurationSummary(
    string Audience,
    TimeSpan AccessTokenLifetime,
    bool SigningKeyConfigured);
