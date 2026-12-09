
using QuotesApi.Models;
using Xunit;

namespace QuotesApi.Tests;

public class CollectionTests
{
    private static readonly DateTime TestAddedAt =
        new(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc);

    private static void AddItem(Collection collection, int quoteId)
    {
        collection.AddItem(quoteId, TestAddedAt);
    }

    // 1. Valid collection creation
    [Fact]
    public void CreateCollection_WithValidDetails_ShouldSucceed()
    {
        var collection = new Collection("My Favorites", 1);

        Assert.Equal("My Favorites", collection.Name);
        Assert.Equal(1, collection.OwnerId);
        Assert.Empty(collection.Items);
    }

    // 2. Name should be trimmed
    [Fact]
    public void CreateCollection_WithSpaces_ShouldTrimName()
    {
        var collection = new Collection("  Favorites  ", 1);

        Assert.Equal("Favorites", collection.Name);
    }

    // 3. Minimum valid name length
    [Fact]
    public void CreateCollection_WithThreeCharacterName_ShouldSucceed()
    {
        var collection = new Collection("ABC", 1);

        Assert.Equal("ABC", collection.Name);
    }

    // 4. Maximum valid name length
    [Fact]
    public void CreateCollection_WithEightyCharacterName_ShouldSucceed()
    {
        var name = new string('A', 80);

        var collection = new Collection(name, 1);

        Assert.Equal(80, collection.Name.Length);
    }

    // 5. Empty name
    [Fact]
    public void CreateCollection_WithEmptyName_ShouldThrowException()
    {
        Assert.Throws<ArgumentException>(
            () => new Collection("", 1));
    }

    // 6. Whitespace name
    [Fact]
    public void CreateCollection_WithWhitespaceName_ShouldThrowException()
    {
        Assert.Throws<ArgumentException>(
            () => new Collection("   ", 1));
    }

    // 7. Null name
    [Fact]
    public void CreateCollection_WithNullName_ShouldThrowException()
    {
        Assert.Throws<ArgumentException>(
            () => new Collection(null!, 1));
    }

    // 8. Name shorter than minimum
    [Fact]
    public void CreateCollection_WithTwoCharacterName_ShouldThrowException()
    {
        Assert.Throws<ArgumentException>(
            () => new Collection("AB", 1));
    }

    // 9. Name longer than maximum
    [Fact]
    public void CreateCollection_WithEightyOneCharacterName_ShouldThrowException()
    {
        var name = new string('A', 81);

        Assert.Throws<ArgumentException>(
            () => new Collection(name, 1));
    }

    // 10. Invalid owner ID zero
    [Fact]
    public void CreateCollection_WithZeroOwnerId_ShouldThrowException()
    {
        Assert.Throws<ArgumentException>(
            () => new Collection("Favorites", 0));
    }

    // 11. Invalid negative owner ID
    [Fact]
    public void CreateCollection_WithNegativeOwnerId_ShouldThrowException()
    {
        Assert.Throws<ArgumentException>(
            () => new Collection("Favorites", -1));
    }

    // 12. Add a valid quote
    [Fact]
    public void AddItem_WithValidQuoteId_ShouldAddItem()
    {
        var collection = new Collection("Favorites", 1);

        AddItem(collection, 10);

        Assert.Single(collection.Items);
        Assert.Equal(10, collection.Items.First().QuoteId);
    }

    // 13. AddedAt should use the provided timestamp
    [Fact]
    public void AddItem_ShouldUseProvidedTimestamp()
    {
        var collection = new Collection("Favorites", 1);

        AddItem(collection, 10);

        Assert.Equal(
            TestAddedAt,
            collection.Items.First().AddedAt);
    }

    // 14. Add multiple unique quotes
    [Fact]
    public void AddItem_WithMultipleUniqueQuotes_ShouldSucceed()
    {
        var collection = new Collection("Favorites", 1);

        AddItem(collection, 10);
        AddItem(collection, 20);
        AddItem(collection, 30);

        Assert.Equal(3, collection.Items.Count);
    }

