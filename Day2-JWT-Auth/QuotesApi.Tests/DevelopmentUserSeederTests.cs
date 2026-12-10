using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using QuotesApi.Data;
using QuotesApi.Infrastructure;
using QuotesApi.Models;

namespace QuotesApi.Tests;

public sealed class DevelopmentUserSeederTests
{
    [Fact]
    public async Task SeedDevelopmentUserAsync_InProduction_DoesNotRequireDatabase()
    {
        using var app = CreateApplication("Production", null, null);

        await app.SeedDevelopmentUserAsync(CancellationToken.None);
    }

    [Theory]
    [InlineData(null, "valid-password")]
    [InlineData(" ", "valid-password")]
    [InlineData("valid@example.com", null)]
    [InlineData("valid@example.com", " ")]
    public async Task SeedDevelopmentUserAsync_WithMissingCredentials_SkipsSeeding(
        string? email,
        string? password)
    {
        using var app = CreateApplication("Development", email, password);

        await app.SeedDevelopmentUserAsync(CancellationToken.None);
    }

    [Fact]
    public async Task SeedDevelopmentUserAsync_WhenAnotherSeederCreatesUserDuringSave_ToleratesRace()
    {
        const string email = "race@example.com";
        const string password = "test-password";
        var connectionString =
            $"Data Source=SeederRace-{Guid.NewGuid()};Mode=Memory;Cache=Shared";
        await using var keepAlive = new SqliteConnection(connectionString);
        await keepAlive.OpenAsync();

        var interceptor = new SaveFailureInterceptor(
            connectionString,
            email,
            insertExistingUser: true);
        using var app = CreateDatabaseApplication(
            connectionString,
            interceptor,
            email,
            password);
        await EnsureDatabaseCreatedAsync(app);

        await app.SeedDevelopmentUserAsync(CancellationToken.None);

        await using var scope = app.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var seededUser = await dbContext.Users.SingleAsync();
        Assert.Equal(User.NormalizeEmail(email), seededUser.Email);
    }

    [Fact]
    public async Task SeedDevelopmentUserAsync_WhenSaveFailsWithoutDuplicate_RethrowsFailure()
    {
        const string email = "failed-seed@example.com";
        var connectionString =
            $"Data Source=SeederFailure-{Guid.NewGuid()};Mode=Memory;Cache=Shared";
        await using var keepAlive = new SqliteConnection(connectionString);
        await keepAlive.OpenAsync();

        var interceptor = new SaveFailureInterceptor(
            connectionString,
            email,
            insertExistingUser: false);
        using var app = CreateDatabaseApplication(
            connectionString,
            interceptor,
            email,
            "test-password");
        await EnsureDatabaseCreatedAsync(app);

        await Assert.ThrowsAsync<DbUpdateException>(
            () => app.SeedDevelopmentUserAsync(CancellationToken.None));

        await using var scope = app.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Empty(await dbContext.Users.ToListAsync());
    }

    private static WebApplication CreateApplication(
        string environment,
        string? email,
        string? password)
    {
        var builder = WebApplication.CreateBuilder(
            new WebApplicationOptions { EnvironmentName = environment });
        builder.Configuration.AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["SeedUser:Email"] = email,
                ["SeedUser:Password"] = password
            });

        return builder.Build();
    }

    private static WebApplication CreateDatabaseApplication(
        string connectionString,
        SaveFailureInterceptor interceptor,
        string email,
        string password)
    {
        var builder = WebApplication.CreateBuilder(
            new WebApplicationOptions { EnvironmentName = "Development" });
        builder.Configuration.AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["SeedUser:Email"] = email,
                ["SeedUser:Password"] = password
            });
        builder.Services.AddDbContext<ApplicationDbContext>(
            options => options
                .UseSqlite(connectionString)
                .AddInterceptors(interceptor));

        return builder.Build();
    }

    private static async Task EnsureDatabaseCreatedAsync(WebApplication app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await dbContext.Database.EnsureCreatedAsync();
    }

    private sealed class SaveFailureInterceptor(
        string connectionString,
        string email,
        bool insertExistingUser) : SaveChangesInterceptor
    {
        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (insertExistingUser)
            {
                var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                    .UseSqlite(connectionString)
                    .Options;
                await using var racingDbContext = new ApplicationDbContext(options);
                racingDbContext.Users.Add(
                    new User(
                        email,
                        BCrypt.Net.BCrypt.HashPassword("racing-user-password")));
                await racingDbContext.SaveChangesAsync(cancellationToken);
            }

            throw new DbUpdateException("Simulated database save failure.");
        }
    }
}
