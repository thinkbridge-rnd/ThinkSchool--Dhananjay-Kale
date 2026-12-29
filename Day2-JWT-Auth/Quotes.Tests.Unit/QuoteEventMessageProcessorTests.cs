using System.Collections.Concurrent;
using System.Security.Cryptography;
using Azure.Messaging.ServiceBus;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using QuotesApi.Abstractions.Messaging;
using QuotesApi.Messaging;

namespace Quotes.Tests.Unit;

/// <summary>
/// How one message is settled. The SQL part is replaced by a substitute here and
/// tested against SQL Server in the integration tests.
/// </summary>
public class QuoteEventMessageProcessorTests
{
    private const string Consumer = "test-consumer";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    private static readonly byte[] ValidBody = QuotePublishedEvent.ForQuote(5).Serialize();

    private readonly ServiceBusReceiver _receiver = Substitute.For<ServiceBusReceiver>();
    private readonly IIdempotentMessageProcessor _idempotent = Substitute.For<IIdempotentMessageProcessor>();
    private readonly IQuoteEventHandler _handler = Substitute.For<IQuoteEventHandler>();
    private readonly ListLogger _logger = new();

    [Fact]
    public async Task Success_RunsTheHandlerWithTheEventAndHash_ThenCompletes()
    {
        var completedBeforeHandlerFinished = false;
        _handler.HandleAsync(Arg.Any<QuotePublishedEvent>(), Arg.Any<CancellationToken>()).Returns("result");
        _idempotent.ProcessAsync(default!, default!, default!, default!, default).ReturnsForAnyArgs(async call =>
        {
            await call.Arg<Func<CancellationToken, Task<string>>>()(CancellationToken.None);
            completedBeforeHandlerFinished = SettlementCalls().Count > 0;
            return MessageProcessingOutcome.Processed;
        });

        await ProcessAsync(CreateMessage(ValidBody));

        await _handler.Received(1).HandleAsync(QuotePublishedEvent.ForQuote(5), Arg.Any<CancellationToken>());
        await _idempotent.Received(1).ProcessAsync(
            Consumer,
            "message-1",
            Arg.Is<byte[]>(hash => hash.SequenceEqual(SHA256.HashData(ValidBody))),
            Arg.Any<Func<CancellationToken, Task<string>>>(),
            Arg.Any<CancellationToken>());
        completedBeforeHandlerFinished.Should().BeFalse();
        SettlementCalls().Should().Equal("CompleteMessageAsync");
    }

    [Fact]
    public async Task Duplicate_CompletesWithoutRunningTheHandler()
    {
        OutcomeIs(MessageProcessingOutcome.Duplicate);

        await ProcessAsync(CreateMessage(ValidBody));

        _handler.ReceivedCalls().Should().BeEmpty();
        SettlementCalls().Should().Equal("CompleteMessageAsync");
    }

    [Fact]
    public async Task PayloadConflict_DeadLetters()
    {
        OutcomeIs(MessageProcessingOutcome.PayloadConflict);

        await ProcessAsync(CreateMessage(ValidBody));

        await AssertDeadLetteredAsync("MessageIdPayloadConflict");
    }

