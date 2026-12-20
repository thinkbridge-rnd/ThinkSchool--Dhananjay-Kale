
using Microsoft.EntityFrameworkCore;
using QuotesApi.Models;
using QuotesApi.ValueObject;

namespace QuotesApi.Data;

public sealed class ApplicationDbContext(
    DbContextOptions<ApplicationDbContext> options)
    : DbContext(options)
{
    public DbSet<Quote> Quotes => Set<Quote>();

    public DbSet<Collection> Collections => Set<Collection>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Existing Quote configuration
        modelBuilder.Entity<Quote>(entity =>
        {
            entity.HasKey(quote => quote.Id);

            entity.Property(quote => quote.Author)
                .HasMaxLength(Quote.AuthorMaxLength)
                .IsRequired();

            entity.Property(quote => quote.Text)
                .HasMaxLength(Quote.TextMaxLength)
                .IsRequired();

            entity.Property(quote => quote.IsDeleted)
                .HasDefaultValue(false)
                .IsRequired();
        });

        // Collection aggregate configuration
        modelBuilder.Entity<Collection>(entity =>
        {
            entity.ToTable("Collections");

            entity.HasKey(collection => collection.Id);

            entity.Property(collection => collection.Name)
                .HasMaxLength(80)
                .IsRequired();

            entity.Property(collection => collection.OwnerId)
                .IsRequired();

            // CollectionItem is an owned value object
            entity.OwnsMany(collection => collection.Items, item =>
            {
                item.ToTable("CollectionItems");

                item.WithOwner()
                    .HasForeignKey("CollectionId");

                item.Property(value => value.QuoteId)
					.IsRequired()
					.ValueGeneratedNever();

                item.Property(value => value.AddedAt)
                    .IsRequired();

                // QuoteId is unique within each Collection
                item.HasKey("CollectionId", nameof(CollectionItem.QuoteId));
            });

            entity.Navigation(collection => collection.Items)
                .UsePropertyAccessMode(PropertyAccessMode.Field);
        });
    }
}
