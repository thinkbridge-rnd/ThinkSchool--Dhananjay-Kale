using System.Collections.Concurrent;
using Azure.Messaging.ServiceBus;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using QuotesApi.Messaging;

namespace Quotes.Tests.Unit;

/// <summary>Runs the real hosted service with fake processors. Tests wait on signals.</summary>
public class QuoteEventConsumerServiceTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [Theory]
    [InlineData(null, LogLevel.Information, "Service Bus messaging is disabled")]
    [InlineData("abc", LogLevel.Error, "ServiceBus:ConsumersPerSubscription")]
    public async Task Disabled_LogsTheReasonAndCreatesNothing(
        string? invalidConsumers, LogLevel expectedLevel, string expectedText)
    {
        await using var host = new ConsumerHost(
            consumers: invalidConsumers ?? "2", enabled: invalidConsumers is not null);

        await host.Service.StartAsync(CancellationToken.None);
        await host.Service.ExecuteTask!.WaitAsync(Timeout);

        host.Client.Processors.Should().BeEmpty();
        host.Logs.Should().ContainSingle();
        host.Logs[0].Level.Should().Be(expectedLevel);
        host.Logs[0].Message.Should().Contain(expectedText);
    }

    [Fact]
    public async Task Enabled_StartsTheConfiguredConsumersForEachSubscription()
    {
        await using var host = new ConsumerHost(consumers: "3");

        await host.StartAsync(expectedProcessors: 6);

        host.Client.Processors.Select(processor => processor.Subscription)
            .Should().BeEquivalentTo(["audit", "audit", "audit", "statistics", "statistics", "statistics"]);
        host.Client.Processors.Should().OnlyContain(processor => processor.Topic == "quote-events");
        host.Client.Processors.Select(processor => processor.CreatedWith.Identifier)
            .Should().OnlyHaveUniqueItems();
        host.Client.Processors.Should().OnlyContain(processor =>
            processor.CreatedWith.ReceiveMode == ServiceBusReceiveMode.PeekLock
            && !processor.CreatedWith.AutoCompleteMessages
            && processor.CreatedWith.MaxConcurrentCalls == 1
            && processor.CreatedWith.PrefetchCount == 0);
    }

    [Fact]
    public async Task OneProcessorFailsToStart_OthersRun_AndItIsRetriedUntilItStarts()
    {
        await using var host = new ConsumerHost(consumers: "1");
        var failures = 0;
        host.Client.OnStart = processor =>
            processor.Subscription == "audit" && Interlocked.Increment(ref failures) <= 2
                ? throw new InvalidOperationException("cannot start")
                : Task.CompletedTask;

        await host.StartAsync(expectedProcessors: 2);

        host.Client.Started.Select(processor => processor.Subscription)
            .Should().BeEquivalentTo(["statistics", "audit"]);
        // Two failed audit processors were closed and replaced by a new one.
        host.Client.Processors.Count(processor => processor.Subscription == "audit").Should().Be(3);
        host.Client.Processors.Count(processor => processor.IsClosedByService).Should().Be(2);
        host.Logs.Count(log => log.Level == LogLevel.Error).Should().Be(2);
        host.Service.ExecuteTask!.IsCompleted.Should().BeFalse();
    }

    [Fact]
    public async Task ClientCannotBeCreated_IsRetriedAndDoesNotEndTheService()
    {
        var attempts = 0;
        await using var host = new ConsumerHost(
            consumers: "1",
            beforeClient: () =>
            {
                if (Interlocked.Increment(ref attempts) <= 3)
                {
                    throw new InvalidOperationException("no client");
                }
            });

        await host.StartAsync(expectedProcessors: 2);

        host.Service.ExecuteTask!.IsCompleted.Should().BeFalse();
    }

    [Fact]
    public async Task ReceiveError_IsLogged_AndEveryConsumerKeepsRunning()
    {
        await using var host = new ConsumerHost(consumers: "2");
        await host.StartAsync(expectedProcessors: 4);

        // The SDK reports an outage through the error handler and reconnects by itself.
        for (var i = 0; i < 3; i++)
        {
            await host.Client.Processors[0].RaiseErrorAsync(
                new ServiceBusException("unavailable", ServiceBusFailureReason.ServiceCommunicationProblem));
        }

        host.Logs.Count(log => log.Level == LogLevel.Error).Should().Be(3);
        host.Client.Processors.Should().HaveCount(4).And.OnlyContain(processor => !processor.IsClosedByService);
        host.Service.ExecuteTask!.IsCompleted.Should().BeFalse();
    }

    [Theory]
    [InlineData(false)] // the host stops the service
    [InlineData(true)]  // the host announces shutdown, before it stops services
    public async Task Shutdown_ClosesEveryProcessor(bool viaApplicationStopping)
    {
        await using var host = new ConsumerHost(consumers: "2");
        await host.StartAsync(expectedProcessors: 4);

        if (viaApplicationStopping)
        {
            host.Lifetime.StopApplication();
        }
        else
        {
            await host.Service.StopAsync(CancellationToken.None).WaitAsync(Timeout);
        }

        await host.Service.ExecuteTask!.WaitAsync(Timeout);
        host.Client.Processors.Should().HaveCount(4).And.OnlyContain(processor => processor.IsClosedByService);
        host.Logs.Should().NotContain(log => log.Level >= LogLevel.Warning);
    }

    [Theory]
    [InlineData(false)] // one processor throws while closing
    [InlineData(true)]  // one processor never finishes closing
    public async Task Shutdown_OneProcessorDoesNotClose_OthersCloseAndTheServiceStillEnds(bool hangs)
    {
        await using var host = new ConsumerHost(consumers: "2", stopTimeout: TimeSpan.FromMilliseconds(200));
        await host.StartAsync(expectedProcessors: 4);
        var broken = host.Client.Processors[0];
        host.Client.OnClose = processor => processor != broken
            ? Task.CompletedTask
            : hangs
                ? Task.Delay(System.Threading.Timeout.Infinite)
                : throw new InvalidOperationException("cannot close");

        await host.Service.StopAsync(CancellationToken.None).WaitAsync(Timeout);

        host.Service.ExecuteTask!.IsCompletedSuccessfully.Should().BeTrue();
        host.Client.Processors.Should().OnlyContain(processor => processor.IsClosedByService);
        host.Logs.Should().ContainSingle(log => log.Level == LogLevel.Warning);
    }

    [Fact]
    public async Task Shutdown_WhileWaitingToRetryAStart_EndsAtOnce()
    {
        await using var host = new ConsumerHost(consumers: "1", startRetryDelay: TimeSpan.FromHours(1));
        var failed = new CountdownEvent(2);
        host.Client.OnStart = _ => throw new InvalidOperationException("cannot start");
        host.Client.OnClose = _ =>
        {
            failed.Signal();
            return Task.CompletedTask;
        };
        await host.Service.StartAsync(CancellationToken.None);
        failed.Wait(Timeout).Should().BeTrue();

        await host.Service.StopAsync(CancellationToken.None).WaitAsync(Timeout);

        host.Service.ExecuteTask!.IsCompletedSuccessfully.Should().BeTrue();
        host.Client.Processors.Should().HaveCount(2);
    }

    private sealed class ConsumerHost : IAsyncDisposable
    {
        private readonly ServiceProvider _services;
        private readonly ListLogger _logger = new();

        public ConsumerHost(
            string consumers,
            bool enabled = true,
            Action? beforeClient = null,
            TimeSpan? startRetryDelay = null,
            TimeSpan? stopTimeout = null)
        {
            _services = new ServiceCollection()
                .AddSingleton<ServiceBusClient>(_ =>
                {
                    beforeClient?.Invoke();
                    return Client;
                })
                .BuildServiceProvider();

            var options = ServiceBusOptions.Resolve(new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ServiceBus:Enabled"] = enabled.ToString(),
                    ["ServiceBus:FullyQualifiedNamespace"] = "unit-tests.servicebus.invalid",
                    ["ServiceBus:TopicName"] = "quote-events",
                    ["ServiceBus:AuditSubscriptionName"] = "audit",
                    ["ServiceBus:StatisticsSubscriptionName"] = "statistics",
                    ["ServiceBus:ConsumersPerSubscription"] = consumers
                })
                .Build());

            Service = new QuoteEventConsumerService(
                _services,
                options,
                new QuoteEventMessageProcessor(
                    _services.GetRequiredService<IServiceScopeFactory>(),
                    NullLogger<QuoteEventMessageProcessor>.Instance),
                Lifetime,
                _logger)
            {
                StartRetryDelay = startRetryDelay ?? TimeSpan.FromMilliseconds(20),
                StopTimeout = stopTimeout ?? Timeout
            };
        }

        public FakeClient Client { get; } = new();
        public FakeLifetime Lifetime { get; } = new();
        public QuoteEventConsumerService Service { get; }
        public IReadOnlyList<(LogLevel Level, string Message)> Logs => _logger.Entries.ToArray();

        public async Task StartAsync(int expectedProcessors)
        {
            await Service.StartAsync(CancellationToken.None);

            // The service logs this after a processor has started.
            var deadline = DateTime.UtcNow + Timeout;
            while (Logs.Count(log => log.Message.Contains("is connecting in the background")) < expectedProcessors)
            {
                DateTime.UtcNow.Should().BeBefore(deadline, "all consumers should start");
                await Task.Delay(10);
            }
        }

        public async ValueTask DisposeAsync()
        {
            await Service.StopAsync(CancellationToken.None).WaitAsync(Timeout);
            Service.Dispose();
            await _services.DisposeAsync();
        }
    }

    private sealed class FakeClient : ServiceBusClient
    {
        private readonly ConcurrentQueue<FakeProcessor> _processors = new();
        private readonly ConcurrentQueue<FakeProcessor> _started = new();

        public Func<FakeProcessor, Task> OnStart { get; set; } = _ => Task.CompletedTask;
        public Func<FakeProcessor, Task> OnClose { get; set; } = _ => Task.CompletedTask;
        public IReadOnlyList<FakeProcessor> Processors => _processors.ToArray();
        public IReadOnlyList<FakeProcessor> Started => _started.ToArray();

        public void MarkStarted(FakeProcessor processor) => _started.Enqueue(processor);

        public override ServiceBusProcessor CreateProcessor(
            string topicName, string subscriptionName, ServiceBusProcessorOptions options)
        {
            var processor = new FakeProcessor(this, topicName, subscriptionName, options);
            _processors.Enqueue(processor);
            return processor;
        }

        public override ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class FakeProcessor(
        FakeClient client, string topic, string subscription, ServiceBusProcessorOptions options)
        : ServiceBusProcessor
    {
        private volatile bool _closed;

        public string Topic => topic;
        public string Subscription => subscription;
        public ServiceBusProcessorOptions CreatedWith => options;
        public bool IsClosedByService => _closed;

        public override async Task StartProcessingAsync(CancellationToken cancellationToken = default)
        {
            await client.OnStart(this);
            client.MarkStarted(this);
        }

        public override Task CloseAsync(CancellationToken cancellationToken = default)
        {
            _closed = true;
            return client.OnClose(this);
        }

        public Task RaiseErrorAsync(Exception exception) =>
            OnProcessErrorAsync(new ProcessErrorEventArgs(
                exception, ServiceBusErrorSource.Receive, "namespace", "entity", CancellationToken.None));
    }

    private sealed class FakeLifetime : IHostApplicationLifetime
    {
        private readonly CancellationTokenSource _stopping = new();

        public CancellationToken ApplicationStarted => CancellationToken.None;
        public CancellationToken ApplicationStopping => _stopping.Token;
        public CancellationToken ApplicationStopped => CancellationToken.None;

        public void StopApplication() => _stopping.Cancel();
    }

    private sealed class ListLogger : ILogger<QuoteEventConsumerService>
    {
        public ConcurrentQueue<(LogLevel Level, string Message)> Entries { get; } = new();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            Entries.Enqueue((logLevel, formatter(state, exception)));
    }
}
