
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

    public DbSet<ProcessedMessage> ProcessedMessages => Set<ProcessedMessage>();

    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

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

        // Service Bus idempotency records and handler results
        modelBuilder.Entity<ProcessedMessage>(entity =>
        {
            entity.HasKey(message => message.Id);

            entity.Property(message => message.ConsumerName)
                .HasMaxLength(ProcessedMessage.MaxConsumerNameLength)
                .IsRequired();

            // Message IDs are case-sensitive. The binary collation is set here because
            // the database default usually ignores case.
            entity.Property(message => message.MessageId)
                .HasMaxLength(ProcessedMessage.MaxMessageIdLength)
                .UseCollation("Latin1_General_100_BIN2")
                .IsRequired();

            entity.Property(message => message.PayloadHash)
                .HasMaxLength(ProcessedMessage.PayloadHashLength)
                .IsFixedLength()
                .IsRequired();

            entity.Property(message => message.Result)
                .HasMaxLength(ProcessedMessage.MaxResultLength)
                .IsRequired();

            // One record per consumer and message. This is what stops concurrent duplicates.
            entity.HasIndex(message => new { message.ConsumerName, message.MessageId })
                .IsUnique();
        });

        // Transactional outbox: events waiting to be published to Service Bus
        modelBuilder.Entity<OutboxMessage>(entity =>
        {
            entity.HasKey(message => message.Id);

            entity.Property(message => message.Id)
                .ValueGeneratedOnAdd();

            // Throw if anything tries to change the message ID or payload after the message
            // has been saved: every attempt must send the same ID and the same bytes.
            entity.Property(message => message.MessageId)
                .Metadata.SetAfterSaveBehavior(PropertySaveBehavior.Throw);

            entity.Property(message => message.EventType)
                .HasMaxLength(OutboxMessage.MaxEventTypeLength)
                .IsRequired();

            entity.Property(message => message.Payload)
                .IsRequired()
                .Metadata.SetAfterSaveBehavior(PropertySaveBehavior.Throw);

            entity.Property(message => message.CorrelationId)
                .HasMaxLength(OutboxMessage.MaxCorrelationIdLength)
                .IsRequired();

            entity.HasIndex(message => message.MessageId)
                .IsUnique();

            // Finds the messages that are due. Published rows are not in the index, so it
            // stays small while the table grows.
            entity.HasIndex(message => new { message.NextAttemptAt, message.Id })
                .HasFilter("[PublishedAt] IS NULL");
        });
    }
}
