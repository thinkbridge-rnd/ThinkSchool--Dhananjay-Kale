using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using OrderRefactoring_1.Data;
using OrderRefactoring_1.DTOs;
using OrderRefactoring_1.Models;

namespace OrderRefactoring_1.Tests.IntegrationTests.Infrastructure;

/// <summary>Everything an order can change, read from the database.</summary>
public sealed record DatabaseState(
    int Orders, int OrderItems, int[] Stock, decimal[] Balances);

/// <summary>
/// Hosts the real API on its own temporary SQLite file. Every request opens
/// its own connection, as in production, so requests can really compete.
/// (OrderApiFactory shares one in-memory connection and cannot show that.)
/// Nothing in the application is replaced; interceptors only control timing.
/// </summary>
public class SqliteFileApiFactory : WebApplicationFactory<Program>
{
    private readonly string _path = Path.Combine(
        Path.GetTempPath(), $"orders-test-{Guid.NewGuid():N}.db");

    public SqliteFileApiFactory(params IInterceptor[] interceptors)
    {
        Interceptors = interceptors;
    }

    protected IInterceptor[] Interceptors { get; }

    public RequestMonitor Monitor { get; } = new();

    /// <summary>How long SQLite waits for a lock held by someone else.</summary>
    public int LockTimeoutSeconds { get; init; } = 30;

    public string ConnectionString => new SqliteConnectionStringBuilder
    {
        DataSource = _path,
        Pooling = false, // lets the file be deleted after the test
        DefaultTimeout = LockTimeoutSeconds
    }.ToString();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureLogging(logging => logging.ClearProviders());

        builder.ConfigureServices(services =>
        {
            services.AddSingleton<IStartupFilter>(Monitor);

            services.RemoveAll<DbContextOptions<ApplicationDbContext>>();
            services.RemoveAll<
                IDbContextOptionsConfiguration<ApplicationDbContext>>();

            services.AddDbContext<ApplicationDbContext>(options => options
                .UseSqlite(ConnectionString)
                .AddInterceptors(Interceptors));
        });
    }

    /// <summary>
    /// Creates the schema from the real migrations, with two customers and
    /// two products (ids 1 and 2). Each product costs 1000.
    /// </summary>
    public async Task InitializeDatabaseAsync(
        int stock = 10, decimal creditLimit = 500000m)
    {
        await using var db = OpenDatabase();
        await db.Database.MigrateAsync();

        for (var id = 1; id <= 2; id++)
        {
            db.Customers.Add(new Customer
            {
                Id = id,
                Name = $"Customer {id}",
                Email = "customer@example.com",
                IsActive = true,
                CreditLimit = creditLimit
            });
            db.Products.Add(new Product
            {
                Id = id,
                Name = $"Product {id}",
                Price = 1000m,
                StockQuantity = stock,
                IsAvailable = true
            });
        }

        await db.SaveChangesAsync();
    }

    /// <summary>Opens the database independently of the application.</summary>
    public ApplicationDbContext OpenDatabase() => new(
        new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(ConnectionString)
            .Options);

    public async Task ExecuteSqlAsync(string sql)
    {
        await using var db = OpenDatabase();
        await db.Database.ExecuteSqlRawAsync(sql);
    }

    public async Task<DatabaseState> ReadStateAsync()
    {
        await using var db = OpenDatabase();

        return new DatabaseState(
            await db.Orders.CountAsync(),
            await db.OrderItems.CountAsync(),
            await db.Products.OrderBy(p => p.Id)
                .Select(p => p.StockQuantity).ToArrayAsync(),
            await db.Customers.OrderBy(c => c.Id)
                .Select(c => c.CurrentBalance).ToArrayAsync());
    }

    public HttpClient CreateHttpsClient() =>
        CreateClient(new WebApplicationFactoryClientOptions
        {
            // HTTPS avoids the API's HTTP-to-HTTPS redirection.
            BaseAddress = new Uri("https://localhost")
        });

    public static CreateOrderRequest CreateRequest(
        int customerId = 1,
        int productId = 1,
        int quantity = 1,
        string? coupon = null) => new()
    {
        CustomerId = customerId,
        ShippingAddress = "Pune, Maharashtra",
        CouponCode = coupon,
        Items = [new CreateOrderLine
        {
            ProductId = productId,
            Quantity = quantity
        }]
    };

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        if (disposing)
        {
            foreach (var suffix in new[] { "", "-wal", "-shm" })
                File.Delete(_path + suffix);
        }
    }
}
