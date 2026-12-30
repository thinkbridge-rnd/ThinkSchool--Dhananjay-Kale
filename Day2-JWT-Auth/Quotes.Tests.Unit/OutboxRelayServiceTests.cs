using System.Collections.Concurrent;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using QuotesApi.Abstractions.Messaging;
using QuotesApi.Messaging;
using QuotesApi.Models;

namespace Quotes.Tests.Unit;

public class OutboxRelayServiceTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    /// <summary>Longer than any test: the relay only continues at once or not at all.</summary>
    private static readonly TimeSpan Never = TimeSpan.FromHours(1);

    [Fact]
    public async Task SendSucceeds_PassesTheStoredMessageUnchanged_AndMarksItPublished()
    {
        await using var relay = new RelayHost();
        // Not valid JSON or UTF-8, so serializing it again would change it.
        var message = relay.Store.Add(1, payload: [0x7B, 0xFF, 0x00], eventType: "SomeEvent", correlationId: "request-1");

        await relay.StartAsync();
        await WaitUntilAsync(() => relay.Store.Updates.Count == 1);

        var sent = relay.Publisher.Sent.Should().ContainSingle().Which;
        sent.EventType.Should().Be("SomeEvent");
        sent.Payload.Should().Equal(0x7B, 0xFF, 0x00);
        sent.MessageId.Should().Be(message.MessageId.ToString());
        sent.CorrelationId.Should().Be("request-1");
        relay.Store.Updates.Should().Equal(new Update("published", 1, message.LockId!.Value));
    }

    [Fact]
    public async Task Claim_TakesOneMessage_WithALeaseMuchLongerThanASend()
    {
        await using var relay = new RelayHost();
        relay.Store.Add(1);

        await relay.StartAsync();
        await WaitUntilAsync(() => relay.Store.Updates.Count == 1);

        relay.Store.Claims.Should().OnlyContain(claim =>
            claim.MaxMessages == 1 && claim.Lease >= TimeSpan.FromSeconds(60)); // a send takes 30 at most
    }

    [Fact]
    public async Task SendSucceeds_NextMessageFollowsWithoutWaiting()
    {
        await using var relay = new RelayHost(pollInterval: Never);
        relay.Store.Add(1);
        relay.Store.Add(2);

        await relay.StartAsync();
        await WaitUntilAsync(() => relay.Store.Updates.Count == 2);

        relay.Store.Updates.Select(update => (update.Action, update.Id))
            .Should().Equal(("published", 1), ("published", 2));
    }

    [Theory]
    [InlineData(false)] // the publisher reports a failure
    [InlineData(true)]  // the publisher throws
    public async Task SendFails_ReschedulesWithTheSameLock_AndIsNotMarkedPublished(bool throws)
    {
        await using var relay = new RelayHost(pollInterval: Never);
        var message = relay.Store.Add(1, attemptCount: 2);
        relay.Publisher.OnSend = (_, _) => throws
            ? throw new InvalidOperationException("send failed")
            : Task.FromResult(false);

        await relay.StartAsync();
        await WaitUntilAsync(() => relay.Store.Updates.Count == 1);

        relay.Store.Updates.Should().Equal(
            new Update("rescheduled", 1, message.LockId!.Value, TimeSpan.FromSeconds(20)));
        await WaitUntilAsync(() => relay.Logs.Any(log =>
            log.Level == LogLevel.Warning && log.Message.Contains(message.MessageId.ToString())));
    }

    [Theory]
    [InlineData(0, 5)]
    [InlineData(1, 10)]
    [InlineData(2, 20)]
    [InlineData(5, 160)]
    [InlineData(6, 300)]
    [InlineData(7, 300)]
    [InlineData(int.MaxValue, 300)]
    public void GetRetryDelay_DoublesUpToFiveMinutes(int failedAttempts, int expectedSeconds) =>
        OutboxRelayService.GetRetryDelay(failedAttempts).Should().Be(TimeSpan.FromSeconds(expectedSeconds));

    [Fact]
    public async Task RepeatedFailures_KeepTheMessageIdAndPayload_AndIncreaseTheDelay()
    {
        await using var relay = new RelayHost();
        var message = relay.Store.Add(1);
        relay.Store.RequeueRescheduled = true;
        relay.Publisher.OnSend = (_, attempt) => Task.FromResult(attempt == 4);

        await relay.StartAsync();
        await WaitUntilAsync(() => relay.Store.Updates.Count == 4);

        relay.Publisher.Sent.Should().HaveCount(4);
        relay.Publisher.Sent.Should().OnlyContain(sent =>
            sent.MessageId == message.MessageId.ToString() && sent.Payload.SequenceEqual(message.Payload));
        relay.Store.Updates.Select(update => update.Delay?.TotalSeconds).Should().Equal(5, 10, 20, null);
        relay.Store.Updates.Last().Action.Should().Be("published");
    }

    [Theory]
    [InlineData(false)] // another relay has the claim
    [InlineData(true)]  // the database fails
    public async Task MarkPublishedFails_IsLogged_AndTheMessageIsNotRescheduled(bool throws)
    {
        await using var relay = new RelayHost();
        var first = relay.Store.Add(1);
        relay.Store.Add(2);
        relay.Store.OnUpdate = update => update.Id != 1
            || (throws ? throw new InvalidOperationException("database unavailable") : false);

        await relay.StartAsync();
        await WaitUntilAsync(() => relay.Store.Updates.Count == 2);

        relay.Store.Updates.Select(update => (update.Action, update.Id))
            .Should().Equal(("published", 1), ("published", 2));
        relay.Logs.Should().Contain(log =>
            log.Level == (throws ? LogLevel.Error : LogLevel.Warning)
            && log.Message.Contains("mark as published") && log.Message.Contains(first.MessageId.ToString()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OneMessageFails_TheNextOneIsStillPublished(bool rescheduleFails)
    {
        await using var relay = new RelayHost();
        relay.Store.Add(1);
        relay.Store.Add(2);
        relay.Publisher.OnSend = (_, attempt) => Task.FromResult(attempt != 1);
        relay.Store.OnUpdate = update => update.Id == 1 && rescheduleFails
            ? throw new InvalidOperationException("database unavailable")
            : true;

        await relay.StartAsync();
        await WaitUntilAsync(() => relay.Store.Updates.Count == 2);

        relay.Store.Updates.Select(update => (update.Action, update.Id))
            .Should().Equal(("rescheduled", 1), ("published", 2));
        relay.Service.ExecuteTask!.IsCompleted.Should().BeFalse();
    }

    [Fact]
    public async Task ClaimFails_IsRetriedLater_AndDoesNotEndTheService()
    {
        await using var relay = new RelayHost();
        relay.Store.Add(1);
        relay.Store.OnClaim = claimNumber =>
        {
            if (claimNumber <= 2) throw new InvalidOperationException("database unavailable");
        };

        await relay.StartAsync();
        await WaitUntilAsync(() => relay.Store.Updates.Count == 1);

        relay.Logs.Count(log => log.Level == LogLevel.Error).Should().Be(2);
    }

    [Fact]
    public async Task PublisherCannotBeCreated_IsRetriedLater_WithoutClaimingAMessage()
    {
        var attempts = 0;
        await using var relay = new RelayHost(beforePublisher: () =>
        {
            if (Interlocked.Increment(ref attempts) <= 2) throw new InvalidOperationException("no client");
        });
        relay.Store.Add(1);

        await relay.StartAsync();
        await WaitUntilAsync(() => relay.Store.Updates.Count == 1);

        relay.Store.Updates.Should().ContainSingle().Which.Action.Should().Be("published");
    }

    [Theory]
    [InlineData("claim fails")]
    [InlineData("nothing due")]
    [InlineData("send fails")]
    [InlineData("update fails")]
    public async Task CycleWithoutAPublishedMessage_IsFollowedByAWait(string scenario)
    {
        await using var relay = new RelayHost(pollInterval: Never);
        if (scenario != "nothing due")
        {
            relay.Store.Add(1);
            relay.Store.Add(2);
        }

        relay.Store.OnClaim = _ =>
        {
            if (scenario == "claim fails") throw new InvalidOperationException("database unavailable");
        };
        relay.Publisher.OnSend = (_, _) => Task.FromResult(scenario != "send fails");
        relay.Store.OnUpdate = _ => scenario == "update fails"
            ? throw new InvalidOperationException("database unavailable")
            : true;

        await relay.StartAsync();
        await WaitUntilAsync(() => relay.Store.Claims.Count > 0);
        await Task.Delay(200); // a tight loop would claim many times

        relay.Store.Claims.Should().ContainSingle();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Shutdown_DuringASend_CancelsIt_AndLeavesTheMessageToItsLease(bool viaApplicationStopping)
    {
        await using var relay = new RelayHost();
        relay.Store.Add(1);
        relay.Publisher.OnSend = async (token, _) =>
        {
            await Task.Delay(System.Threading.Timeout.Infinite, token);
            return true;
        };
        await relay.StartAsync();
        await WaitUntilAsync(() => relay.Publisher.Sent.Count == 1);

        await relay.StopAsync(viaApplicationStopping);

        relay.Service.ExecuteTask!.IsCompletedSuccessfully.Should().BeTrue();
        relay.Store.Updates.Should().BeEmpty();
        relay.Logs.Should().NotContain(log => log.Level >= LogLevel.Warning);
    }

    [Fact]
    public async Task Shutdown_AfterTheMessageWasAccepted_StillMarksItPublished()
    {
        await using var relay = new RelayHost();
        relay.Store.Add(1);
        relay.Publisher.OnSend = (_, _) =>
        {
            relay.Lifetime.StopApplication();
            return Task.FromResult(true);
        };

        await relay.StartAsync();
        await relay.Service.ExecuteTask!.WaitAsync(Timeout);

        relay.Store.Updates.Should().ContainSingle().Which.Action.Should().Be("published");
        relay.Store.UpdateWasCancelled.Should().BeFalse();
    }

    [Fact]
    public async Task Shutdown_WhileWaiting_EndsAtOnce()
    {
        await using var relay = new RelayHost(pollInterval: Never);
        await relay.StartAsync();
        await WaitUntilAsync(() => relay.Store.Claims.Count == 1);

        await relay.StopAsync(viaApplicationStopping: false);

        relay.Service.ExecuteTask!.IsCompletedSuccessfully.Should().BeTrue();
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + Timeout;
        while (!condition())
        {
            DateTime.UtcNow.Should().BeBefore(deadline, "the relay should have reached the expected state");
            await Task.Delay(5);
        }
    }

    private sealed record Update(string Action, long Id, Guid LockId, TimeSpan? Delay = null);

    private sealed record SentMessage(string EventType, byte[] Payload, string MessageId, string CorrelationId);

    private sealed class RelayHost : IAsyncDisposable
    {
        private readonly ServiceProvider _services;
        private readonly ListLogger _logger = new();

        public RelayHost(TimeSpan? pollInterval = null, Action? beforePublisher = null)
        {
            _services = new ServiceCollection()
                .AddScoped<IOutboxStore>(_ => Store)
                .AddSingleton<IOutboxPublisher>(_ =>
                {
                    beforePublisher?.Invoke();
                    return Publisher;
                })
                .BuildServiceProvider(validateScopes: true);

            Service = new OutboxRelayService(
                _services.GetRequiredService<IServiceScopeFactory>(), Lifetime, _logger)
            {
                PollInterval = pollInterval ?? TimeSpan.FromMilliseconds(10)
            };
        }

        public FakeStore Store { get; } = new();
        public FakePublisher Publisher { get; } = new();
        public FakeLifetime Lifetime { get; } = new();
        public OutboxRelayService Service { get; }
        public IReadOnlyList<(LogLevel Level, string Message)> Logs => _logger.Entries.ToArray();

        public Task StartAsync() => Service.StartAsync(CancellationToken.None);

        public async Task StopAsync(bool viaApplicationStopping)
        {
            if (viaApplicationStopping)
            {
                Lifetime.StopApplication();
                await Service.ExecuteTask!.WaitAsync(Timeout);
            }

            await Service.StopAsync(CancellationToken.None).WaitAsync(Timeout);
        }

        public async ValueTask DisposeAsync()
        {
            await Service.StopAsync(CancellationToken.None).WaitAsync(Timeout);
            Service.Dispose();
            await _services.DisposeAsync();
        }
    }

    /// <summary>Hands out each message once, or again after a reschedule if a test asks for it.</summary>
    private sealed class FakeStore : IOutboxStore
    {
        private readonly ConcurrentQueue<OutboxMessage> _due = new();
        private readonly ConcurrentDictionary<long, OutboxMessage> _all = new();
        private readonly ConcurrentQueue<(int MaxMessages, TimeSpan Lease)> _claims = new();
        private readonly ConcurrentQueue<Update> _updates = new();

        public Action<int> OnClaim { get; set; } = _ => { };
        public Func<Update, bool> OnUpdate { get; set; } = _ => true;
        public bool RequeueRescheduled { get; set; }
        public bool UpdateWasCancelled { get; private set; }
        public IReadOnlyList<(int MaxMessages, TimeSpan Lease)> Claims => _claims.ToArray();
        public IReadOnlyList<Update> Updates => _updates.ToArray();

        public OutboxMessage Add(
            long id,
            int attemptCount = 0,
            byte[]? payload = null,
            string eventType = "QuotePublished",
            string correlationId = "correlation-1")
        {
            var message = new OutboxMessage(
                Guid.NewGuid(), eventType, payload ?? [1, 2, 3], correlationId, DateTime.UtcNow);
            Set(message, nameof(OutboxMessage.Id), id);
            Set(message, nameof(OutboxMessage.AttemptCount), attemptCount);
            Set(message, nameof(OutboxMessage.LockId), (Guid?)Guid.NewGuid());
            _all[id] = message;
            _due.Enqueue(message);
            return message;
        }

        public Task<IReadOnlyList<OutboxMessage>> ClaimAsync(
            int maxMessages, TimeSpan lease, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _claims.Enqueue((maxMessages, lease));
            OnClaim(_claims.Count);
            return Task.FromResult<IReadOnlyList<OutboxMessage>>(_due.TryDequeue(out var message) ? [message] : []);
        }

        public Task<bool> MarkPublishedAsync(long id, Guid lockId, CancellationToken cancellationToken) =>
            RecordAsync(new Update("published", id, lockId), cancellationToken);

        public async Task<bool> RescheduleAsync(
            long id, Guid lockId, TimeSpan delay, CancellationToken cancellationToken)
        {
            var updated = await RecordAsync(new Update("rescheduled", id, lockId, delay), cancellationToken);
            if (updated && RequeueRescheduled)
            {
                var message = _all[id];
                Set(message, nameof(OutboxMessage.AttemptCount), message.AttemptCount + 1);
                _due.Enqueue(message);
            }

            return updated;
        }

        private Task<bool> RecordAsync(Update update, CancellationToken cancellationToken)
        {
            UpdateWasCancelled |= cancellationToken.IsCancellationRequested;
            _updates.Enqueue(update);
            return Task.FromResult(OnUpdate(update));
        }

        // Only the database sets these properties.
        private static void Set(OutboxMessage message, string property, object? value) =>
            typeof(OutboxMessage).GetProperty(property)!.SetValue(message, value);
    }

    private sealed class FakePublisher : IOutboxPublisher
    {
        private readonly ConcurrentQueue<SentMessage> _sent = new();

        /// <summary>Gets the token and the number of the send, starting at 1.</summary>
        public Func<CancellationToken, int, Task<bool>> OnSend { get; set; } = (_, _) => Task.FromResult(true);

        public IReadOnlyList<SentMessage> Sent => _sent.ToArray();

        public Task<bool> PublishOutboxMessageAsync(
            string eventType, byte[] payload, string messageId, string correlationId,
            CancellationToken cancellationToken)
        {
            _sent.Enqueue(new SentMessage(eventType, payload.ToArray(), messageId, correlationId));
            return OnSend(cancellationToken, _sent.Count);
        }
    }

    private sealed class FakeLifetime : IHostApplicationLifetime
    {
        private readonly CancellationTokenSource _stopping = new();

        public CancellationToken ApplicationStarted => CancellationToken.None;
        public CancellationToken ApplicationStopping => _stopping.Token;
        public CancellationToken ApplicationStopped => CancellationToken.None;

        public void StopApplication() => _stopping.Cancel();
    }

    private sealed class ListLogger : ILogger<OutboxRelayService>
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
