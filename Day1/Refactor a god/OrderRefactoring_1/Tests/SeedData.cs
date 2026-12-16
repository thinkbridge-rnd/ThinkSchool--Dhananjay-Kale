using Microsoft.EntityFrameworkCore;
using OrderRefactoring_1.Data;
using OrderRefactoring_1.Models;
namespace OrderRefactoring_1.Tests;

public static class SeedData
{
    public static async Task InitializeAsync(
        ApplicationDbContext db)
    {
        if (!await db.Customers.AnyAsync())
        {
            db.Customers.Add(new Customer
            {
                Id = 1,
                Name = "Ganesh",
                Email = "ganesh@gmail.com",
                IsActive = true,
                CreditLimit = 500000,
                CurrentBalance = 0
            });
        }

        if (!await db.Products.AnyAsync())
        {
            db.Products.Add(new Product
            {
                Id = 1,
                Name = "Laptop",
                Price = 50000,
                StockQuantity = 10,
                IsAvailable = true
            });
        }

        // Existing rows are never changed, so restarting keeps their data.
        await db.SaveChangesAsync();
    }
}
