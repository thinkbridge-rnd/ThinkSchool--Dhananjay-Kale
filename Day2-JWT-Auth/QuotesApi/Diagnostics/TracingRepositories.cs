using System.Diagnostics;
using QuotesApi.Models;
using QuotesApi.Repositories;

namespace QuotesApi.Diagnostics;

// Runs one repository call inside a custom span and sets its status on both
// success and failure. The exception is always rethrown unchanged, so callers
// (endpoints, ApiExceptionHandler) behave exactly as without tracing.
internal static class TracedOperation
{
    public static async Task<T> RunAsync<T>(
        string spanName,
        string operation,
        Action<Activity>? tag,
        Func<Task<T>> body,
        Func<T, Activity?, string> describeResult)
    {
        using var activity = QuotesApiTelemetry.StartOperation(spanName, operation);
        if (activity is not null)
        {
            tag?.Invoke(activity);
        }

        try
        {
            var result = await body();
            activity.MarkSucceeded(describeResult(result, activity));
            return result;
        }
        catch (Exception exception)
        {
            activity.MarkFailed(exception);
            throw;
        }
    }

    public static async Task RunAsync(
        string spanName,
        string operation,
        Action<Activity>? tag,
        Func<Task> body)
    {
        await RunAsync<bool>(
            spanName,
            operation,
            tag,
            async () =>
            {
                await body();
                return true;
            },
            (_, _) => "ok");
    }
}

// Decorates the existing QuoteRepository with custom spans. Only safe tags are
// recorded: operation name, numeric quote id, page/size and result counts.
// Author, quote text and user identity are never put on spans.
public sealed class TracingQuoteRepository(IQuoteRepository inner) : IQuoteRepository
{
    public Task<(IReadOnlyList<Quote> Items, int TotalCount)> GetPageAsync(
        int page, int size, CancellationToken cancellationToken) =>
        TracedOperation.RunAsync(
            "quotes.get_page",
            "get_page",
            a => a.SetTag("quotes.page", page).SetTag("quotes.page_size", size),
            () => inner.GetPageAsync(page, size, cancellationToken),
            (r, a) =>
            {
                a?.SetTag(QuotesApiTelemetry.ResultCountTag, r.Items.Count);
                return "ok";
            });

    public Task<Quote?> GetByIdAsync(int id, CancellationToken cancellationToken) =>
        TracedOperation.RunAsync(
            "quotes.get_by_id",
            "get_by_id",
            a => a.SetTag(QuotesApiTelemetry.QuoteIdTag, id),
            () => inner.GetByIdAsync(id, cancellationToken),
            (q, a) => q is null ? "not_found" : "found");

    public Task<Quote> CreateAsync(
        Quote quote, string correlationId, CancellationToken cancellationToken) =>
        TracedOperation.RunAsync(
            "quotes.create",
            "create",
            null,
            () => inner.CreateAsync(quote, correlationId, cancellationToken),
            (created, a) =>
            {
                a?.SetTag(QuotesApiTelemetry.QuoteIdTag, created.Id);
                return "created";
            });

    public Task<bool> DeleteAsync(int id, CancellationToken cancellationToken) =>
        TracedOperation.RunAsync(
            "quotes.delete",
            "delete",
            a => a.SetTag(QuotesApiTelemetry.QuoteIdTag, id),
            () => inner.DeleteAsync(id, cancellationToken),
            (deleted, a) => deleted ? "deleted" : "not_found");

    public Task<Result<Quote>?> UpdateAuthorAsync(
        int id, string author, CancellationToken cancellationToken) =>
        TracedOperation.RunAsync(
            "quotes.update_author",
            "update_author",
            a => a.SetTag(QuotesApiTelemetry.QuoteIdTag, id),
            () => inner.UpdateAuthorAsync(id, author, cancellationToken),
            (r, a) => r is null ? "not_found" : r.IsSuccess ? "updated" : "validation_failed");
}

// Decorates the existing CollectionRepository with custom spans. The owner id
// (a user identifier) and the collection name are deliberately not tagged.
public sealed class TracingCollectionRepository(ICollectionRepository inner) : ICollectionRepository
{
    public Task<Collection?> GetByIdAsync(int id, CancellationToken cancellationToken) =>
        TracedOperation.RunAsync(
            "collections.get_by_id",
            "get_by_id",
            a => a.SetTag(QuotesApiTelemetry.CollectionIdTag, id),
            () => inner.GetByIdAsync(id, cancellationToken),
            (c, a) => c is null ? "not_found" : "found");

    public Task<Collection> AddAsync(Collection collection, CancellationToken cancellationToken) =>
        TracedOperation.RunAsync(
            "collections.add",
            "add",
            null,
            () => inner.AddAsync(collection, cancellationToken),
            (created, a) =>
            {
                a?.SetTag(QuotesApiTelemetry.CollectionIdTag, created.Id);
                return "created";
            });

    public Task UpdateAsync(Collection collection, CancellationToken cancellationToken) =>
        TracedOperation.RunAsync(
            "collections.update",
            "update",
            a => a.SetTag(QuotesApiTelemetry.CollectionIdTag, collection.Id)
                  .SetTag(QuotesApiTelemetry.ResultCountTag, collection.Items.Count),
            () => inner.UpdateAsync(collection, cancellationToken));

    public Task<bool> DeleteAsync(int id, CancellationToken cancellationToken) =>
        TracedOperation.RunAsync(
            "collections.delete",
            "delete",
            a => a.SetTag(QuotesApiTelemetry.CollectionIdTag, id),
            () => inner.DeleteAsync(id, cancellationToken),
            (deleted, a) => deleted ? "deleted" : "not_found");
}
