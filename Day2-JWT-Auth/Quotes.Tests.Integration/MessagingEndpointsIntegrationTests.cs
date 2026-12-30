using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Azure.Messaging.ServiceBus;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Quotes.Tests.Integration.Support;
using QuotesApi.Abstractions.Messaging;
using QuotesApi.Auth;
using QuotesApi.Contracts;
using QuotesApi.Data;
using QuotesApi.Messaging;
using QuotesApi.Models;

namespace Quotes.Tests.Integration;

/// <summary>
/// /api/messaging through the real host and authorization, with substitute publishers.
/// The last tests run the production publisher and consumers against an in-memory topic.
/// </summary>
[Collection("SQL Server collection")]
public sealed class MessagingEndpointsIntegrationTests(MsSqlContainerFixture fixture) : IAsyncLifetime
{
    private const string PoisonUrl = "/api/messaging/poison";

    private readonly IQuoteEventPublisher _publisher = Substitute.For<IQuoteEventPublisher>();
    private readonly IPoisonMessagePublisher _poisonPublisher = Substitute.For<IPoisonMessagePublisher>();
    private SqlServerTestDatabase _database = null!;
    private IntegrationWebApplicationFactory _factory = null!;

    public async Task InitializeAsync()
    {
        _database = await SqlServerTestDatabase.CreateAsync(fixture);
        _factory = new IntegrationWebApplicationFactory(_database.ConnectionString);
        PublishingSucceeds(true);
    }

    public async Task DisposeAsync()
    {
        _factory.Dispose();
        await _database.DisposeAsync();
    }

