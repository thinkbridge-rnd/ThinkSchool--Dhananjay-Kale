using System.Collections.Concurrent;
using System.Net;
using Azure.Messaging.ServiceBus;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Quotes.Tests.Integration.Support;
using QuotesApi.Abstractions;
using QuotesApi.Abstractions.BackgroundJobs;
using QuotesApi.Messaging;

namespace Quotes.Tests.Integration;

/// <summary>
/// Whatever happens to Service Bus, the rest of the API and the Day 18 background jobs
/// must keep working.
/// </summary>
[Collection("SQL Server collection")]
public sealed class MessagingIsolationIntegrationTests(MsSqlContainerFixture fixture) : IAsyncLifetime
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private SqlServerTestDatabase _database = null!;
    private IntegrationWebApplicationFactory _factory = null!;

    public async Task InitializeAsync()
    {
        _database = await SqlServerTestDatabase.CreateAsync(fixture);
        _factory = new IntegrationWebApplicationFactory(_database.ConnectionString);
    }

    public async Task DisposeAsync()
    {
        _factory.Dispose();
        await _database.DisposeAsync();
    }

    [Fact]
    public async Task ExistingTestHost_HasServiceBusDisabled_AndPublishReturns503()
    {
        await using var app = CreateApp(_ => { });

        var options = app.Services.GetRequiredService<ServiceBusOptions>();
        Assert.False(options.Enabled);
        Assert.Null(options.Error);
        Assert.Null(app.Services.GetService<ServiceBusClient>());
        await AssertRestOfTheApiWorksAsync(app);
    }

    [Fact]
    public async Task InvalidServiceBusSettings_DoNotStopTheApi()
    {
        await using var app = CreateApp(builder =>
        {
            builder.UseSetting("ServiceBus:Enabled", "true");
            builder.UseSetting("ServiceBus:FullyQualifiedNamespace", "not a host name");
        });

        Assert.NotNull(app.Services.GetRequiredService<ServiceBusOptions>().Error);
        await AssertRestOfTheApiWorksAsync(app);
    }

    [Theory]
    [InlineData(false)] // consumers start, but every receive and send fails: an outage
    [InlineData(true)]  // consumers cannot even start
    public async Task FailingServiceBus_DoesNotAffectTheApiOrBackgroundJobs(bool startFails)
    {
        var topic = new InMemoryServiceBusClient { IsUnavailable = true, StartFails = startFails };
        await using var app = CreateApp(builder => builder.UseInMemoryServiceBus(topic));
        _ = app.Server; // starts the host
        await topic.WaitForProcessorsAsync(4);
        if (!startFails)
        {
            await topic.RaiseReceiveErrorsAsync();
        }

        await AssertRestOfTheApiWorksAsync(app);

        var consumers = app.Services.GetServices<IHostedService>()
            .OfType<QuoteEventConsumerService>().Single();
        Assert.False(consumers.ExecuteTask!.IsCompleted);
    }

    private static async Task AssertRestOfTheApiWorksAsync(WebApplicationFactory<global::Program> app)
    {
        using var client = app.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync("/api/quotes", null)).StatusCode);
        client.UseBearer((await client.LoginAsync()).AccessToken);

        var quote = await client.CreateQuoteAsync();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/quotes/{quote.Id}")).StatusCode);
        await client.CreateCollectionAsync();

        var publish = await client.PostAsync($"/api/messaging/quotes/{quote.Id}/publish", null);
        await publish.AssertProblemAsync(HttpStatusCode.ServiceUnavailable);

        // Day 18: the queue and its worker still run a job to the end.
        var queued = await client.PostAsync("/api/background-jobs/quote-report", null);
        Assert.Equal(HttpStatusCode.Accepted, queued.StatusCode);
        await app.Services.GetRequiredService<SignallingJob>().Ran.Task.WaitAsync(Timeout);
    }

    private WebApplicationFactory<global::Program> CreateApp(Action<IWebHostBuilder> configure) =>
        _factory.WithWebHostBuilder(builder =>
        {
            configure(builder);
            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<SignallingJob>();
                services.RemoveAll<IQuoteReportJob>();
                services.AddSingleton<IQuoteReportJob>(provider => provider.GetRequiredService<SignallingJob>());
            });
        });

    /// <summary>Replaces only the five-second job. The queue and the worker are the real ones.</summary>
    private sealed class SignallingJob : IQuoteReportJob
    {
        public TaskCompletionSource Ran { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task ExecuteAsync(BackgroundWorkItem workItem, CancellationToken cancellationToken)
        {
            Ran.TrySetResult();
            return Task.CompletedTask;
        }
    }
}

