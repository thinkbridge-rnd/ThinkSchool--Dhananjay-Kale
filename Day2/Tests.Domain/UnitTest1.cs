
using FluentAssertions;
using QuotesApi.Models;

namespace Tests.Domain;

public class CollectionTests
{
    private static readonly DateTime AddedAt =
        new(2026, 12, 8, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Constructor_WithEmptyName_ShouldThrow()
    {
        Action act = () => new Collection("", 1);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Constructor_WithNameLongerThan80Characters_ShouldThrow()
    {
        Action act = () => new Collection(new string('A', 81), 1);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void AddItem_WhenAdding51stItem_ShouldThrow()
    {
        var collection = new Collection("Favorites", 1);
        for (int i = 1; i <= 50; i++)
            collection.AddItem(i, AddedAt);

        Action act = () => collection.AddItem(51, AddedAt);

        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void AddItem_WithDuplicateQuoteId_ShouldThrow()
    {
        var collection = new Collection("Favorites", 1);
        collection.AddItem(1, AddedAt);

        Action act = () => collection.AddItem(1, AddedAt);

        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void RemoveItem_WithNonExistentQuoteId_ShouldThrow()
    {
        var collection = new Collection("Favorites", 1);

        Action act = () => collection.RemoveItem(99);

        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void AddThenRemoveItem_ShouldLeaveZeroItems()
    {
        var collection = new Collection("Favorites", 1);
        collection.AddItem(1, AddedAt);

        collection.RemoveItem(1);

        collection.Items.Should().BeEmpty();
    }
}
