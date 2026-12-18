
using Microsoft.EntityFrameworkCore;
using QueryTranslationProjections.Models;

namespace QueryTranslationProjections.Data;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options)
    : DbContext(options)
{
    public DbSet<Quote> Quotes => Set<Quote>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Quote>(entity =>
        {
            entity.HasKey(q => q.Id);

            entity.Property(q => q.Author)
                .IsRequired()
                .HasMaxLength(100);

            entity.Property(q => q.Text)
                .IsRequired()
                .HasMaxLength(500);

            entity.Property(q => q.CreatedAt)
                .IsRequired();
        });
    }
}
