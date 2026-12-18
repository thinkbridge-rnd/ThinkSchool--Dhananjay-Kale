using CollectionsApi.Contracts;
using CollectionsApi.Domain;
using CollectionsApi.Repositories;

namespace CollectionsApi.Endpoints;

/// <summary>
/// ASP.NET Core supplies ICollectionRepository and TimeProvider to these handlers from the
/// request's DI scope. The handlers never reference CollectionRepository or the DbContext.
/// </summary>
public static class CollectionEndpoints
{
    public static IEndpointRouteBuilder MapCollectionEndpoints(this IEndpointRouteBuilder app)
    {
        var collections = app.MapGroup("/api/collections");

        collections.MapPost("", CreateAsync);
        collections.MapGet("/{id:int}", GetByIdAsync);
        collections.MapPost("/{id:int}/items", AddItemAsync);
        collections.MapDelete("/{id:int}/items/{quoteId:int}", RemoveItemAsync);

        return app;
    }

    private static async Task<IResult> CreateAsync(
        CreateCollectionRequest request,
        ICollectionRepository repository,
        CancellationToken cancellationToken)
    {
        var collection = new Collection(request.Name, request.OwnerId);

        await repository.AddAsync(collection, cancellationToken);

        return Results.Created($"/api/collections/{collection.Id}", ToResponse(collection));
    }

    private static async Task<IResult> GetByIdAsync(
        int id,
        ICollectionRepository repository,
        CancellationToken cancellationToken)
    {
        var collection = await repository.GetByIdAsync(id, cancellationToken);

        return collection is null ? CollectionNotFound(id) : Results.Ok(ToResponse(collection));
    }

    private static async Task<IResult> AddItemAsync(
        int id,
        AddCollectionItemRequest request,
        ICollectionRepository repository,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var collection = await repository.GetByIdAsync(id, cancellationToken);

        if (collection is null)
            return CollectionNotFound(id);

        collection.AddItem(request.QuoteId, timeProvider.GetUtcNow());

        await repository.UpdateAsync(collection, cancellationToken);

        return Results.Ok(ToResponse(collection));
    }

    private static async Task<IResult> RemoveItemAsync(
        int id,
        int quoteId,
        ICollectionRepository repository,
        CancellationToken cancellationToken)
    {
        var collection = await repository.GetByIdAsync(id, cancellationToken);

        if (collection is null)
            return CollectionNotFound(id);

        collection.RemoveItem(quoteId);

        await repository.UpdateAsync(collection, cancellationToken);

        return Results.NoContent();
    }

    private static IResult CollectionNotFound(int id) =>
        Results.Problem(
            statusCode: StatusCodes.Status404NotFound,
            title: "Collection not found.",
            detail: $"Collection {id} does not exist.");

    private static CollectionResponse ToResponse(Collection collection) =>
        new(
            collection.Id,
            collection.Name,
            collection.OwnerId,
            collection.Items
                .Select(item => new CollectionItemResponse(item.QuoteId, item.AddedAt))
                .ToArray());
}
