
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using QuotesApi.Models;
using QuotesApi.ValueObject;

namespace QuotesApi.Data;

public sealed class ApplicationDbContext(
    DbContextOptions<ApplicationDbContext> options)
    : DbContext(options)
{
    public DbSet<Quote> Quotes => Set<Quote>();

    public DbSet<Collection> Collections => Set<Collection>();

    public DbSet<User> Users => Set<User>();

   public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<User>(entity =>
        {
            entity.HasKey(user => user.Id);

            entity.Property(user => user.Email)
                .HasMaxLength(User.MaxEmailLength)
                .IsRequired();

            entity.HasIndex(user => user.Email)
                .IsUnique();

            entity.Property(user => user.PasswordHash)
                .IsRequired();
        });

        // Quote aggregate configuration
        modelBuilder.Entity<Quote>(entity =>
        {
            entity.HasKey(quote => quote.Id);

            entity.Property(quote => quote.Author)
                .HasMaxLength(Quote.MaxAuthorLength)
                .IsRequired();

            // Text is getter-only, so it must be mapped explicitly (EF uses its backing field).
            // Throw if anything tries to change it after the quote has been saved.
            entity.Property(quote => quote.Text)
                .HasMaxLength(Quote.MaxTextLength)
                .IsRequired()
                .Metadata.SetAfterSaveBehavior(PropertySaveBehavior.Throw);

            entity.Property(quote => quote.IsDeleted)
                .IsRequired();

            // Soft-deleted quotes are invisible to normal queries.
            entity.HasQueryFilter(quote => !quote.IsDeleted);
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
	modelBuilder.Entity<RefreshToken>(entity =>
{
    entity.HasKey(token => token.Id);

    // Token holds the SHA-256 hex hash (64 chars), never the raw refresh token.
    entity.Property(token => token.Token)
        .HasMaxLength(128)
        .IsRequired();

    // Unique: refresh and logout find the row by hash.
    entity.HasIndex(token => token.Token).IsUnique();

    // Reuse detection revokes every active token WHERE FamilyId = @family.
    entity.HasIndex(token => token.FamilyId);

    // Hash of the replacement token written during rotation.
    entity.Property(token => token.ReplacedByToken)
        .HasMaxLength(128);

    entity.HasOne(token => token.User)
        .WithMany()
        .HasForeignKey(token => token.UserId)
        .OnDelete(DeleteBehavior.Cascade);
   });
    }
}
