using QuotesApi.Abstractions;

namespace QuotesApi.Infrastructure;

public class CollectionNameFormatter : ICollectionNameFormatter
{
    public string Format(string name)
    {
        return name.Trim();
    }
}