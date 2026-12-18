using CollectionsApi.Domain;

namespace CollectionsApi.Tests.Domain;

public sealed class CollectionTests
{
    private static readonly DateTimeOffset AddedAt = new(2026, 12, 18, 10, 30, 0, TimeSpan.Zero);

    private static Collection CreateCollection(int itemCount = 0)
    {
        var collection = new Collection("Favourites", ownerId: 7);

        for (var quoteId = 1; quoteId <= itemCount; quoteId++)
            collection.AddItem(quoteId, AddedAt);

        return collection;
    }

    [Fact]
    public void Constructor_WithValidData_CreatesEmptyCollection()
    {
        var collection = new Collection("Favourites", ownerId: 7);

        Assert.Equal("Favourites", collection.Name);
        Assert.Equal(7, collection.OwnerId);
        Assert.Empty(collection.Items);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Constructor_WithMissingName_Throws(string? name)
    {
        var exception = Assert.ThrowsAny<ArgumentException>(() => new Collection(name!, 7));

        Assert.Equal("Collection name cannot be empty.", exception.Message);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(81)]
    public void Constructor_WithNameLengthOutOfRange_Throws(int length)
    {
        var exception = Assert.ThrowsAny<ArgumentException>(
            () => new Collection(new string('a', length), 7));

        Assert.Equal("Collection name must be between 3 and 80 characters.", exception.Message);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(80)]
    public void Constructor_WithNameLengthAtBoundary_Succeeds(int length)
    {
        Assert.Equal(length, new Collection(new string('a', length), 7).Name.Length);
    }

    [Fact]
    public void Constructor_MeasuresNameWithoutSurroundingWhitespace()
    {
        Assert.Equal("abc", new Collection("  abc  ", 7).Name);
        Assert.ThrowsAny<ArgumentException>(() => new Collection(" ab ", 7));
    }

    [Fact]
    public void Constructor_WithInvalidOwner_Throws()
    {
        Assert.ThrowsAny<ArgumentException>(() => new Collection("Favourites", 0));
    }

    [Fact]
    public void AddItem_WithNewQuote_AddsItem()
    {
        var collection = CreateCollection();

        collection.AddItem(42, AddedAt);

        var item = Assert.Single(collection.Items);
        Assert.Equal(42, item.QuoteId);
        Assert.Equal(AddedAt, item.AddedAt);
    }

    [Fact]
    public void AddItem_WithInvalidQuoteId_Throws()
    {
        Assert.ThrowsAny<ArgumentException>(() => CreateCollection().AddItem(0, AddedAt));
    }

    [Fact]
    public void AddItem_WithDuplicateQuote_ThrowsAndKeepsItems()
    {
        var collection = CreateCollection(itemCount: 1);

        var exception = Assert.ThrowsAny<InvalidOperationException>(
            () => collection.AddItem(1, AddedAt.AddDays(1)));

        Assert.Equal("Quote 1 already exists in the collection.", exception.Message);
        Assert.Single(collection.Items);
    }

    [Fact]
    public void AddItem_WhenCollectionIsFull_ThrowsAndKeepsItems()
    {
        var collection = CreateCollection(itemCount: 50);

        var exception = Assert.ThrowsAny<InvalidOperationException>(
            () => collection.AddItem(51, AddedAt));

        Assert.Equal("A collection cannot contain more than 50 items.", exception.Message);
        Assert.Equal(50, collection.Items.Count);
    }

    [Fact]
    public void RemoveItem_WithExistingQuote_RemovesOnlyThatItem()
    {
        var collection = CreateCollection(itemCount: 2);

        collection.RemoveItem(1);

        Assert.Equal(2, Assert.Single(collection.Items).QuoteId);
    }

    [Fact]
    public void RemoveItem_WithUnknownQuote_Throws()
    {
        var exception = Assert.Throws<QuoteNotInCollectionException>(
            () => CreateCollection().RemoveItem(99));

        Assert.Equal("Quote 99 is not in the collection.", exception.Message);
    }

    [Fact]
    public void Items_CannotBeModifiedThroughACast()
    {
        var collection = CreateCollection(itemCount: 1);

        Assert.IsNotType<List<CollectionItem>>(collection.Items);

        var items = Assert.IsAssignableFrom<ICollection<CollectionItem>>(collection.Items);
        Assert.True(items.IsReadOnly);
        Assert.Throws<NotSupportedException>(() => items.Clear());
        Assert.Single(collection.Items);
    }

    [Fact]
    public void CollectionItem_IsImmutableAndComparedByValue()
    {
        Assert.All(
            typeof(CollectionItem).GetProperties(),
            property => Assert.False(property.CanWrite));

        Assert.Equal(
            Assert.Single(CreateCollection(itemCount: 1).Items),
            Assert.Single(CreateCollection(itemCount: 1).Items));
    }
}
