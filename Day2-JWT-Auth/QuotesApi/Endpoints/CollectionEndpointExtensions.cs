
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using QuotesApi.Abstractions;
using QuotesApi.Auth;
using QuotesApi.Contracts;
using QuotesApi.Models;
using QuotesApi.Repositories;

namespace QuotesApi.Endpoints;

public static class CollectionEndpointExtensions
{
    public static WebApplication MapCollectionEndpoints(this WebApplication app)
    {
        var collections = app.MapGroup("/api/collections")
            .WithTags("Collections")
            .RequireAuthorization(ApiPolicies.CollectionsWrite);

        // Create collection
        collections.MapPost("", async (
            CreateCollectionRequest request,
            ClaimsPrincipal user,
            ICollectionRepository repository,
            ICollectionNameFormatter formatter,
            CancellationToken cancellationToken) =>
        {
            if (!int.TryParse(
                    user.FindFirst(JwtRegisteredClaimNames.Sub)?.Value,
                    out var ownerId) || ownerId <= 0)
            {
                return Results.Forbid();
            }

            var formattedName = formatter.Format(request.Name);
            var collection = new Collection(formattedName, ownerId);

            await repository.AddAsync(collection, cancellationToken);

            return Results.Created(
                $"/api/collections/{collection.Id}",
                ToResponse(collection));
        });

        // Add quote to collection
        collections.MapPost("/{id:int}/items", async (
            int id,
            AddCollectionItemRequest request,
            ClaimsPrincipal user,
            ICollectionRepository repository,
            IClock clock,
            CancellationToken cancellationToken) =>
        {
            var collection = await repository.GetByIdAsync(
                id, cancellationToken);

            if (collection is null)
                return Results.NotFound();

            if (!int.TryParse(
                    user.FindFirst(JwtRegisteredClaimNames.Sub)?.Value,
                    out var ownerId) || collection.OwnerId != ownerId)
            {
                return Results.Forbid();
            }

            collection.AddItem(
                request.QuoteId,
                clock.UtcNow.UtcDateTime);

            await repository.UpdateAsync(
                collection, cancellationToken);

            return Results.Ok(ToResponse(collection));
        });

        // Remove quote from collection
        collections.MapDelete("/{id:int}/items/{quoteId:int}", async (
            int id,
            int quoteId,
            ClaimsPrincipal user,
            ICollectionRepository repository,
            CancellationToken cancellationToken) =>
        {
            var collection = await repository.GetByIdAsync(
                id, cancellationToken);

            if (collection is null)
                return Results.NotFound();

            if (!int.TryParse(
                    user.FindFirst(JwtRegisteredClaimNames.Sub)?.Value,
                    out var ownerId) || collection.OwnerId != ownerId)
            {
                return Results.Forbid();
            }

            collection.RemoveItem(quoteId);

            await repository.UpdateAsync(
                collection, cancellationToken);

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
                .Select(item => new CollectionItemResponse(
                    item.QuoteId,
                    item.AddedAt))
                .ToArray()
        );
}
