using System.Security.Claims;
using Microsoft.IdentityModel.JsonWebTokens;

namespace QuotesApi.Telemetry;

public static class UserTelemetry
{
    /// <summary>Key shown in Application Insights customDimensions.</summary>
    public const string UserIdKey = "UserId";

    /// <summary>
    /// Returns the validated token's subject, or null when the request is not
    /// authenticated. Only the subject is read; no other claim reaches telemetry.
    /// </summary>
    public static string? GetUserId(ClaimsPrincipal? user)
    {
        if (user?.Identity?.IsAuthenticated != true)
            return null;

        var userId = user.FindFirst(JwtRegisteredClaimNames.Sub)?.Value;

        return string.IsNullOrWhiteSpace(userId) ? null : userId;
    }
}
