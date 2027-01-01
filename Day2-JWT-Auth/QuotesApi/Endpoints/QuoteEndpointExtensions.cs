using QuotesApi.Contracts;
using Microsoft.AspNetCore.Http.HttpResults;
using QuotesApi.Models;
using QuotesApi.Repositories;
using QuotesApi.Auth;
using QuotesApi.Caching;


namespace QuotesApi.Endpoints;

public static class QuoteEndpointExtensions
{
    public const string CreateQuoteLoggerCategory = "QuotesApi.Endpoints.CreateQuote";

    public static WebApplication MapQuoteEndpoints(this WebApplication app)
    {
        var quotes = app.MapGroup("/api/quotes").WithTags("Quotes");

        quotes.MapGet("", async Task<Results<Ok<QuotePageResponse>, ValidationProblem>> (
            int? page,
            int? size,
            IQuoteRepository repository,
            QuotePageCache pageCache,
            CancellationToken cancellationToken) =>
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

            var response = await pageCache.GetPageAsync(
                currentPage,
                pageSize,
                async loadToken =>
                {
                    var result = await repository.GetPageAsync(currentPage, pageSize, loadToken);
                    return new QuotePageResponse(
                        result.Items.Select(ToResponse).ToArray(), currentPage, pageSize, result.TotalCount);
                },
                cancellationToken);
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
            QuotePageCache pageCache,
            CancellationToken cancellationToken) =>
        {
            var result = await repository.UpdateAuthorAsync(
                id,
                request.Author,
                cancellationToken);

            if (result is null)
            {
                return TypedResults.NotFound();
            }

            if (!result.IsSuccess)
            {
                return ToValidationProblem(result.Error!);
            }

            pageCache.Invalidate();
            return TypedResults.NoContent();
        })
        .WithName("UpdateQuote")
        .WithSummary("Update a quote's author by ID (Text cannot be changed)")
        .RequireAuthorization(ApiPolicies.QuotesWrite);

        quotes.MapPost("", async Task<Results<Created<QuoteResponse>, ValidationProblem>> (
            CreateQuoteRequest request,
            HttpContext httpContext,
            IQuoteRepository repository,
            QuotePageCache pageCache,
            ILoggerFactory loggerFactory,
            CancellationToken cancellationToken) =>
        {
            var logger = loggerFactory.CreateLogger(CreateQuoteLoggerCategory);
            logger.LogInformation("Received create-quote request");

            var result = Quote.Create(request.Author, request.Text);
            if (!result.IsSuccess)
            {
                logger.LogWarning(
                    "Quote validation failed for field {Field}", result.Error!.Field);
                return ToValidationProblem(result.Error!);
            }

            logger.LogInformation("Quote passed domain validation");

            var quote = await repository.CreateAsync(
                result.Value, httpContext.TraceIdentifier, cancellationToken);
            pageCache.Invalidate();
            logger.LogInformation("Quote {QuoteId} created", quote.Id);
            var response = ToResponse(quote);
            return TypedResults.Created($"/api/quotes/{quote.Id}", response);
        })
        .WithName("CreateQuote")
        .WithSummary("Create a quote")
        .ProducesValidationProblem()
        .RequireAuthorization(ApiPolicies.QuotesWrite);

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
            int id,
            IQuoteRepository repository,
            QuotePageCache pageCache,
            CancellationToken cancellationToken) =>
        {
            var deleted = await repository.DeleteAsync(id, cancellationToken);
            if (!deleted)
            {
                return TypedResults.NotFound();
            }

            pageCache.Invalidate();
            return TypedResults.NoContent();
        })
        .WithName("DeleteQuote")
        .WithSummary("Soft-delete a quote by ID")
        .RequireAuthorization(ApiPolicies.QuotesWrite);

        return app;
    }

    private static QuoteResponse ToResponse(Quote quote) =>
        new(quote.Id, quote.Author, quote.Text);

    private static ValidationProblem ToValidationProblem(DomainError error) =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]>
        {
            [error.Field] = [error.Message]
        });
}