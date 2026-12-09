using Microsoft.AspNetCore.Authorization;

namespace AuthorizationApi.Authorization;

public sealed class CanDeleteOwnCollectionRequirement
    : IAuthorizationRequirement;