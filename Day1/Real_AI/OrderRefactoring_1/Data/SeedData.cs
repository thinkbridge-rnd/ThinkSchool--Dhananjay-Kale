using Microsoft.EntityFrameworkCore;
using OrderRefactoring_1.Models;

namespace OrderRefactoring_1.Data;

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
        var customer = await db.Customers
            .FirstOrDefaultAsync(c => c.Id == 1);

        if (customer != null)
        {
            customer.CreditLimit = 500000;
            customer.CurrentBalance = 0;
        }

        await db.SaveChangesAsync();
    }
}