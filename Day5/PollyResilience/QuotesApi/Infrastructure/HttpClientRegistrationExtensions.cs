using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Logging;
using Polly;

namespace QuotesApi.Infrastructure;

public static class HttpClientRegistrationExtensions
{
    public static IServiceCollection AddResilientHttpClients(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services
            .AddHttpClient("my-service", client =>
            {
                var baseUrl = configuration["ExternalService:BaseUrl"]
                    ?? "https://example.com/";

                client.BaseAddress = new Uri(baseUrl);
            })
            .AddResilienceHandler("default", (pipeline, context) =>
            {
                var logger = context.ServiceProvider
                    .GetRequiredService<ILoggerFactory>()
                    .CreateLogger("QuotesApi.HttpResilience");

                pipeline.AddTimeout(TimeSpan.FromSeconds(10));

                pipeline.AddRetry(new HttpRetryStrategyOptions
                {
                    MaxRetryAttempts = 3,
                    Delay = TimeSpan.FromSeconds(1),
                    BackoffType = DelayBackoffType.Exponential,
                    UseJitter = true,
                    OnRetry = args =>
                    {
                        logger.LogWarning(
                            "HTTP retry {RetryAttempt} after {RetryDelay}. Reason: {Reason}",
                            args.AttemptNumber,
                            args.RetryDelay,
                            args.Outcome.Exception?.Message
                                ?? args.Outcome.Result?.StatusCode.ToString());

                        return default;
                    }
                });

                pipeline.AddCircuitBreaker(new HttpCircuitBreakerStrategyOptions
                {
                    FailureRatio = 0.5,
                    SamplingDuration = TimeSpan.FromSeconds(30),
                    MinimumThroughput = 8,
                    BreakDuration = TimeSpan.FromSeconds(15)
                });
            });

        return services;
    }
}
