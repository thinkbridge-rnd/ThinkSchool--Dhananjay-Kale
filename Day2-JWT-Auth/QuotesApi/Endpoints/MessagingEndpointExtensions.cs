using Microsoft.AspNetCore.Http.HttpResults;
using QuotesApi.Abstractions.Messaging;
using QuotesApi.Auth;
using QuotesApi.Contracts;
using QuotesApi.Messaging;
using QuotesApi.Repositories;

namespace QuotesApi.Endpoints;

public static class MessagingEndpointExtensions
{
    public static WebApplication MapMessagingEndpoints(this WebApplication app)
    {
        var messaging = app.MapGroup("/api/messaging")
            .WithTags("Messaging")
            .RequireAuthorization(ApiPolicies.QuotesWrite);

        messaging.MapPost("/quotes/{id:int}/publish",
            async Task<Results<Accepted<MessageAcceptedResponse>, NotFound, ProblemHttpResult>> (
                int id,
                PublishQuoteRequest? request,
                HttpContext httpContext,
                IQuoteRepository repository,
                IQuoteEventPublisher publisher,
                ServiceBusOptions options,
                CancellationToken cancellationToken) =>
        {
            var quote = await repository.GetByIdAsync(id, cancellationToken);
            if (quote is null)
            {
                return TypedResults.NotFound();
            }

            var messageId = request?.MessageId ?? Guid.NewGuid();
            var published = await publisher.PublishAsync(
                QuotePublishedEvent.ForQuote(quote.Id),
                messageId.ToString(),
                httpContext.TraceIdentifier,
                cancellationToken);

            return published ? Accepted(messageId) : Unavailable(messageId, options);
        })
        .WithName("PublishQuote")
        .WithSummary("Publish a quote event to the Service Bus topic")
        .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        if (app.Environment.IsDevelopment())
        {
            messaging.MapPost("/poison",
                async Task<Results<Accepted<MessageAcceptedResponse>, ProblemHttpResult>> (
                    HttpContext httpContext,
                    IPoisonMessagePublisher publisher,
                    ServiceBusOptions options,
                    CancellationToken cancellationToken) =>
            {
                var messageId = Guid.NewGuid();
                var published = await publisher.PublishPoisonMessageAsync(
                    messageId.ToString(), httpContext.TraceIdentifier, cancellationToken);

                return published ? Accepted(messageId) : Unavailable(messageId, options);
            })
            .WithName("PublishPoisonMessage")
            .WithSummary("Publish a malformed message to demonstrate the dead-letter queue (Development only)")
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);
        }

        return app;
    }

    private static Accepted<MessageAcceptedResponse> Accepted(Guid messageId) =>
        TypedResults.Accepted((string?)null, new MessageAcceptedResponse(messageId));

    private static ProblemHttpResult Unavailable(Guid messageId, ServiceBusOptions options) =>
        TypedResults.Problem(
            title: "Messaging unavailable.",
            detail: options.Enabled
                ? "Service Bus could not be reached. The message may still have arrived, " +
                  "so retry with the same message ID."
                : "Service Bus messaging is disabled, so publishing is unavailable. The message was not sent.",
            statusCode: StatusCodes.Status503ServiceUnavailable,
            extensions: new Dictionary<string, object?> { ["messageId"] = messageId });
}
