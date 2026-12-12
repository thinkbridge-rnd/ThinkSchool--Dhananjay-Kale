
using System.Net;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using QuotesApi.Infrastructure;
using QuotesApi.Services;

namespace QuotesApi.Tests;

public class PollyRetryTests
{
    [Fact]
    public async Task GetStatusAsync_RetriesTransientFailures_ThenSucceeds()
    {
        var handler = new TransientFailureHandler(3);
        using var loggerProvider = new ListLoggerProvider();

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ExternalService:BaseUrl"] = "https://fake-service.test/"
            })
            .Build();

        var services = new ServiceCollection();

        services.AddLogging(logging =>
            logging.AddProvider(loggerProvider));

        services.AddResilientHttpClients(configuration);
        services.AddTransient<ExternalServiceClient>();

        services.AddHttpClient("my-service")
            .ConfigurePrimaryHttpMessageHandler(() => handler);

        await using var provider = services.BuildServiceProvider();

        var client = provider.GetRequiredService<ExternalServiceClient>();

        var result = await client.GetStatusAsync();

        Assert.Equal("Success", result);
        Assert.Equal(4, handler.RequestCount);

        var retryLogs = loggerProvider.Messages
            .Where(message => message.Contains("HTTP retry"))
            .ToList();

        Assert.Equal(3, retryLogs.Count);
    }

    [Fact]
    public async Task GetStatusAsync_WhenAllRetriesFail_ThrowsHttpRequestException()
    {
        var handler = new TransientFailureHandler(10);

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ExternalService:BaseUrl"] = "https://fake-service.test/"
            })
            .Build();

        var services = new ServiceCollection();

        services.AddResilientHttpClients(configuration);
        services.AddTransient<ExternalServiceClient>();

        services.AddHttpClient("my-service")
            .ConfigurePrimaryHttpMessageHandler(() => handler);

        await using var provider = services.BuildServiceProvider();

        var client = provider.GetRequiredService<ExternalServiceClient>();

        await Assert.ThrowsAsync<HttpRequestException>(
            () => client.GetStatusAsync());

        Assert.Equal(4, handler.RequestCount);
    }

    private sealed class TransientFailureHandler(int failuresBeforeSuccess)
        : HttpMessageHandler
    {
        public int RequestCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            RequestCount++;

            if (RequestCount <= failuresBeforeSuccess)
            {
                return Task.FromResult(
                    new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
            }

            return Task.FromResult(
                new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("Success")
                });
        }
    }

    private sealed class ListLoggerProvider : ILoggerProvider, ILogger
    {
        public List<string> Messages { get; } = [];

        public ILogger CreateLogger(string categoryName) => this;

        public bool IsEnabled(LogLevel logLevel) => true;

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Messages.Add(formatter(state, exception));
        }

        public void Dispose()
        {
        }
    }
}
