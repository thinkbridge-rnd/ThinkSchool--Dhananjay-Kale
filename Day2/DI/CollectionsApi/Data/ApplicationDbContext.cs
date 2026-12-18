using CollectionsApi.Domain;
using Microsoft.EntityFrameworkCore;

namespace CollectionsApi.Data;

public sealed class ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
    : DbContext(options)
{
    private const string CollectionId = "CollectionId";

    public DbSet<Collection> Collections => Set<Collection>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Collection>(collection =>
        {
            collection.ToTable("Collections");
            collection.HasKey(c => c.Id);

            collection.Property(c => c.Name)
                .HasMaxLength(Collection.MaxNameLength)
                .IsRequired();

            collection.Property(c => c.OwnerId).IsRequired();

            collection.OwnsMany(c => c.Items, item =>
            {
                item.ToTable("CollectionItems");

                // CollectionId is a shadow property: the database needs it, the value object does not.
                item.WithOwner().HasForeignKey(CollectionId);

                // The composite key makes a QuoteId unique within its collection.
                item.HasKey(CollectionId, nameof(CollectionItem.QuoteId));

                item.Property(i => i.QuoteId).ValueGeneratedNever();
                item.Property(i => i.AddedAt).IsRequired();
            });

            // Items has no setter, so EF Core reads and writes the _items backing field.
            collection.Navigation(c => c.Items)
                .UsePropertyAccessMode(PropertyAccessMode.Field);
        });
    }
}
