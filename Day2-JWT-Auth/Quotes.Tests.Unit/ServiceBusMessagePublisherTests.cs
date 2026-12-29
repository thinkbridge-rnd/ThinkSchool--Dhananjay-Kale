using System.Text.Json;
using Azure.Messaging.ServiceBus;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using QuotesApi.Messaging;

namespace Quotes.Tests.Unit;

public class ServiceBusMessagePublisherTests
{
    private readonly ServiceBusSender _sender = Substitute.For<ServiceBusSender>();
    private readonly List<ServiceBusMessage> _sent = [];

    public ServiceBusMessagePublisherTests()
    {
        _sender.SendMessageAsync(Arg.Do<ServiceBusMessage>(_sent.Add), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
    }

    [Fact]
    public async Task Publish_SendsTheTypedEventWithItsIds()
    {
        var published = await CreatePublisher().PublishAsync(
            QuotePublishedEvent.ForQuote(5), "message-1", "correlation-1", CancellationToken.None);

        published.Should().BeTrue();
        var message = _sent.Should().ContainSingle().Which;
        message.Body.ToString().Should().Be("""{"schemaVersion":1,"quoteId":5}""");
        message.MessageId.Should().Be("message-1");
        message.CorrelationId.Should().Be("correlation-1");
        message.Subject.Should().Be("QuotePublished");
        message.ContentType.Should().Be("application/json");
    }

    [Fact]
    public async Task PublishPoison_SendsTheFixedMalformedBody()
    {
        var published = await CreatePublisher().PublishPoisonMessageAsync(
            "message-1", "correlation-1", CancellationToken.None);

        published.Should().BeTrue();
        var message = _sent.Should().ContainSingle().Which;
        message.Body.ToString().Should().Be("{\"schemaVersion\":1,\"quoteId\":");
        message.MessageId.Should().Be("message-1");
        var parse = () => JsonDocument.Parse(message.Body.ToMemory());
        parse.Should().Throw<JsonException>();
    }

    [Fact]
    public async Task SendFails_ReturnsFalse()
    {
        _sender.SendMessageAsync(default!, default).ThrowsAsyncForAnyArgs(
            new ServiceBusException("unavailable", ServiceBusFailureReason.ServiceCommunicationProblem));

        (await PublishAsync(CreatePublisher(), CancellationToken.None)).Should().BeFalse();
    }

    [Fact]
    public async Task SendTakesTooLong_ReturnsFalse()
    {
        SendNeverFinishes();
        var publisher = CreatePublisher(TimeSpan.FromMilliseconds(50));

        var published = await PublishAsync(publisher, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));

        published.Should().BeFalse();
    }

    [Fact]
    public async Task CallerCancels_ThrowsInsteadOfReportingAnOutage()
    {
        SendNeverFinishes();
        using var request = new CancellationTokenSource();

        var publishing = PublishAsync(CreatePublisher(), request.Token);
        request.Cancel();

        await publishing.Awaiting(task => task).Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task DisabledPublisher_ReportsThatNothingWasPublished()
    {
        var publisher = new DisabledMessagePublisher();

        (await publisher.PublishAsync(QuotePublishedEvent.ForQuote(5), "id", "c", default)).Should().BeFalse();
        (await publisher.PublishPoisonMessageAsync("id", "c", default)).Should().BeFalse();
    }

    private void SendNeverFinishes() =>
        _sender.SendMessageAsync(default!, default).ReturnsForAnyArgs(
            call => Task.Delay(Timeout.Infinite, call.Arg<CancellationToken>()));

    private static Task<bool> PublishAsync(
        ServiceBusMessagePublisher publisher, CancellationToken cancellationToken) =>
        publisher.PublishAsync(QuotePublishedEvent.ForQuote(5), "message-1", "correlation-1", cancellationToken);

    private ServiceBusMessagePublisher CreatePublisher(TimeSpan? sendTimeout = null)
    {
        var client = Substitute.For<ServiceBusClient>();
        client.CreateSender("quote-events").Returns(_sender);

        var options = ServiceBusOptions.Resolve(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ServiceBus:Enabled"] = "true",
                ["ServiceBus:FullyQualifiedNamespace"] = "unit-tests.servicebus.invalid",
                ["ServiceBus:TopicName"] = "quote-events",
                ["ServiceBus:AuditSubscriptionName"] = "audit",
                ["ServiceBus:StatisticsSubscriptionName"] = "statistics"
            })
            .Build());

        return new ServiceBusMessagePublisher(client, options, NullLogger<ServiceBusMessagePublisher>.Instance)
        {
            SendTimeout = sendTimeout ?? TimeSpan.FromSeconds(30)
        };
    }
}
