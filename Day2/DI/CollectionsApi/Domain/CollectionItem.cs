namespace CollectionsApi.Domain;

/// <summary>
/// Immutable value object. It has no identity of its own: equality is by value,
/// and it only exists as part of a <see cref="Collection"/>.
/// </summary>
public sealed record CollectionItem
{
    // Internal so that only the domain (and EF Core) creates items.
    // EF Core binds these parameters to the mapped properties by name.
    internal CollectionItem(int quoteId, DateTimeOffset addedAt)
    {
        QuoteId = quoteId;
        AddedAt = addedAt;
    }

    public int QuoteId { get; }

    public DateTimeOffset AddedAt { get; }
}