/// <summary>
/// Stands in for Azure: keeps the last sent message and hands copies of it to the
/// application's real message handlers when a test asks for it. Never opens a connection.
/// </summary>
internal sealed class InMemoryServiceBusClient : ServiceBusClient
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private readonly ConcurrentQueue<Processor> _processors = new();
    private readonly ConcurrentQueue<ServiceBusMessage> _sentMessages = new();
    private volatile ServiceBusMessage? _lastSent;

    /// <summary>Every accepted message, in the order in which they were sent.</summary>
    public IReadOnlyList<ServiceBusMessage> SentMessages => _sentMessages.ToArray();

    /// <summary>Every send fails, as it does during an outage.</summary>
    public bool IsUnavailable { get; init; }

    public bool StartFails { get; init; }

    public override ServiceBusSender CreateSender(string queueOrTopicName) => new Sender(this);

    public override ServiceBusProcessor CreateProcessor(
        string topicName, string subscriptionName, ServiceBusProcessorOptions options)
    {
        var processor = new Processor(this, subscriptionName);
        _processors.Enqueue(processor);
        return processor;
    }

    public override ValueTask DisposeAsync() => ValueTask.CompletedTask;

    /// <summary>Delivers the last sent message to one consumer of each subscription.</summary>
    public async Task DeliverToEverySubscriptionAsync(ServiceBusReceiver receiver)
    {
        await WaitForProcessorsAsync(4);
        var sent = _lastSent ?? throw new InvalidOperationException("Nothing was sent.");

        foreach (var processor in _processors.DistinctBy(processor => processor.Subscription))
        {
            var message = ServiceBusModelFactory.ServiceBusReceivedMessage(
                sent.Body, messageId: sent.MessageId, correlationId: sent.CorrelationId, deliveryCount: 1);
            await processor.DeliverAsync(
                new ProcessMessageEventArgs(message, receiver, processor.Subscription, CancellationToken.None));
        }
    }

    public async Task RaiseReceiveErrorsAsync()
    {
        foreach (var processor in _processors)
        {
            await processor.RaiseErrorAsync();
        }
    }

    public async Task WaitForProcessorsAsync(int count)
    {
        var deadline = DateTime.UtcNow + Timeout;
        while (_processors.Count(processor => processor.StartWasAttempted) < count)
        {
            Assert.True(DateTime.UtcNow < deadline, "The consumers did not start.");
            await Task.Delay(10);
        }
    }

    private static ServiceBusException Unavailable() =>
        new("unavailable", ServiceBusFailureReason.ServiceCommunicationProblem);

    private sealed class Sender(InMemoryServiceBusClient client) : ServiceBusSender
    {
        public override Task SendMessageAsync(ServiceBusMessage message, CancellationToken cancellationToken = default)
        {
            if (client.IsUnavailable)
            {
                throw Unavailable();
            }

            client._sentMessages.Enqueue(message);
            client._lastSent = message;
            return Task.CompletedTask;
        }
    }

    private sealed class Processor(InMemoryServiceBusClient client, string subscription) : ServiceBusProcessor
    {
        private volatile bool _startWasAttempted;

        public string Subscription => subscription;

        public bool StartWasAttempted => _startWasAttempted;

        public override Task StartProcessingAsync(CancellationToken cancellationToken = default)
        {
            _startWasAttempted = true;
            return client.StartFails ? throw new InvalidOperationException("cannot start") : Task.CompletedTask;
        }

        public override Task CloseAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task DeliverAsync(ProcessMessageEventArgs args) => OnProcessMessageAsync(args);

        public Task RaiseErrorAsync() => OnProcessErrorAsync(new ProcessErrorEventArgs(
            Unavailable(), ServiceBusErrorSource.Receive, "namespace", "entity", CancellationToken.None));
    }
}

internal static class InMemoryServiceBusExtensions
{
    /// <summary>Enables messaging, but with <paramref name="client"/> instead of a real connection.</summary>
    public static void UseInMemoryServiceBus(this IWebHostBuilder builder, InMemoryServiceBusClient client)
    {
        builder.UseSetting("ServiceBus:Enabled", "true");
        builder.UseSetting("ServiceBus:FullyQualifiedNamespace", "integration-tests.servicebus.invalid");
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<ServiceBusClient>();
            services.AddSingleton<ServiceBusClient>(client);
        });
    }
}
