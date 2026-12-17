using Microsoft.EntityFrameworkCore;
using OrderRefactoring_1.Models;

namespace OrderRefactoring_1.Data
{
    public class ApplicationDbContext : DbContext
    {
        public ApplicationDbContext(
            DbContextOptions<ApplicationDbContext> options)
            : base(options)
        {
        }

        public DbSet<Customer> Customers => Set<Customer>();
        public DbSet<Product> Products => Set<Product>();
        public DbSet<Order> Orders => Set<Order>();
        public DbSet<OrderItem> OrderItems => Set<OrderItem>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            // Every order changes both values. As concurrency tokens they are
            // added to the WHERE clause of each UPDATE, so saving fails when
            // another order changed them after they were read.
            modelBuilder.Entity<Product>()
                .Property(p => p.StockQuantity)
                .IsConcurrencyToken();

            modelBuilder.Entity<Customer>()
                .Property(c => c.CurrentBalance)
                .IsConcurrencyToken();
        }
    }
}