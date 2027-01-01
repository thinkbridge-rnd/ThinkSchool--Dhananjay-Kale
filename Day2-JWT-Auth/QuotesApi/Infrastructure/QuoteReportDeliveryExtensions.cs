using Microsoft.Extensions.Http.Resilience;
using QuotesApi.Abstractions;
using QuotesApi.BackgroundJobs;

namespace QuotesApi.Infrastructure;

public static class QuoteReportDeliveryExtensions
{
    public const string BaseUrlKey = "QuoteReportDelivery:BaseUrl";
    public const string ClientName = "QuoteReportDelivery";

    /// <summary>
    /// Adds the quote report publisher. Without a base URL, reports are not delivered and no
    /// HTTP client is registered. An invalid base URL stops startup.
    /// </summary>
    public static IServiceCollection AddQuoteReportDelivery(
        this IServiceCollection services, IConfiguration configuration)
    {
        var configuredUrl = configuration[BaseUrlKey];
        if (string.IsNullOrWhiteSpace(configuredUrl))
        {
            return services.AddSingleton<IQuoteReportPublisher, DisabledQuoteReportPublisher>();
        }

        var baseAddress = ParseBaseUrl(configuredUrl);
        var client = services.AddHttpClient<IQuoteReportPublisher, QuoteReportPublisher>(
            ClientName, httpClient => httpClient.BaseAddress = baseAddress);

        // A followed redirect could drop the report (303 turns PUT into GET) and still look like a
        // success. Not followed, every 3xx response fails the delivery.
        client.UseSocketsHttpHandler((handler, _) => handler.AllowAutoRedirect = false);

        client.AddStandardResilienceHandler(ConfigureResilience);
        client.AddHttpMessageHandler(() => new RequestMethodHandler()); // inside the pipeline

        return services;
    }

    /// <summary>
    /// The standard handler applies these from the outside in: concurrency limiter, total
    /// timeout, retry, circuit breaker, attempt timeout.
    /// </summary>
    private static void ConfigureResilience(HttpStandardResilienceOptions options)
    {
        // The bulkhead. Calls over the limit are rejected at once instead of waiting.
        options.RateLimiter.DefaultRateLimiterOptions.PermitLimit = 4;
        options.RateLimiter.DefaultRateLimiterOptions.QueueLimit = 0;

        // Longer than four timed-out attempts and the usual delays between them.
        options.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(15);
        options.AttemptTimeout.Timeout = TimeSpan.FromSeconds(2);

        // About 200, 400 and 800 ms: the default backoff is exponential with jitter.
        options.Retry.MaxRetryAttempts = 3;
        options.Retry.Delay = TimeSpan.FromMilliseconds(200);

        var isTransient = options.Retry.ShouldHandle;
        options.Retry.ShouldHandle = async args =>
            RequestMethodHandler.IsIdempotent(args.Context) && await isTransient(args);

        // Counts attempts, not reports. Above 50%, so that a receiver that fails every first
        // attempt but accepts every retry does not open the circuit.
        options.CircuitBreaker.FailureRatio = 0.6;
        options.CircuitBreaker.MinimumThroughput = 6;
        options.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(30);
        options.CircuitBreaker.BreakDuration = TimeSpan.FromSeconds(30);
    }

    // HttpClient logs request URLs, so credentials in the URL are refused. The message never
    // contains the configured value.
    private static Uri ParseBaseUrl(string configuredUrl)
    {
        if (!Uri.TryCreate(configuredUrl.Trim(), UriKind.Absolute, out var url)
            || (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps)
            || url.UserInfo.Length > 0
            || url.Query.Length > 0
            || url.Fragment.Length > 0)
        {
            throw new InvalidOperationException(
                $"{BaseUrlKey} must be an absolute http(s) URL without credentials, query or fragment. " +
                "Leave it blank to disable report delivery.");
        }

        // Without the trailing slash, the last path segment would be replaced by "reports".
        return url.AbsoluteUri.EndsWith('/') ? url : new Uri(url.AbsoluteUri + "/");
    }
}
