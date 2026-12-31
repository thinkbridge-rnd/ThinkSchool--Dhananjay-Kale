using Microsoft.Extensions.Caching.Hybrid;
using QuotesApi.Caching;
using StackExchange.Redis;

namespace QuotesApi.Infrastructure;

public static class CachingExtensions
{
    public const string EnabledKey = "QuotePageCache:Enabled";
    public const string RedisConnectionName = "Redis";

    /// <summary>
    /// Adds the quote page cache. Redis is used only when ConnectionStrings:Redis is set;
    /// without it, pages are cached in memory. Nothing here connects to Redis.
    /// </summary>
    public static WebApplicationBuilder AddQuotePageCaching(this WebApplicationBuilder builder)
    {
        var redisConnectionString = builder.Configuration.GetConnectionString(RedisConnectionName);

        if (!string.IsNullOrWhiteSpace(redisConnectionString))
        {
            // Limits how long a request can wait for Redis. These replace the same settings
            // in the connection string.
            var redis = ConfigurationOptions.Parse(redisConnectionString);
            redis.ConnectRetry = 1;
            redis.ConnectTimeout = 1000;
            redis.AsyncTimeout = 1000;
            redis.BacklogPolicy = BacklogPolicy.FailFast;

            builder.Services.AddStackExchangeRedisCache(options =>
            {
                options.ConfigurationOptions = redis;
                options.InstanceName = "QuotesApi:";
            });
        }

        builder.Services.AddHybridCache();

        var enabled = builder.Configuration.GetValue(EnabledKey, defaultValue: true);
        builder.Services.AddSingleton(provider =>
            new QuotePageCache(provider.GetRequiredService<HybridCache>(), enabled));

        return builder;
    }
}
