using System.Net;
using System.Net.Http.Json;
using System.Text;
using CollectionsApi.Contracts;
using CollectionsApi.Data;
using CollectionsApi.Domain;
using CollectionsApi.Repositories;
using CollectionsApi.Tests.Support;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CollectionsApi.Tests.Api;

/// <summary>
/// Tests that need control over the application itself: restarts, the Production environment,
/// replaced services and a broken database.
/// </summary>
public sealed class ApplicationBehaviourTests : IDisposable
{
    private readonly SqliteTestDatabase _database = new();

    public void Dispose() => _database.Dispose();

    private WebApplicationFactory<Program> StartApplication(
        Action<IServiceCollection>? configureServices = null) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("ConnectionStrings:Collections", _database.ConnectionString);
            builder.ConfigureTestServices(services => configureServices?.Invoke(services));
        });

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        Assert.Equal(expected, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.Equal((int)expected, problem!.Status);
    }

    [Fact]
    public async Task Items_SurviveApplicationRestart()
    {
        using (var firstRun = StartApplication())
        {
            var client = firstRun.CreateClient();
            (await client.PostAsJsonAsync(
                "/api/collections", new CreateCollectionRequest("Favourites", 7)))
                .EnsureSuccessStatusCode();
            (await client.PostAsJsonAsync(
                "/api/collections/1/items", new AddCollectionItemRequest(42)))
                .EnsureSuccessStatusCode();
        }

        using var secondRun = StartApplication();
        var restartedClient = secondRun.CreateClient();

        var collection = await restartedClient.GetFromJsonAsync<CollectionResponse>(
            "/api/collections/1");
        Assert.Equal(42, Assert.Single(collection!.Items).QuoteId);

        // The reloaded aggregate still enforces its rules.
        await AssertProblemAsync(
            await restartedClient.PostAsJsonAsync(
                "/api/collections/1/items", new AddCollectionItemRequest(42)),
            HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Endpoint_ReceivesWhicheverRepositoryIsRegistered()
    {
        using var application = StartApplication(services =>
            services.AddScoped<ICollectionRepository, StubCollectionRepository>());

        var collection = await application.CreateClient()
            .GetFromJsonAsync<CollectionResponse>("/api/collections/1");

        Assert.Equal(StubCollectionRepository.Name, collection!.Name);
    }

    [Fact]
    public async Task MalformedJson_InProduction_Returns400Problem()
    {
        using var application = StartApplication();

        var response = await application.CreateClient().PostAsync(
            "/api/collections", new StringContent("{not json", Encoding.UTF8, "application/json"));

        await AssertProblemAsync(response, HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task DatabaseFailure_Returns500WithoutDetails()
    {
        using var application = StartApplication();
        var client = application.CreateClient();

        await using (var scope = application.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
                .Database.ExecuteSqlRawAsync("DROP TABLE CollectionItems; DROP TABLE Collections;");

        var response = await client.PostAsJsonAsync(
            "/api/collections", new CreateCollectionRequest("Favourites", 7));

        await AssertProblemAsync(response, HttpStatusCode.InternalServerError);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("SQLite", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("no such table", body);
    }

    /// <summary>The container reports a missing dependency as an InvalidOperationException.</summary>
    [Fact]
    public async Task DependencyResolutionFailure_Returns500WithoutDetails()
    {
        using var application = StartApplication(services =>
            services.AddScoped<ICollectionRepository, UnresolvableCollectionRepository>());

        var response = await application.CreateClient().GetAsync("/api/collections/1");

        await AssertProblemAsync(response, HttpStatusCode.InternalServerError);
        Assert.DoesNotContain(
            nameof(UnresolvableCollectionRepository), await response.Content.ReadAsStringAsync());
    }

    private class StubCollectionRepository : ICollectionRepository
    {
        public const string Name = "From the stub";

        public Task<Collection?> GetByIdAsync(int id, CancellationToken cancellationToken) =>
            Task.FromResult<Collection?>(new Collection(Name, 7));

        public Task AddAsync(Collection collection, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task UpdateAsync(Collection collection, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<bool> DeleteAsync(int id, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private interface IUnregisteredService;

#pragma warning disable CS9113 // The parameter exists only to make resolution fail.
    private sealed class UnresolvableCollectionRepository(IUnregisteredService missing)
        : StubCollectionRepository;
#pragma warning restore CS9113
}