    [Fact]
    public async Task Publish_ExistingQuote_Returns202WithANewMessageId()
    {
        await using var app = CreateApp();
        using var client = await SignInAsync(app);
        var quote = await client.CreateQuoteAsync();

        var response = await client.PostAsync(PublishUrl(quote.Id), content: null);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<MessageAcceptedResponse>();
        Assert.NotEqual(Guid.Empty, body!.MessageId);
        await _publisher.Received(1).PublishAsync(
            QuotePublishedEvent.ForQuote(quote.Id),
            body.MessageId.ToString(),
            Arg.Is<string>(correlationId => !string.IsNullOrEmpty(correlationId)),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Publish_WithMessageId_UsesIt()
    {
        await using var app = CreateApp();
        using var client = await SignInAsync(app);
        var quote = await client.CreateQuoteAsync();
        var messageId = Guid.NewGuid();

        var response = await client.PostAsJsonAsync(PublishUrl(quote.Id), new { messageId });

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(messageId, (await response.Content.ReadFromJsonAsync<MessageAcceptedResponse>())!.MessageId);
        await _publisher.Received(1).PublishAsync(
            Arg.Any<QuotePublishedEvent>(), messageId.ToString(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Publish_MissingOrDeletedQuote_Returns404AndPublishesNothing()
    {
        await using var app = CreateApp();
        using var client = await SignInAsync(app);
        var deleted = await client.CreateQuoteAsync();
        await client.DeleteAsync($"/api/quotes/{deleted.Id}");

        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync(PublishUrl(deleted.Id), null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync(PublishUrl(99999), null)).StatusCode);
        Assert.Empty(_publisher.ReceivedCalls());
    }

    [Fact]
    public async Task Publish_WhenServiceBusIsUnavailable_Returns503WithTheMessageIdToRetry()
    {
        PublishingSucceeds(false);
        await using var app = CreateApp();
        using var client = await SignInAsync(app);
        var quote = await client.CreateQuoteAsync();
        var messageId = Guid.NewGuid();

        var response = await client.PostAsJsonAsync(PublishUrl(quote.Id), new { messageId });

        var problem = await response.AssertProblemAsync(HttpStatusCode.ServiceUnavailable);
        Assert.Equal(messageId, ((JsonElement)problem.Extensions["messageId"]!).GetGuid());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Unavailable_SaysWhetherTheMessageMayHaveBeenSent(bool enabled)
    {
        // Production publishers: messaging is off, or on with every send failing.
        await using var app = enabled
            ? CreateAppWithTopic(new InMemoryServiceBusClient { IsUnavailable = true })
            : _factory.WithWebHostBuilder(_ => { });
        using var client = await SignInAsync(app);
        var quote = await client.CreateQuoteAsync();

        foreach (var url in new[] { PublishUrl(quote.Id), PoisonUrl })
        {
            var response = await client.PostAsync(url, null);

            var problem = await response.AssertProblemAsync(HttpStatusCode.ServiceUnavailable);
            Assert.Equal("Messaging unavailable.", problem.Title);
            Assert.True(problem.Extensions.ContainsKey("messageId"));
            Assert.Equal(
                enabled
                    ? "Service Bus could not be reached. The message may still have arrived, " +
                      "so retry with the same message ID."
                    : "Service Bus messaging is disabled, so publishing is unavailable. The message was not sent.",
                problem.Detail);
        }
    }

    [Fact]
    public async Task Poison_InDevelopment_Returns202()
    {
        await using var app = CreateApp();
        using var client = await SignInAsync(app);

        var response = await client.PostAsync(PoisonUrl, null);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<MessageAcceptedResponse>();
        await _poisonPublisher.Received(1).PublishPoisonMessageAsync(
            body!.MessageId.ToString(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        Assert.Empty(_publisher.ReceivedCalls());
    }

    [Fact]
    public async Task Poison_InProduction_DoesNotExist()
    {
        await using var app = CreateApp("Production");
        using var client = app.CreateClient();
        client.UseBearer(TokenWithScope(app, ApiPolicies.QuotesWriteScope));

        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync(PoisonUrl, null)).StatusCode);
        Assert.Empty(_poisonPublisher.ReceivedCalls());

        // The same token is accepted by the normal endpoint, which finds no quote.
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync(PublishUrl(1), null)).StatusCode);
        client.DefaultRequestHeaders.Authorization = null;
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync(PublishUrl(1), null)).StatusCode);
    }

    [Theory]
    [InlineData("/api/messaging/quotes/1/publish")]
    [InlineData(PoisonUrl)]
    public async Task WithoutTokenOrScope_Returns401Or403AndPublishesNothing(string url)
    {
        await using var app = CreateApp();
        using var client = app.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync(url, null)).StatusCode);
        client.UseBearer(TokenWithScope(app, ApiPolicies.CollectionsWriteScope));
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync(url, null)).StatusCode);

        Assert.Empty(_publisher.ReceivedCalls());
        Assert.Empty(_poisonPublisher.ReceivedCalls());
    }

    [Fact]
    public async Task PublishedQuote_ThroughBothConsumers_StoresTwoDifferentResults()
    {
        var topic = new InMemoryServiceBusClient();
        await using var app = CreateAppWithTopic(topic);
        using var client = await SignInAsync(app);
        var quote = await client.CreateQuoteAsync(text: "One two three");

        var response = await client.PostAsync(PublishUrl(quote.Id), null);
        var messageId = (await response.Content.ReadFromJsonAsync<MessageAcceptedResponse>())!.MessageId;
        var receiver = Substitute.For<ServiceBusReceiver>();
        await topic.DeliverToEverySubscriptionAsync(receiver);
        await topic.DeliverToEverySubscriptionAsync(receiver); // redelivery

        Assert.Equal(
            [
                ("audit", $"Publish event received for quote {quote.Id} (schema version 1)"),
                ("statistics", $"Quote {quote.Id}: 3 words, 13 characters")
            ],
            (await StoredAsync(app)).Select(row => (row.ConsumerName, row.Result)));
        Assert.All(await StoredAsync(app), row =>
        {
            Assert.Equal(messageId.ToString(), row.MessageId);
            Assert.Equal(_factory.Clock.UtcNow.UtcDateTime, row.ProcessedAt);
        });
        await receiver.ReceivedWithAnyArgs(4).CompleteMessageAsync(default!, default);
    }

    [Fact]
    public async Task PoisonMessage_ThroughBothConsumers_IsDeadLetteredTwice_AndTheNextMessageIsProcessed()
    {
        var topic = new InMemoryServiceBusClient();
        await using var app = CreateAppWithTopic(topic);
        using var client = await SignInAsync(app);
        var quote = await client.CreateQuoteAsync();

        Assert.Equal(HttpStatusCode.Accepted, (await client.PostAsync(PoisonUrl, null)).StatusCode);
        var receiver = Substitute.For<ServiceBusReceiver>();
        await topic.DeliverToEverySubscriptionAsync(receiver);

        await receiver.Received(2).DeadLetterMessageAsync(
            Arg.Any<ServiceBusReceivedMessage>(), "InvalidPayload", Arg.Any<string>(), Arg.Any<CancellationToken>());
        await receiver.DidNotReceiveWithAnyArgs().CompleteMessageAsync(default!, default);
        Assert.Empty(await StoredAsync(app));

        await client.PostAsync(PublishUrl(quote.Id), null);
        await topic.DeliverToEverySubscriptionAsync(receiver);
        Assert.Equal(2, (await StoredAsync(app)).Count);
    }

    [Fact]
    public async Task CreatedQuote_IsPublishedByTheOutboxRelay_AndProcessedOnceByBothConsumers()
    {
        var topic = new InMemoryServiceBusClient();
        await using var app = CreateAppWithTopic(topic, withOutboxRelay: true);
        using var client = await SignInAsync(app);

        var quote = await client.CreateQuoteAsync(text: "One two three");
        var published = await WaitForPublishedOutboxMessageAsync(app);
        var receiver = Substitute.For<ServiceBusReceiver>();
        await topic.DeliverToEverySubscriptionAsync(receiver);
        await topic.DeliverToEverySubscriptionAsync(receiver); // redelivery

        Assert.Equal(quote.Id, QuotePublishedEvent.Parse(published.Payload).QuoteId);
        Assert.Equal(
            [
                ("audit", published.MessageId.ToString()),
                ("statistics", published.MessageId.ToString())
            ],
            (await StoredAsync(app)).Select(row => (row.ConsumerName, row.MessageId)));
        await receiver.ReceivedWithAnyArgs(4).CompleteMessageAsync(default!, default);
    }

    private static string PublishUrl(int quoteId) => $"/api/messaging/quotes/{quoteId}/publish";

    private void PublishingSucceeds(bool succeeds)
    {
        _publisher.PublishAsync(default!, default!, default!, default).ReturnsForAnyArgs(succeeds);
        _poisonPublisher.PublishPoisonMessageAsync(default!, default!, default).ReturnsForAnyArgs(succeeds);
    }

    private WebApplicationFactory<global::Program> CreateApp(string environment = "Development") =>
        _factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IQuoteEventPublisher>();
                services.AddSingleton(_publisher);
                services.RemoveAll<IPoisonMessagePublisher>();
                services.AddSingleton(_poisonPublisher);
            });
        });

    /// <summary>
    /// The topic remembers only the last message. Without the relay, that is always the one
    /// that the test sent itself.
    /// </summary>
    private WebApplicationFactory<global::Program> CreateAppWithTopic(
        InMemoryServiceBusClient topic, bool withOutboxRelay = false) =>
        _factory.WithWebHostBuilder(builder =>
        {
            builder.UseInMemoryServiceBus(topic);
            if (!withOutboxRelay)
            {
                builder.ConfigureTestServices(services => services.Remove(
                    services.Single(service => service.ImplementationType == typeof(OutboxRelayService))));
            }
        });

    private static async Task<OutboxMessage> WaitForPublishedOutboxMessageAsync(
        WebApplicationFactory<global::Program> app)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(30);
        while (true)
        {
            await using var scope = app.Services.CreateAsyncScope();
            var message = await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
                .OutboxMessages.AsNoTracking().SingleAsync();
            if (message.PublishedAt is not null)
            {
                return message;
            }

            Assert.True(DateTime.UtcNow < deadline, "The relay did not publish the message.");
            await Task.Delay(50);
        }
    }

    private static async Task<HttpClient> SignInAsync(WebApplicationFactory<global::Program> app)
    {
        var client = app.CreateClient();
        return client.UseBearer((await client.LoginAsync()).AccessToken);
    }

    private static string TokenWithScope(WebApplicationFactory<global::Program> app, string scope) =>
        JwtTestTokens.Create(app.Services.GetRequiredService<IOptions<JwtOptions>>().Value, scopes: [scope]);

    private static async Task<List<ProcessedMessage>> StoredAsync(WebApplicationFactory<global::Program> app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .ProcessedMessages.AsNoTracking()
            .OrderBy(message => message.ConsumerName)
            .ToListAsync();
    }
}
