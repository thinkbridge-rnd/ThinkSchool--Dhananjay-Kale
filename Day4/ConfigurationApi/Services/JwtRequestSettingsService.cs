using ConfigurationApi.Options;
using Microsoft.Extensions.Options;

namespace ConfigurationApi.Services;

public sealed class JwtRequestSettingsService(
    IOptionsSnapshot<JwtOptions> options)
{
    public JwtConfigurationSummary GetConfigurationSummary()
    {
        var settings = options.Value;

        return new JwtConfigurationSummary(
            settings.Audience,
            settings.AccessTokenLifetime,
            !string.IsNullOrWhiteSpace(settings.SigningKey));
    }
}
