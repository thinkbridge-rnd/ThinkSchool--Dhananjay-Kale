using QuotesApi.Abstractions;

namespace QuotesApi.Tests;

public class FakeClock : IClock
{
    public DateTimeOffset UtcNow { get; set; }

    public FakeClock(DateTimeOffset utcNow)
    {
        UtcNow = utcNow;
    }
}