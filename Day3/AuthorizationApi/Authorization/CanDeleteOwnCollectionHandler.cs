using System.Security.Claims;
using AuthorizationApi.Models;
using Microsoft.AspNetCore.Authorization;

namespace AuthorizationApi.Authorization;

public sealed class CanDeleteOwnCollectionHandler
    : AuthorizationHandler<CanDeleteOwnCollectionRequirement, CollectionResource>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        CanDeleteOwnCollectionRequirement requirement,
        CollectionResource resource)
    {
        var userId = context.User.FindFirstValue("sub");

        if (int.TryParse(userId, out var authenticatedUserId) &&
            authenticatedUserId == resource.OwnerId)
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}