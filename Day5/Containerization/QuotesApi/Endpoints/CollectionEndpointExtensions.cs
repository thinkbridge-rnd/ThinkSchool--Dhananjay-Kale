using Microsoft.AspNetCore.Http.HttpResults;
using QuotesApi.Contracts;
using QuotesApi.Models;
using QuotesApi.Repositories;
using QuotesApi.Abstractions;

namespace QuotesApi.Endpoints;

public static class CollectionEndpointExtensions
{
    public static WebApplication MapCollectionEndpoints(this WebApplication app)
    {
        var collections = app.MapGroup("/api/collections")
            .WithTags("Collections");

        // Create collection
        collections.MapPost("", async (
            CreateCollectionRequest request,
            ICollectionRepository repository,
            ICollectionNameFormatter formatter,
            CancellationToken cancellationToken) =>
        {
            var formattedName = formatter.Format(request.Name);
            var collection = new Collection(formattedName, request.OwnerId);

            await repository.AddAsync(collection, cancellationToken);

            return Results.Created(
                $"/api/collections/{collection.Id}",
                ToResponse(collection));
        });

        // Add quote to collection
        collections.MapPost("/{id:int}/items", async (
        int id,
        AddCollectionItemRequest request,
        ICollectionRepository repository,
        IClock clock,
        CancellationToken cancellationToken) =>
        {
            var collection = await repository.GetByIdAsync(id, cancellationToken);

            if (collection is null)
                return Results.NotFound();

            collection.AddItem(request.QuoteId, clock.UtcNow.UtcDateTime);

            await repository.UpdateAsync(collection, cancellationToken);

            return Results.Ok(ToResponse(collection));
        });

        // Remove quote from collection
        collections.MapDelete("/{id:int}/items/{quoteId:int}", async (
            int id,
            int quoteId,
            ICollectionRepository repository,
            CancellationToken cancellationToken) =>
        {
            var collection = await repository.GetByIdAsync(id, cancellationToken);

            if (collection is null)
                return Results.NotFound();

            collection.RemoveItem(quoteId);

            await repository.UpdateAsync(collection, cancellationToken);

            return Results.NoContent();
        });

        return app;
    }

    private static CollectionResponse ToResponse(Collection collection) =>
        new(
            collection.Id,
            collection.Name,
            collection.OwnerId,
            collection.Items
                .Select(item => new CollectionItemResponse(item.QuoteId, item.AddedAt))
                .ToArray()
        );
}