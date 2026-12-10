using Microsoft.Extensions.Configuration;

namespace AuthorizationApi;

public static class JwtConfiguration
{
    public static (string Key, string Issuer, string Audience) ReadRequired(
        IConfiguration configuration)
    {
        var key = configuration["Jwt:Key"]
            ?? throw new InvalidOperationException("JWT key is missing.");

        var issuer = configuration["Jwt:Issuer"]
            ?? throw new InvalidOperationException("JWT issuer is missing.");

        var audience = configuration["Jwt:Audience"]
            ?? throw new InvalidOperationException("JWT audience is missing.");

        return (key, issuer, audience);
    }
}