    // 15. Quote ID zero
    [Fact]
    public void AddItem_WithZeroQuoteId_ShouldThrowException()
    {
        var collection = new Collection("Favorites", 1);

        Assert.Throws<ArgumentException>(
            () => AddItem(collection, 0));
    }

    // 16. Negative quote ID
    [Fact]
    public void AddItem_WithNegativeQuoteId_ShouldThrowException()
    {
        var collection = new Collection("Favorites", 1);

        Assert.Throws<ArgumentException>(
            () => AddItem(collection, -1));
    }

    // 17. Duplicate quote
    [Fact]
    public void AddItem_WithDuplicateQuote_ShouldThrowException()
    {
        var collection = new Collection("Favorites", 1);

        AddItem(collection, 10);

        Assert.Throws<InvalidOperationException>(
            () => AddItem(collection, 10));
    }

    // 18. Maximum 50 items
    [Fact]
    public void AddItem_WithFiftyQuotes_ShouldSucceed()
    {
        var collection = new Collection("Favorites", 1);

        for (int id = 1; id <= 50; id++)
        {
            AddItem(collection, id);
        }

        Assert.Equal(50, collection.Items.Count);
    }

    // 19. Reject 51st item
    [Fact]
    public void AddItem_WithFiftyFirstQuote_ShouldThrowException()
    {
        var collection = new Collection("Favorites", 1);

        for (int id = 1; id <= 50; id++)
        {
            AddItem(collection, id);
        }

        Assert.Throws<InvalidOperationException>(
            () => AddItem(collection, 51));
    }

    // 20. Collection count should remain 50 after rejection
    [Fact]
    public void AddItem_AfterLimitExceeded_ShouldKeepCountAtFifty()
    {
        var collection = new Collection("Favorites", 1);

        for (int id = 1; id <= 50; id++)
        {
            AddItem(collection, id);
        }

        try
        {
            AddItem(collection, 51);
        }
        catch (InvalidOperationException)
        {
            // Expected exception
        }

        Assert.Equal(50, collection.Items.Count);
    }

    // 21. Remove existing quote
    [Fact]
    public void RemoveItem_WithExistingQuote_ShouldRemoveItem()
    {
        var collection = new Collection("Favorites", 1);

        AddItem(collection, 10);
        collection.RemoveItem(10);

        Assert.Empty(collection.Items);
    }

    // 22. Remove nonexistent quote
    [Fact]
    public void RemoveItem_WithMissingQuote_ShouldThrowException()
    {
        var collection = new Collection("Favorites", 1);

        Assert.Throws<InvalidOperationException>(
            () => collection.RemoveItem(99));
    }

    // 23. Removing one quote should preserve others
    [Fact]
    public void RemoveItem_ShouldPreserveOtherQuotes()
    {
        var collection = new Collection("Favorites", 1);

        AddItem(collection, 10);
        AddItem(collection, 20);
        AddItem(collection, 30);

        collection.RemoveItem(20);

        Assert.Equal(2, collection.Items.Count);
        Assert.Contains(collection.Items, item => item.QuoteId == 10);
        Assert.Contains(collection.Items, item => item.QuoteId == 30);
    }

    // 24. Add quote again after removing it
    [Fact]
    public void AddItem_AfterRemovingQuote_ShouldAllowSameQuoteAgain()
    {
        var collection = new Collection("Favorites", 1);

        AddItem(collection, 10);
        collection.RemoveItem(10);
        AddItem(collection, 10);

        Assert.Single(collection.Items);
        Assert.Equal(10, collection.Items.First().QuoteId);
    }

    // 25. Removing a quote should reduce the count
    [Fact]
    public void RemoveItem_ShouldDecreaseCollectionCount()
    {
        var collection = new Collection("Favorites", 1);

        AddItem(collection, 10);
        AddItem(collection, 20);

        collection.RemoveItem(10);

        Assert.Single(collection.Items);
    }
}
