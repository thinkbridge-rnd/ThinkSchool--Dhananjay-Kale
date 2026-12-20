using System.Collections.Concurrent;
using Serilog.Core;
using Serilog.Events;

namespace QuotesApi.Tests.Logging;

// Thread-safe Serilog sink that keeps every event in memory so tests can
// assert on structured properties (not on rendered console text).
public sealed class InMemoryLogSink : ILogEventSink
{
    private readonly ConcurrentQueue<LogEvent> _events = new();

    public IReadOnlyList<LogEvent> Events => _events.ToArray();

    public void Emit(LogEvent logEvent) => _events.Enqueue(logEvent);

    public static string? GetString(LogEvent logEvent, string propertyName) =>
        logEvent.Properties.TryGetValue(propertyName, out var value)
            && value is ScalarValue { Value: var scalar }
            ? scalar?.ToString()
            : null;

    public static string? SourceContext(LogEvent logEvent) =>
        GetString(logEvent, "SourceContext");
}
