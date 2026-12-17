using CollectionsApi.Data;
using CollectionsApi.DependencyInjection;
using CollectionsApi.Repositories;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace CollectionsApi.Tests.DependencyInjection;

/// <summary>Builds a container from the same registrations that Program.cs uses.</summary>
public sealed class ServiceRegistrationTests : IDisposable
{
    private readonly ServiceCollection _services = new();
    private readonly ServiceProvider _provider;

    public ServiceRegistrationTests()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Collections"] = "Data Source=:memory:"
            })
            .Build();

        _services.AddLogging(); // WebApplication.CreateBuilder does this in the real app.
        _services.AddCollectionServices(configuration);

        // ValidateOnBuild checks that every constructor dependency is registered. ValidateScopes
        // makes it an error to resolve a scoped service from the root provider.
        _provider = _services.BuildServiceProvider(
            new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    public void Dispose() => _provider.Dispose();

    [Fact]
    public void ICollectionRepository_ResolvesToCollectionRepository()
    {
        using var scope = _provider.CreateScope();

        Assert.IsType<CollectionRepository>(
            scope.ServiceProvider.GetRequiredService<ICollectionRepository>());
    }

    [Fact]
    public void ApplicationDbContext_Resolves()
    {
        using var scope = _provider.CreateScope();

        Assert.NotNull(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>());
    }

    [Fact]
    public void TimeProvider_ResolvesToSystemClock()
    {
        Assert.Same(TimeProvider.System, _provider.GetRequiredService<TimeProvider>());
    }

    [Theory]
    [InlineData(typeof(ICollectionRepository), ServiceLifetime.Scoped)]
    [InlineData(typeof(ApplicationDbContext), ServiceLifetime.Scoped)]
    [InlineData(typeof(TimeProvider), ServiceLifetime.Singleton)]
    public void Service_IsRegisteredWithExpectedLifetime(Type service, ServiceLifetime expected)
    {
        Assert.Equal(expected, _services.Single(d => d.ServiceType == service).Lifetime);
    }

    [Theory]
    [InlineData(typeof(ICollectionRepository))]
    [InlineData(typeof(ApplicationDbContext))]
    public void ScopedService_IsSharedWithinAScopeButNotAcrossScopes(Type service)
    {
        using var firstScope = _provider.CreateScope();
        using var secondScope = _provider.CreateScope();

        var first = firstScope.ServiceProvider.GetRequiredService(service);

        Assert.Same(first, firstScope.ServiceProvider.GetRequiredService(service));
        Assert.NotSame(first, secondScope.ServiceProvider.GetRequiredService(service));
    }

    [Fact]
    public void ScopedService_CannotBeResolvedFromRootProvider()
    {
        Assert.Throws<InvalidOperationException>(
            () => _provider.GetRequiredService<ICollectionRepository>());
    }
}