    [Fact]
    public async Task PoisonBody_DeadLettersWithDescription_WithoutTouchingTheDatabase()
    {
        await ProcessAsync(CreateMessage(ServiceBusMessagePublisher.PoisonBody.ToArray()));

        await AssertDeadLetteredAsync("InvalidPayload");
        _idempotent.ReceivedCalls().Should().BeEmpty();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("id ")] // SQL Server would treat it as equal to "id"
    [InlineData(" id")]
    [InlineData("too-long")]
    public async Task InvalidMessageId_DeadLetters(string? messageId)
    {
        messageId = messageId == "too-long" ? new string('a', 129) : messageId;

        await ProcessAsync(CreateMessage(ValidBody, messageId));

        await AssertDeadLetteredAsync("InvalidMessageId");
        _idempotent.ReceivedCalls().Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // a cancellation that is not caused by shutdown is a failure too
    public async Task TransientFailure_AbandonsAfterADelay(bool throwCancellation)
    {
        ProcessingThrows(throwCancellation
            ? new OperationCanceledException("not a shutdown")
            : new TimeoutException("database unavailable"));

        var processing = ProcessAsync(CreateMessage(ValidBody));

        // Every step before the delay completes synchronously, so this is not a race.
        processing.IsCompleted.Should().BeFalse("the first retry waits one second");
        SettlementCalls().Should().BeEmpty();
        await processing.WaitAsync(Timeout);
        SettlementCalls().Should().Equal("AbandonMessageAsync");
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(5, 16)]
    [InlineData(6, 30)]
    [InlineData(10, 30)]
    [InlineData(int.MaxValue, 30)]
    public void RetryDelay_GrowsUpToThirtySeconds(int deliveryCount, int expectedSeconds) =>
        QuoteEventMessageProcessor.GetRetryDelay(deliveryCount).Should().Be(TimeSpan.FromSeconds(expectedSeconds));

    [Theory]
    [InlineData(1, false)]
    [InlineData(9, false)]
    [InlineData(10, true)]
    public async Task TransientFailure_LogsRetry_ExceptOnTheLastDelivery(int deliveryCount, bool isLast)
    {
        ProcessingThrows(new TimeoutException("database unavailable"));
        using var shutdown = new CancellationTokenSource();

        // The failure is logged before the retry delay, which the shutdown then cuts short.
        var processing = ProcessAsync(CreateMessage(ValidBody, deliveryCount: deliveryCount), shutdown.Token);
        shutdown.Cancel();
        await processing.WaitAsync(Timeout);

        var error = _logger.Entries.Should().ContainSingle(entry => entry.Level == LogLevel.Error).Which;
        if (isLast)
        {
            error.Message.Should().Contain("maximum delivery count is reached")
                .And.Contain("Service Bus will dead-letter it").And.NotContain("will be retried");
        }
        else
        {
            error.Message.Should().Contain("will be retried").And.NotContain("dead-letter");
        }

        // Unchanged: the application abandons the message and Service Bus dead-letters it.
        SettlementCalls().Should().Equal("AbandonMessageAsync");
    }

    [Fact]
    public async Task ShutdownDuringProcessing_AbandonsAtOnceWithAUsableToken()
    {
        using var shutdown = new CancellationTokenSource();
        CancellationToken settleToken = default;
        _receiver.AbandonMessageAsync(default!, default, default).ReturnsForAnyArgs(call =>
        {
            settleToken = call.Arg<CancellationToken>();
            settleToken.IsCancellationRequested.Should().BeFalse();
            return Task.CompletedTask;
        });
        _idempotent.ProcessAsync(default!, default!, default!, default!, default).ReturnsForAnyArgs(
            async Task<MessageProcessingOutcome> (call) =>
            {
                await Task.Delay(System.Threading.Timeout.Infinite, call.Arg<CancellationToken>());
                return MessageProcessingOutcome.Processed;
            });

        var processing = ProcessAsync(CreateMessage(ValidBody, deliveryCount: 10), shutdown.Token);
        shutdown.Cancel();
        await processing.WaitAsync(Timeout);

        SettlementCalls().Should().Equal("AbandonMessageAsync");
        settleToken.Should().NotBe(shutdown.Token);
    }

    [Fact]
    public async Task ShutdownDuringRetryDelay_EndsTheDelay()
    {
        ProcessingThrows(new TimeoutException());
        using var shutdown = new CancellationTokenSource();

        var processing = ProcessAsync(CreateMessage(ValidBody, deliveryCount: 10), shutdown.Token); // 30 seconds
        shutdown.Cancel();
        await processing.WaitAsync(Timeout);

        SettlementCalls().Should().Equal("AbandonMessageAsync");
    }

    [Fact]
    public async Task CompletionFails_DoesNotThrowOrAbandon()
    {
        // The work is committed. The lock expires and the redelivery is a duplicate.
        OutcomeIs(MessageProcessingOutcome.Processed);
        _receiver.CompleteMessageAsync(default!, default).ThrowsAsyncForAnyArgs(
            new ServiceBusException("lock lost", ServiceBusFailureReason.MessageLockLost));

        await ProcessAsync(CreateMessage(ValidBody));

        SettlementCalls().Should().Equal("CompleteMessageAsync");
    }

    private void OutcomeIs(MessageProcessingOutcome outcome) =>
        _idempotent.ProcessAsync(default!, default!, default!, default!, default).ReturnsForAnyArgs(outcome);

    private void ProcessingThrows(Exception exception) =>
        _idempotent.ProcessAsync(default!, default!, default!, default!, default).ThrowsAsyncForAnyArgs(exception);

    private async Task ProcessAsync(
        ServiceBusReceivedMessage message,
        CancellationToken cancellationToken = default)
    {
        await using var services = new ServiceCollection()
            .AddScoped(_ => _idempotent)
            .AddKeyedScoped(Consumer, (_, _) => _handler)
            .BuildServiceProvider(validateScopes: true);
        var processor = new QuoteEventMessageProcessor(
            services.GetRequiredService<IServiceScopeFactory>(),
            _logger);

        await processor.ProcessAsync(
            new ProcessMessageEventArgs(message, _receiver, "processor-1", cancellationToken), Consumer);
    }

    private static ServiceBusReceivedMessage CreateMessage(
        byte[] body, string? messageId = "message-1", int deliveryCount = 1) =>
        ServiceBusModelFactory.ServiceBusReceivedMessage(
            BinaryData.FromBytes(body), messageId: messageId, deliveryCount: deliveryCount);

    private List<string> SettlementCalls() =>
        _receiver.ReceivedCalls()
            .Select(call => call.GetMethodInfo().Name)
            .Where(name => name.EndsWith("MessageAsync", StringComparison.Ordinal))
            .ToList();

    private async Task AssertDeadLetteredAsync(string reason)
    {
        SettlementCalls().Should().Equal("DeadLetterMessageAsync");
        await _receiver.Received(1).DeadLetterMessageAsync(
            Arg.Any<ServiceBusReceivedMessage>(),
            reason,
            Arg.Is<string>(description => !string.IsNullOrWhiteSpace(description)),
            Arg.Any<CancellationToken>());
    }

    private sealed class ListLogger : ILogger<QuoteEventMessageProcessor>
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
