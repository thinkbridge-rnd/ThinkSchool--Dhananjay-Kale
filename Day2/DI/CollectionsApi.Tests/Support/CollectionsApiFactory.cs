using CollectionsApi.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CollectionsApi.Tests.Support;

/// <summary>Runs the real API, migrations included, on its own SQLite file.</summary>
public sealed class CollectionsApiFactory : WebApplicationFactory<Program>
{
    public static readonly DateTimeOffset Now = new(2026, 12, 18, 10, 30, 0, TimeSpan.Zero);

    private readonly SqliteTestDatabase _database = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Collections", _database.ConnectionString);

        // The last registration wins, so the API gets this clock without any code change.
        builder.ConfigureTestServices(services =>
            services.AddSingleton<TimeProvider>(new FixedTimeProvider(Now)));
    }

    /// <summary>Reads item IDs from the database in a new scope, bypassing the API.</summary>
    public async Task<int[]> GetStoredQuoteIdsAsync(int collectionId)
    {
        await using var scope = Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var collection = await dbContext.Collections.SingleAsync(c => c.Id == collectionId);

        return collection.Items.Select(item => item.QuoteId).Order().ToArray();
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        if (disposing)
            _database.Dispose();
    }
}
