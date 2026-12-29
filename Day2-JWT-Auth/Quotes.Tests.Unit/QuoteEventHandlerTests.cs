using FluentAssertions;
using NSubstitute;
using QuotesApi.Messaging;
using QuotesApi.Models;
using QuotesApi.Repositories;

namespace Quotes.Tests.Unit;

public class QuoteEventHandlerTests
{
    private static readonly QuotePublishedEvent Event = QuotePublishedEvent.ForQuote(5);

    [Fact]
    public async Task Audit_RecordsTheReceivedEvent()
    {
        var result = await new QuoteAuditHandler().HandleAsync(Event, CancellationToken.None);

        result.Should().Be("Publish event received for quote 5 (schema version 1)");
    }

    [Fact]
    public async Task Statistics_CountsWordsAndCharacters_WithoutStoringTheText()
    {
        // Repeated spaces and line breaks separate words but are not words.
        var quote = Quote.Create("Author", "To be,  or not\nto be").Value;
        var repository = Substitute.For<IQuoteRepository>();
        repository.GetByIdAsync(5, Arg.Any<CancellationToken>()).Returns(quote);

        var result = await new QuoteStatisticsHandler(repository).HandleAsync(Event, CancellationToken.None);

        // An unsaved quote has ID 0.
        result.Should().Be("Quote 0: 6 words, 20 characters");
    }

    [Fact]
    public async Task Statistics_DeletedQuote_IsAResultAndNotAFailure()
    {
        var repository = Substitute.For<IQuoteRepository>();
        repository.GetByIdAsync(5, Arg.Any<CancellationToken>()).Returns((Quote?)null);

        var result = await new QuoteStatisticsHandler(repository).HandleAsync(Event, CancellationToken.None);

        result.Should().Be("Quote 5 no longer exists");
    }

    [Fact]
    public async Task Results_ForTheLargestValues_FitTheColumn()
    {
        var quoteEvent = QuotePublishedEvent.ForQuote(int.MaxValue);
        var repository = Substitute.For<IQuoteRepository>();
        repository.GetByIdAsync(int.MaxValue, Arg.Any<CancellationToken>())
            .Returns(Quote.Create("Author", new string('a', Quote.MaxTextLength)).Value);

        var audit = await new QuoteAuditHandler().HandleAsync(quoteEvent, CancellationToken.None);
        var statistics = await new QuoteStatisticsHandler(repository).HandleAsync(quoteEvent, CancellationToken.None);

        audit.Length.Should().BeLessThanOrEqualTo(ProcessedMessage.MaxResultLength);
        statistics.Length.Should().BeLessThanOrEqualTo(ProcessedMessage.MaxResultLength);
    }
}
