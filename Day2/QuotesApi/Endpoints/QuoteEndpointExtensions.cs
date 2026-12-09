using QuotesApi.Contracts;
using Microsoft.AspNetCore.Http.HttpResults;
using QuotesApi.Models;
using QuotesApi.Repositories;

namespace QuotesApi.Endpoints;

public static class QuoteEndpointExtensions
{
    public static WebApplication MapQuoteEndpoints(this WebApplication app)
    {
        var quotes = app.MapGroup("/api/quotes").WithTags("Quotes");

        quotes.MapGet("", async Task<Results<Ok<QuotePageResponse>, ValidationProblem>> (
            int? page, int? size, IQuoteRepository repository, CancellationToken cancellationToken) =>
        {
            var currentPage = page ?? 1;
            var pageSize = size ?? 20;
            var errors = new Dictionary<string, string[]>();
            if (currentPage < 1)
            {
                errors["page"] = ["Page must be greater than zero."];
            }
            if (pageSize is < 1 or > 100)
            {
                errors["size"] = ["Size must be between 1 and 100."];
            }
            if (errors.Count > 0)
            {
                return TypedResults.ValidationProblem(errors);
            }

            var result = await repository.GetPageAsync(currentPage, pageSize, cancellationToken);
            var response = new QuotePageResponse(
                result.Items.Select(ToResponse).ToArray(), currentPage, pageSize, result.TotalCount);
            return TypedResults.Ok(response);
        })
        .WithName("GetQuotes")
        .WithSummary("Get a page of quotes")
        .Produces<QuotePageResponse>();

        quotes.MapPut("/{id:int}",
        async Task<Results<NoContent, NotFound, ValidationProblem>> (
            int id,
            UpdateQuoteRequest request,
            IQuoteRepository repository,
            CancellationToken cancellationToken) =>
        {
            var authorError = Quote.ValidateAuthor(request.Author);
            if (authorError is not null)
            {
                return ToValidationProblem(authorError);
            }

            var updated = await repository.UpdateAuthorByIdAsync(
                id,
                request.Author!,
                cancellationToken
            );

            return updated
                ? TypedResults.NoContent()
                : TypedResults.NotFound();
        })
        .WithName("UpdateQuote")
        .WithSummary("Update a quote by ID");

        quotes.MapPost("", async Task<Results<Created<QuoteResponse>, ValidationProblem>> (
            CreateQuoteRequest request, IQuoteRepository repository, CancellationToken cancellationToken) =>
        {
            var creation = Quote.Create(request.Author, request.Text);
            if (creation is QuoteCreationResult.Failure failure)
            {
                return ToValidationProblem(failure.Error);
            }

            var quote = ((QuoteCreationResult.Success)creation).Quote;
            quote = await repository.CreateAsync(quote, cancellationToken);
            var response = ToResponse(quote);
            return TypedResults.Created($"/api/quotes/{quote.Id}", response);
        })
        .WithName("CreateQuote")
        .WithSummary("Create a quote")
        .ProducesValidationProblem();

        quotes.MapGet("/{id:int}", async Task<Results<Ok<QuoteResponse>, NotFound>> (
            int id, IQuoteRepository repository, CancellationToken cancellationToken) =>
        {
            var quote = await repository.GetByIdAsync(id, cancellationToken);
            return quote is null
                ? TypedResults.NotFound()
                : TypedResults.Ok(ToResponse(quote));
        })
        .WithName("GetQuoteById")
        .WithSummary("Get a quote by ID");

        quotes.MapDelete("/{id:int}", async Task<Results<NoContent, NotFound>> (
            int id, IQuoteRepository repository, CancellationToken cancellationToken) =>
        {
            var deleted = await repository.DeleteAsync(id, cancellationToken);
            return deleted ? TypedResults.NoContent() : TypedResults.NotFound();
        })
        .WithName("DeleteQuote")
        .WithSummary("Delete a quote by ID");

        return app;
    }

    private static QuoteResponse ToResponse(Quote quote) =>
        new(quote.Id, quote.Author, quote.Text);

    private static ValidationProblem ToValidationProblem(QuoteError error) =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]>
        {
            [error.Field] = [error.Message]
        });
}