
using FluentAssertions;
using QuotesApi.Models;

namespace Tests.Domain;

public class CollectionTests
{
    [Fact]
    public void CreateCollection_WithEmptyName_ShouldThrow()
    {
        var act = () => new Collection("", 1);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void CreateCollection_WithNameLongerThan80Characters_ShouldThrow()
    {
        var act = () => new Collection(new string('A', 81), 1);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void AddItem_WhenCollectionAlreadyHas50Items_ShouldThrow()
    {
        var collection = new Collection("My Collection", 1);

        for (int i = 1; i <= 50; i++)
            collection.AddItem(i, DateTime.UnixEpoch);

        var act = () => collection.AddItem(51, DateTime.UnixEpoch);

        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void AddItem_WithDuplicateQuoteId_ShouldThrow()
    {
        var collection = new Collection("My Collection", 1);
        collection.AddItem(101, DateTime.UnixEpoch);

        var act = () => collection.AddItem(101, DateTime.UnixEpoch);

        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void RemoveItem_WhenQuoteDoesNotExist_ShouldThrow()
    {
        var collection = new Collection("My Collection", 1);

        var act = () => collection.RemoveItem(999);

        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void AddThenRemoveItem_ShouldLeaveZeroItems()
    {
        var collection = new Collection("My Collection", 1);
        collection.AddItem(101, DateTime.UnixEpoch);

        collection.RemoveItem(101);

        collection.Items.Should().BeEmpty();
    }
}
