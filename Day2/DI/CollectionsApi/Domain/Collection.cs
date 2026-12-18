namespace CollectionsApi.Domain;

/// <summary>
/// Aggregate root. Items can only be changed through <see cref="AddItem"/> and
/// <see cref="RemoveItem"/>, so every change is checked against the invariants.
/// </summary>
public sealed class Collection
{
    public const int MinNameLength = 3;
    public const int MaxNameLength = 80;
    public const int MaxItems = 50;

    private readonly List<CollectionItem> _items = [];

    // Used by EF Core when loading an existing collection.
    private Collection()
    {
        Name = string.Empty;
    }

    public Collection(string name, int ownerId)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new InvalidCollectionDataException("Collection name cannot be empty.");

        name = name.Trim();

        if (name.Length is < MinNameLength or > MaxNameLength)
            throw new InvalidCollectionDataException(
                $"Collection name must be between {MinNameLength} and {MaxNameLength} characters.");

        if (ownerId <= 0)
            throw new InvalidCollectionDataException("Owner ID must be greater than zero.");

        Name = name;
        OwnerId = ownerId;
    }

    public int Id { get; private set; }

    public string Name { get; private set; }

    public int OwnerId { get; private set; }

    // AsReadOnly returns a wrapper, so callers cannot cast this back to a mutable List.
    public IReadOnlyCollection<CollectionItem> Items => _items.AsReadOnly();

    public void AddItem(int quoteId, DateTimeOffset addedAt)
    {
        if (quoteId <= 0)
            throw new InvalidCollectionDataException("Quote ID must be greater than zero.");

        if (_items.Any(item => item.QuoteId == quoteId))
            throw new CollectionRuleException($"Quote {quoteId} already exists in the collection.");

        if (_items.Count >= MaxItems)
            throw new CollectionRuleException(
                $"A collection cannot contain more than {MaxItems} items.");

        _items.Add(new CollectionItem(quoteId, addedAt));
    }

    public void RemoveItem(int quoteId)
    {
        var item = _items.Find(item => item.QuoteId == quoteId)
            ?? throw new QuoteNotInCollectionException(quoteId);

        _items.Remove(item);
    }
}
