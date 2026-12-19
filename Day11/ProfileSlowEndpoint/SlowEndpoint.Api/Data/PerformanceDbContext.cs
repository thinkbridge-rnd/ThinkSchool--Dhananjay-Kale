using Microsoft.EntityFrameworkCore;
using SlowEndpoint.Api.Models;

namespace SlowEndpoint.Api.Data;

public sealed class PerformanceDbContext(
    DbContextOptions<PerformanceDbContext> options)
    : DbContext(options)
{
    public DbSet<Author> Authors => Set<Author>();

    public DbSet<Quote> Quotes => Set<Quote>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Author>(entity =>
        {
            entity.HasKey(author => author.Id);

            entity.Property(author => author.Name)
                .IsRequired()
                .HasMaxLength(100);
        });

        modelBuilder.Entity<Quote>(entity =>
        {
            entity.HasKey(quote => quote.Id);

            entity.Property(quote => quote.Text)
                .IsRequired()
                .HasMaxLength(500);

            entity.HasOne(quote => quote.Author)
                .WithMany(author => author.Quotes)
                .HasForeignKey(quote => quote.AuthorId);

            entity.HasIndex(quote => quote.AuthorId)
                .HasDatabaseName("IX_Quotes_AuthorId");

            entity.HasIndex(quote => new
                {
                    quote.AuthorId,
                    quote.CreatedAt
                })
                .IsDescending(false, true)
                .HasDatabaseName("IX_Quotes_AuthorId_CreatedAt");

            entity.HasIndex(quote => quote.CreatedAt)
                .HasDatabaseName("IX_Quotes_CreatedAt");
        });
    }
}