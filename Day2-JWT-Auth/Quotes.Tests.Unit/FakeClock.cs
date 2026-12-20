using QuotesApi.Abstractions;

namespace Quotes.Tests.Unit;

/// <summary>
/// Deterministic <see cref="IClock"/> for unit tests: time only moves when a test
/// sets or advances it, so expiry boundaries are tested without waiting.
/// </summary>
public sealed class FakeClock(DateTimeOffset utcNow) : IClock
{
    public DateTimeOffset UtcNow { get; set; } = utcNow;

    public void Advance(TimeSpan by) => UtcNow = UtcNow.Add(by);
}
