using System.Text;
using AuthorizationApi.Authorization;
using AuthorizationApi.Models;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

// JWT authentication
var jwtKey = builder.Configuration["Jwt:Key"]
    ?? throw new InvalidOperationException("JWT key is missing.");

var jwtIssuer = builder.Configuration["Jwt:Issuer"]
    ?? throw new InvalidOperationException("JWT issuer is missing.");

var jwtAudience = builder.Configuration["Jwt:Audience"]
    ?? throw new InvalidOperationException("JWT audience is missing.");

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.MapInboundClaims = false;

        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwtIssuer,
            ValidateAudience = true,
            ValidAudience = jwtAudience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(
                Encoding.UTF8.GetBytes(jwtKey)),
            ValidateLifetime = true,
            ClockSkew = TimeSpan.Zero
        };
    });

// Register custom authorization handler
builder.Services.AddSingleton<
    IAuthorizationHandler,
    CanDeleteOwnCollectionHandler>();

// Register authorization policies
builder.Services.AddAuthorization(options =>
{
    // Policy 1: Claim-based authorization
    options.AddPolicy("can-edit-quotes", policy =>
    {
        policy.RequireAuthenticatedUser();
        policy.RequireClaim("scope", "quotes.write");
    });

    // Policy 2: Resource-based authorization
    options.AddPolicy("can-delete-own-collection", policy =>
    {
        policy.RequireAuthenticatedUser();
        policy.AddRequirements(
            new CanDeleteOwnCollectionRequirement());
    });
});

var app = builder.Build();

app.UseAuthentication();
app.UseAuthorization();

// Demo endpoint: requires quotes.write scope
app.MapGet("/quotes/edit", () =>
{
    return Results.Ok(new { message = "You can edit quotes." });
})
.RequireAuthorization("can-edit-quotes");

// Demo collection data
var collections = new Dictionary<int, CollectionResource>
{
    [1] = new CollectionResource(1, 101),
    [2] = new CollectionResource(2, 202)
};

// Resource-based authorization endpoint
app.MapDelete("/collections/{id:int}", async (
    int id,
    HttpContext httpContext,
    IAuthorizationService authorizationService) =>
{
    if (!collections.TryGetValue(id, out var collection))
    {
        return Results.NotFound();
    }

    var result = await authorizationService.AuthorizeAsync(
        httpContext.User,
        collection,
        "can-delete-own-collection");

    if (!result.Succeeded)
    {
        return Results.Forbid();
    }

    collections.Remove(id);

    return Results.Ok(new
    {
        message = $"Collection {id} deleted successfully."
    });
})
.RequireAuthorization();

app.Run();

// Required for WebApplicationFactory in integration tests
public partial class Program;