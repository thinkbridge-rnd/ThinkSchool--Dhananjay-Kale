using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using QuotesApi.Auth;
using QuotesApi.Infrastructure;
using System.Security.Principal;

namespace QuotesApi.Tests;

public sealed class AuthenticationExtensionsTests
{
    [Fact]
    public void Selector_WithoutEntraConfiguration_UsesInternalScheme()
    {
        using var app = CreateApplication(includeEntraSettings: false);
        var options = app.Services
            .GetRequiredService<IOptionsMonitor<PolicySchemeOptions>>()
            .Get("SmartJwt");
        var selector = options.ForwardDefaultSelector!;
        var context = new DefaultHttpContext();

        Assert.Equal("InternalJwt", selector(context));

        context.Request.Headers.Authorization = "Bearer not-a-jwt";
        Assert.Equal("InternalJwt", selector(context));

        var entraOptions = app.Services
            .GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get("EntraJwt");
        Assert.Null(entraOptions.Authority);
    }

    [Fact]
    public void Selector_WithEntraConfiguration_RoutesByTokenIssuer()
    {
        using var app = CreateApplication(includeEntraSettings: true);
        var options = app.Services
            .GetRequiredService<IOptionsMonitor<PolicySchemeOptions>>()
            .Get("SmartJwt");
        var selector = options.ForwardDefaultSelector!;
        var context = new DefaultHttpContext();

        context.Request.Headers.Authorization = "Bearer not-a-jwt";
        Assert.Equal("InternalJwt", selector(context));

        context.Request.Headers.Authorization = "Bearer a.b.c";
        Assert.Equal("InternalJwt", selector(context));

        context.Request.Headers.Authorization =
            $"Bearer {CreateReadableToken("https://sts.windows.net/test-tenant/")}";
        Assert.Equal("EntraJwt", selector(context));

        context.Request.Headers.Authorization =
            $"Bearer {CreateReadableToken(AuthTestHelpers.Issuer)}";
        Assert.Equal("InternalJwt", selector(context));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Digest")]
    public async Task NonBearerAuthorization_WithEntraConfiguration_UsesInternalSchemeAndStaysAnonymous(
        string? authorizationScheme)
    {
        using var app = CreateApplication(includeEntraSettings: true);
        using var scope = app.Services.CreateScope();
        var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };

        // "Digest " is as long as "Bearer ", so without the Bearer check the selector
        // would read this Entra-issued token and route the request to Entra.
        if (authorizationScheme is not null)
        {
            var entraToken = CreateReadableToken("https://sts.windows.net/test-tenant/");
            context.Request.Headers.Authorization = $"{authorizationScheme} {entraToken}";
        }

        var selector = app.Services
            .GetRequiredService<IOptionsMonitor<PolicySchemeOptions>>()
            .Get("SmartJwt")
            .ForwardDefaultSelector!;

        Assert.Equal("InternalJwt", selector(context));

        var result = await context.AuthenticateAsync();

        Assert.True(result.None);
        Assert.Null(result.Principal);
    }

    [Fact]
    public async Task EntraOnTokenValidated_AddsIndividualScopesWithoutDuplicates()
    {
        using var app = CreateApplication(includeEntraSettings: true);
        var options = app.Services
            .GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get("EntraJwt");
        var identity = new ClaimsIdentity(
        [
            new Claim("scp", "quotes.write  collections.write"),
            new Claim("scope", "quotes.write")
        ],
        "test");
        var context = CreateTokenValidatedContext(options, identity);

        await options.Events.OnTokenValidated(context);

        Assert.Equal(
            ["quotes.write", "collections.write"],
            identity.FindAll("scope").Select(claim => claim.Value).ToArray());
    }

    [Fact]
    public async Task EntraOnTokenValidated_LeavesPrincipalWithoutScpUnchanged()
    {
        using var app = CreateApplication(includeEntraSettings: true);
        var options = app.Services
            .GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get("EntraJwt");
        var identity = new ClaimsIdentity(
            [new Claim("scope", "quotes.read")],
            "test");
        var context = CreateTokenValidatedContext(options, identity);

        await options.Events.OnTokenValidated(context);

        Assert.Equal("quotes.read", Assert.Single(identity.FindAll("scope")).Value);
    }

    private static WebApplication CreateApplication(bool includeEntraSettings)
    {
        var builder = WebApplication.CreateBuilder();
        var settings = new Dictionary<string, string?>
        {
            ["Jwt:Issuer"] = AuthTestHelpers.Issuer,
            ["Jwt:Audience"] = AuthTestHelpers.Audience,
            ["Jwt:Key"] = AuthTestHelpers.Key,
            ["Entra:TenantId"] = includeEntraSettings ? "test-tenant" : string.Empty,
            ["Entra:Audience"] = includeEntraSettings ? "api://quotes" : string.Empty
        };

        builder.Configuration.AddInMemoryCollection(settings);
        builder.AddJwtAuthentication();

        return builder.Build();
    }

    private static string CreateReadableToken(string issuer) =>
        new JsonWebTokenHandler().CreateToken(
            new SecurityTokenDescriptor
            {
                Issuer = issuer,
                Audience = "api://quotes",
                Subject = new ClaimsIdentity(),
                Expires = DateTime.UtcNow.AddMinutes(5),
                SigningCredentials = new SigningCredentials(
                    TokenService.CreateSigningKey(AuthTestHelpers.Key),
                    SecurityAlgorithms.HmacSha256)
            });

    private static TokenValidatedContext CreateTokenValidatedContext(
        JwtBearerOptions options,
        ClaimsIdentity identity) =>
        new(
            new DefaultHttpContext(),
            new AuthenticationScheme(
                "EntraJwt",
                displayName: null,
                typeof(JwtBearerHandler)),
            options)
        {
            Principal = new ClaimsPrincipal(identity)
        };

    [Fact]
    public async Task EntraOnTokenValidated_LeavesPrincipalWithoutClaimsIdentityUnchanged()
    {
        using var app = CreateApplication(includeEntraSettings: true);
        var options = app.Services
            .GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get("EntraJwt");

        var principal = new ClaimsPrincipal(new GenericIdentity("test"));
        var context = new TokenValidatedContext(
            new DefaultHttpContext(),
            new AuthenticationScheme(
                "EntraJwt",
                displayName: null,
                typeof(JwtBearerHandler)),
            options)
        {
            Principal = principal
        };

        await options.Events.OnTokenValidated(context);

        Assert.IsNotType<ClaimsIdentity>(principal.Identity);
    }
    [Fact]
    public async Task EntraOnTokenValidated_LeavesPrincipalWithoutIdentityUnchanged()
    {
        using var app = CreateApplication(includeEntraSettings: true);
        var options = app.Services
            .GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get("EntraJwt");

        var principal = new ClaimsPrincipal();
        var context = new TokenValidatedContext(
            new DefaultHttpContext(),
            new AuthenticationScheme(
                "EntraJwt",
                displayName: null,
                typeof(JwtBearerHandler)),
            options)
        {
            Principal = principal
        };

        await options.Events.OnTokenValidated(context);

        Assert.Null(principal.Identity);
    }
}
