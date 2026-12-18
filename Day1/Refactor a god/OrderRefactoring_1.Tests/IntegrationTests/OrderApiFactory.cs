using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OrderRefactoring_1.Data;
using OrderRefactoring_1.Models;

namespace OrderRefactoring_1.Tests.IntegrationTests;

/// <summary>
/// Hosts the real API, replacing only the database with a private SQLite
/// in-memory database. The database lives as long as the open connection,
/// so each factory instance is fully isolated and never touches orders.db.
/// </summary>
public sealed class OrderApiFactory : WebApplicationFactory<Program>
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    public OrderApiFactory()
    {
        // The in-memory database exists only while this connection is open.
        _connection.Open();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Not "Development", so the development seed data does not run.
        builder.UseEnvironment("Testing");

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<ApplicationDbContext>>();
            services.RemoveAll<
                IDbContextOptionsConfiguration<ApplicationDbContext>>();

            services.AddDbContext<ApplicationDbContext>(options =>
                options.UseSqlite(_connection));
        });
    }

    /// <summary>Creates the schema from the real migrations and adds test data.</summary>
    public async Task InitializeDatabaseAsync()
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider
            .GetRequiredService<ApplicationDbContext>();

        await db.Database.MigrateAsync();

        db.Customers.Add(new Customer
        {
            Id = 1,
            Name = "Test Customer",
            Email = "customer@example.com",
            IsActive = true,
            CreditLimit = 500000m,
            CurrentBalance = 0m
        });

        db.Products.Add(new Product
        {
            Id = 1,
            Name = "Keyboard",
            Price = 1000m,
            StockQuantity = 10,
            IsAvailable = true
        });

        await db.SaveChangesAsync();
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        if (disposing)
            _connection.Dispose();
    }
}
