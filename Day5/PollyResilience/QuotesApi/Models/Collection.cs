
using QuotesApi.ValueObject;

namespace QuotesApi.Models;

public class Collection
{
    public int Id { get; private set; }

    public string Name { get; private set; }

    public int OwnerId { get; private set; }

    private readonly List<CollectionItem> _items = new();

    public IReadOnlyCollection<CollectionItem> Items =>
        _items.AsReadOnly();

    // EF Core constructor
    private Collection()
    {
        Name = string.Empty;
    }

    public Collection(string name, int ownerId)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException(
                "Collection name cannot be empty.");

        name = name.Trim();

        if (name.Length < 3 || name.Length > 80)
            throw new ArgumentException(
                "Collection name must be between 3 and 80 characters.");

        if (ownerId <= 0)
            throw new ArgumentException(
                "Please enter a valid owner ID.");

        Name = name;
        OwnerId = ownerId;
    }

    public void AddItem(int quoteId, DateTime addedAt)
    {
        if (quoteId <= 0)
            throw new ArgumentException(
                "Please enter a valid quote ID.");

        if (_items.Any(item => item.QuoteId == quoteId))
            throw new InvalidOperationException(
                "Quote already exists in the collection.");

        if (_items.Count >= 50)
            throw new InvalidOperationException(
                "A collection cannot contain more than 50 items.");

        var item = new CollectionItem(
            quoteId,
            addedAt);

        _items.Add(item);
    }

    public void RemoveItem(int quoteId)
    {
        var item = _items.FirstOrDefault(
            item => item.QuoteId == quoteId);

        if (item is null)
            throw new InvalidOperationException(
                "Quote not found in the collection.");

        _items.Remove(item);
    }
}
