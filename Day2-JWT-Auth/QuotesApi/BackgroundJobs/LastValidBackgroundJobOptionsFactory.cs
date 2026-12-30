using Microsoft.Extensions.Options;

namespace QuotesApi.BackgroundJobs;

/// <summary>
/// Creates and validates the options like the default factory. When a later configuration
/// change is invalid, it returns the last valid options, so IOptionsMonitor never throws
/// after startup. Invalid initial settings still throw and stop startup.
/// </summary>
public sealed class LastValidBackgroundJobOptionsFactory(
    IEnumerable<IConfigureOptions<BackgroundJobOptions>> setups,
    IEnumerable<IPostConfigureOptions<BackgroundJobOptions>> postConfigures,
    IEnumerable<IValidateOptions<BackgroundJobOptions>> validations,
    ILogger<LastValidBackgroundJobOptionsFactory> logger) : IOptionsFactory<BackgroundJobOptions>
{
    private readonly OptionsFactory<BackgroundJobOptions> _factory = new(setups, postConfigures, validations);

    // Held while reading the configuration, so overlapping reloads cannot restore an older value.
    private readonly Lock _lock = new();

    // By options name, so that reading one name cannot replace the last valid value of another.
    private readonly Dictionary<string, BackgroundJobOptions> _lastValid = [];

    public BackgroundJobOptions Create(string name)
    {
        lock (_lock)
        {
            try
            {
                return _lastValid[name] = _factory.Create(name);
            }
            // The binder reports a value of the wrong type as InvalidOperationException.
            catch (Exception exception) when (
                exception is (OptionsValidationException or InvalidOperationException)
                && _lastValid.ContainsKey(name))
            {
                var lastValid = _lastValid[name];
                logger.LogWarning(
                    "Invalid {Section} configuration change ignored; Retry-After stays at {RetryAfterSeconds} seconds. {Reason}",
                    BackgroundJobOptions.SectionName, lastValid.RetryAfterSeconds, exception.Message);

                return lastValid;
            }
        }
    }
}
