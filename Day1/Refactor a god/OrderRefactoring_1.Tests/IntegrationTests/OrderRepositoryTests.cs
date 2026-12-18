using Microsoft.Extensions.DependencyInjection;
using OrderRefactoring_1.Models;
using OrderRefactoring_1.Repositories;

namespace OrderRefactoring_1.Tests.IntegrationTests;

/// <summary>Runs the real EF Core repository against SQLite.</summary>
public sealed class OrderRepositoryTests : IAsyncLifetime
{
    private readonly OrderApiFactory _factory = new();

    public Task InitializeAsync() => _factory.InitializeDatabaseAsync();

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    // Without the token each call would succeed, because the data is valid.
    [Fact]
    public async Task RepositoryMethods_CancelledToken_StopDatabaseWork()
    {
        using var scope = _factory.Services.CreateScope();
        var repository = scope.ServiceProvider
            .GetRequiredService<IOrderRepository>();
        var cancelled = new CancellationToken(canceled: true);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => repository.GetCustomerByIdAsync(1, cancelled));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => repository.GetProductsByIdsAsync([1], cancelled));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => repository.SaveOrderAsync(
                new Order { CustomerId = 1 }, cancelled));
    }
}
