
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using QuotesApi.Auth;

namespace QuotesApi.Infrastructure;

public static class AuthenticationExtensions
{
    private const string InternalScheme = "InternalJwt";
    private const string EntraScheme = "EntraJwt";
    private const string SmartScheme = "SmartJwt";

    public static WebApplicationBuilder AddJwtAuthentication(
        this WebApplicationBuilder builder)
    {
        var configuration = builder.Configuration;

        var tenantId = configuration["Entra:TenantId"];
        var audience = configuration["Entra:Audience"];

        var entraConfigured =
            !string.IsNullOrWhiteSpace(tenantId) &&
            !string.IsNullOrWhiteSpace(audience);

        var entraIssuer = entraConfigured
            ? $"https://sts.windows.net/{tenantId}/"
            : null;

        // Existing internal JWT configuration.
        builder.Services.AddOptions<JwtOptions>()
            .Bind(configuration.GetSection(JwtOptions.SectionName))
            .ValidateDataAnnotations()
            // Without this check, an old setting would be ignored without a warning.
            .Validate(
                _ => string.IsNullOrWhiteSpace(configuration["Jwt:AccessTokenMinutes"]),
                "Jwt:AccessTokenMinutes is no longer supported. Use Jwt:AccessTokenLifetime, for example 00:15:00.")
            .ValidateOnStart();

        builder.Services.AddSingleton<TokenService>();
        builder.Services.AddScoped<RefreshTokenService>();

        var authenticationBuilder = builder.Services
            .AddAuthentication(options =>
            {
                options.DefaultAuthenticateScheme = SmartScheme;
                options.DefaultChallengeScheme = SmartScheme;
            })
            .AddPolicyScheme(SmartScheme, "Select JWT scheme", options =>
            {
                options.ForwardDefaultSelector = context =>
                {
                    if (!entraConfigured)
                        return InternalScheme;

                    var authorization =
                        context.Request.Headers.Authorization.ToString();

                    if (!authorization.StartsWith(
                            "Bearer ",
                            StringComparison.OrdinalIgnoreCase))
                        return InternalScheme;

                    var token = authorization["Bearer ".Length..].Trim();

                    try
                    {
                        var handler = new JsonWebTokenHandler();

                        if (!handler.CanReadToken(token))
                            return InternalScheme;

                        var issuer = handler.ReadJsonWebToken(token).Issuer;

                        return string.Equals(
                            issuer,
                            entraIssuer,
                            StringComparison.OrdinalIgnoreCase)
                            ? EntraScheme
                            : InternalScheme;
                    }
                    catch
                    {
                        return InternalScheme;
                    }
                };
            })
            .AddJwtBearer(InternalScheme);

        // Preserve the existing HS256 validation for internal callers.
        builder.Services
            .AddOptions<JwtBearerOptions>(InternalScheme)
            .Configure<IOptions<JwtOptions>>((bearer, jwt) =>
            {
                bearer.MapInboundClaims = false;

                bearer.TokenValidationParameters =
                    new TokenValidationParameters
                    {
                        ValidateIssuer = true,
                        ValidIssuer = jwt.Value.Issuer,
                        ValidateAudience = true,
                        ValidAudience = jwt.Value.Audience,
                        ValidateIssuerSigningKey = true,
                        IssuerSigningKey =
                            TokenService.CreateSigningKey(jwt.Value.Key),
                        ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                        ValidateLifetime = true,
                        ClockSkew = TimeSpan.Zero
                    };
            });

        // Add Microsoft Entra ID validation.
        authenticationBuilder.AddJwtBearer(EntraScheme, options =>
        {
            if (entraConfigured)
            {
                options.Authority =
                    $"https://login.microsoftonline.com/{tenantId}";

                options.Audience = audience;

                options.MapInboundClaims = false;

                options.TokenValidationParameters =
                    new TokenValidationParameters
                    {
                        ValidateIssuer = true,
                        ValidIssuer = entraIssuer,
                        ValidateAudience = true,
                        ValidAudience = audience,
                        ValidateLifetime = true
                    };
            }

            // Convert Entra's space-separated scp claim into
            // individual scope claims for existing authorization policies.
            options.Events = new JwtBearerEvents
            {
                OnTokenValidated = context =>
                {
                    if (context.Principal?.Identity is ClaimsIdentity identity)
                    {
                        var scp = identity.FindFirst("scp")?.Value;

                        if (!string.IsNullOrWhiteSpace(scp))
                        {
                            foreach (var scope in scp.Split(
                                         ' ',
                                         StringSplitOptions.RemoveEmptyEntries))
                            {
                                if (!identity.HasClaim("scope", scope))
                                {
                                    identity.AddClaim(
                                        new Claim("scope", scope));
                                }
                            }
                        }
                    }

                    return Task.CompletedTask;
                }
            };
        });

        // Existing authorization policies remain unchanged.
        builder.Services.AddAuthorization(options =>
        {
            options.AddPolicy(ApiPolicies.QuotesWrite, policy =>
                policy.RequireAuthenticatedUser()
                    .RequireClaim("scope", ApiPolicies.QuotesWriteScope));

            options.AddPolicy(ApiPolicies.CollectionsWrite, policy =>
                policy.RequireAuthenticatedUser()
                    .RequireClaim("scope", ApiPolicies.CollectionsWriteScope));
        });

        return builder;
    }
}
