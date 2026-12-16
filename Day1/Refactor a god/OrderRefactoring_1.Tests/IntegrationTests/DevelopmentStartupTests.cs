using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OrderRefactoring_1.Data;

namespace OrderRefactoring_1.Tests.IntegrationTests;

/// <summary>
/// Starts the API in Development on a new, empty database. Every derived
/// factory is a separate application start on that same database.
/// </summary>
public sealed class DevelopmentStartupTests : IAsyncDisposable
{
    private readonly OrderApiFactory _factory = new();

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Startup_EmptyDatabase_AppliesMigrationsAndSeeds()
    {
        await using var app = StartInDevelopment();
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider
            .GetRequiredService<ApplicationDbContext>();

        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.Equal(
            500000m, (await db.Customers.SingleAsync()).CreditLimit);
        Assert.Equal(10, (await db.Products.SingleAsync()).StockQuantity);
    }

    [Fact]
    public async Task Startup_Again_KeepsExistingDataAndAddsNoDuplicates()
    {
        await using (var firstStart = StartInDevelopment())
        {
            using var scope = firstStart.Services.CreateScope();
            var db = scope.ServiceProvider
                .GetRequiredService<ApplicationDbContext>();

            var customer = await db.Customers.SingleAsync();
            customer.CurrentBalance = 1234m;
            customer.CreditLimit = 9000m;
            (await db.Products.SingleAsync()).StockQuantity = 3;
            await db.SaveChangesAsync();
        }

        await using var secondStart = StartInDevelopment();
        using var secondScope = secondStart.Services.CreateScope();
        var savedDb = secondScope.ServiceProvider
            .GetRequiredService<ApplicationDbContext>();

        var savedCustomer = await savedDb.Customers.SingleAsync();
        Assert.Equal(1234m, savedCustomer.CurrentBalance);
        Assert.Equal(9000m, savedCustomer.CreditLimit);
        Assert.Equal(3, (await savedDb.Products.SingleAsync()).StockQuantity);
    }

    private WebApplicationFactory<Program> StartInDevelopment() =>
        _factory.WithWebHostBuilder(
            builder => builder.UseEnvironment("Development"));
}
