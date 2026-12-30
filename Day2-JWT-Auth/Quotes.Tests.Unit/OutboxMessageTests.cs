using FluentAssertions;
using QuotesApi.Models;

namespace Quotes.Tests.Unit;

public class OutboxMessageTests
{
    private static readonly Guid MessageId = Guid.Parse("5f0c2f4e-8a51-4d0e-9b1c-3f6f2f1f7a11");
    private static readonly DateTime OccurredAt = new(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Constructor_ValidValues_CreatesAPendingMessageThatIsDueAtOnce()
    {
        var message = new OutboxMessage(MessageId, "QuotePublished", [1, 2, 3], "correlation-1", OccurredAt);

        message.MessageId.Should().Be(MessageId);
        message.EventType.Should().Be("QuotePublished");
        message.Payload.Should().Equal(1, 2, 3);
        message.CorrelationId.Should().Be("correlation-1");
        message.OccurredAt.Should().Be(OccurredAt);
        message.NextAttemptAt.Should().Be(OccurredAt);
        message.AttemptCount.Should().Be(0);
        message.LockedUntil.Should().BeNull();
        message.LockId.Should().BeNull();
        message.PublishedAt.Should().BeNull();
    }

    [Fact]
    public void Constructor_TextAtTheMaximumLength_IsAccepted()
    {
        var eventType = new string('e', OutboxMessage.MaxEventTypeLength);
        var correlationId = new string('c', OutboxMessage.MaxCorrelationIdLength);

        var message = Create(eventType: eventType, correlationId: correlationId);

        message.EventType.Should().Be(eventType);
        message.CorrelationId.Should().Be(correlationId);
    }

    [Fact]
    public void Constructor_EmptyMessageId_Throws() =>
        ShouldReject(() => Create(messageId: Guid.Empty), "messageId");

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Constructor_EmptyEventType_Throws(string eventType) =>
        ShouldReject(() => Create(eventType: eventType), "eventType");

    [Fact]
    public void Constructor_EventTypeTooLong_Throws() =>
        ShouldReject(
            () => Create(eventType: new string('e', OutboxMessage.MaxEventTypeLength + 1)), "eventType");

    [Fact]
    public void Constructor_NullPayload_Throws()
    {
        var create = () => new OutboxMessage(MessageId, "QuotePublished", null!, "correlation-1", OccurredAt);

        create.Should().Throw<ArgumentNullException>().Which.ParamName.Should().Be("payload");
    }

    [Fact]
    public void Constructor_EmptyPayload_Throws() =>
        ShouldReject(() => Create(payload: []), "payload");

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Constructor_EmptyCorrelationId_Throws(string correlationId) =>
        ShouldReject(() => Create(correlationId: correlationId), "correlationId");

    [Fact]
    public void Constructor_CorrelationIdTooLong_Throws() =>
        ShouldReject(
            () => Create(correlationId: new string('c', OutboxMessage.MaxCorrelationIdLength + 1)),
            "correlationId");

    [Theory]
    [InlineData(DateTimeKind.Local)]
    [InlineData(DateTimeKind.Unspecified)]
    public void Constructor_OccurredAtNotUtc_Throws(DateTimeKind kind) =>
        ShouldReject(() => Create(occurredAt: DateTime.SpecifyKind(OccurredAt, kind)), "occurredAt");

    [Fact]
    public void Payload_InputArrayChangedAfterConstruction_KeepsTheOriginalBytes()
    {
        byte[] input = [1, 2, 3];
        var message = Create(payload: input);

        input[0] = 99;

        message.Payload.Should().Equal(1, 2, 3);
    }

    private static OutboxMessage Create(
        Guid? messageId = null,
        string eventType = "QuotePublished",
        byte[]? payload = null,
        string correlationId = "correlation-1",
        DateTime? occurredAt = null) =>
        new(messageId ?? MessageId, eventType, payload ?? [1, 2, 3], correlationId, occurredAt ?? OccurredAt);

    private static void ShouldReject(Func<OutboxMessage> create, string parameterName) =>
        create.Should().Throw<ArgumentException>().Which.ParamName.Should().Be(parameterName);
}
