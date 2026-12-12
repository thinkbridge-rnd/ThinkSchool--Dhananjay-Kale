using ConfigurationApi.Options;
using Microsoft.Extensions.Options;

namespace ConfigurationApi.Services;

public sealed class JwtMonitorService(
    IOptionsMonitor<JwtOptions> options)
{
    public JwtConfigurationSummary GetCurrentConfiguration()
    {
        var settings = options.CurrentValue;

        return new JwtConfigurationSummary(
            settings.Audience,
            settings.AccessTokenLifetime,
            !string.IsNullOrWhiteSpace(settings.SigningKey));
    }

    public IDisposable OnChange(Action<JwtConfigurationSummary> listener)
    {
        return options.OnChange(settings =>
        {
            listener(new JwtConfigurationSummary(
                settings.Audience,
                settings.AccessTokenLifetime,
                !string.IsNullOrWhiteSpace(settings.SigningKey)));
        });
    }
}
