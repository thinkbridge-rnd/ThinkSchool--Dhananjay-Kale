using CollectionsApi.Data;
using CollectionsApi.Middleware;
using CollectionsApi.Repositories;
using Microsoft.EntityFrameworkCore;

namespace CollectionsApi.DependencyInjection;

public static class ServiceCollectionExtensions
{
    /// <summary>Registers everything the Collections API needs.</summary>
    public static IServiceCollection AddCollectionServices(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Collections")
            ?? throw new InvalidOperationException(
                "Connection string 'Collections' is not configured.");

        // Scoped (the AddDbContext default): one DbContext, and so one change tracker,
        // per HTTP request. DbContext is not thread-safe and must not be shared by requests.
        services.AddDbContext<ApplicationDbContext>(options =>
            options.UseSqlite(connectionString));

        // Scoped: the repository holds a scoped DbContext, so it must not outlive it.
        // Whoever asks for ICollectionRepository is given a CollectionRepository.
        services.AddScoped<ICollectionRepository, CollectionRepository>();

        // Singleton: the system clock is stateless and thread-safe. Tests replace it.
        services.AddSingleton(TimeProvider.System);

        services.AddExceptionHandler<ApiExceptionHandler>();
        services.AddProblemDetails();

        return services;
    }

    public static async Task ApplyDatabaseMigrationsAsync(this WebApplication app)
    {
        // There is no HTTP request at startup, so create a scope for the scoped DbContext.
        await using var scope = app.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await dbContext.Database.MigrateAsync();
    }
}
