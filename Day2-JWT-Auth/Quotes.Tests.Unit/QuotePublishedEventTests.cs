using System.Text;
using FluentAssertions;
using QuotesApi.Messaging;

namespace Quotes.Tests.Unit;

public class QuotePublishedEventTests
{
    [Fact]
    public void Serialize_SameQuoteTwice_GivesIdenticalBytes()
    {
        // Consumers compare a hash of these bytes to recognise a legitimate retry.
        var first = QuotePublishedEvent.ForQuote(5).Serialize();
        var second = QuotePublishedEvent.ForQuote(5).Serialize();

        first.Should().Equal(second);
        Encoding.UTF8.GetString(first).Should().Be("""{"schemaVersion":1,"quoteId":5}""");
    }

    [Fact]
    public void Parse_SerializedEvent_ReturnsEqualEvent()
    {
        var quoteEvent = QuotePublishedEvent.ForQuote(5);

        QuotePublishedEvent.Parse(quoteEvent.Serialize()).Should().Be(quoteEvent);
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("not json")]
    [InlineData("""{"schemaVersion":1,"quoteId":""")] // cut off
    [InlineData("""{"schemaVersion":1}""")]
    [InlineData("""{"quoteId":5}""")]
    [InlineData("""{"schemaVersion":1,"quoteId":"five"}""")]
    [InlineData("""{"schemaVersion":1,"quoteId":null}""")]
    public void Parse_MalformedBody_IsInvalidPayload(string body) =>
        ReasonFor(body).Should().Be("InvalidPayload");

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void Parse_OtherSchemaVersion_IsUnsupported(int version) =>
        ReasonFor($$"""{"schemaVersion":{{version}},"quoteId":5}""").Should().Be("UnsupportedSchemaVersion");

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Parse_QuoteIdNotPositive_IsInvalidQuoteId(int quoteId) =>
        ReasonFor($$"""{"schemaVersion":1,"quoteId":{{quoteId}}}""").Should().Be("InvalidQuoteId");

    [Fact]
    public void Parse_MalformedBody_DescriptionDoesNotContainTheBody()
    {
        var parse = () => QuotePublishedEvent.Parse("private-content"u8);

        parse.Should().Throw<PoisonMessageException>().Which.Description.Should().NotContain("private-content");
    }

    private static string ReasonFor(string body)
    {
        var parse = () => QuotePublishedEvent.Parse(Encoding.UTF8.GetBytes(body));
        return parse.Should().Throw<PoisonMessageException>().Which.Reason;
    }
}
