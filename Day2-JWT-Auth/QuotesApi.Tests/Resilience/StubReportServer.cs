using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace QuotesApi.Tests.Resilience;

/// <param name="Number">1 for the first call the server received.</param>
/// <param name="Timestamp">From <see cref="Stopwatch.GetTimestamp"/>.</param>
public sealed record ReceivedCall(int Number, string Method, string Path, string Body, long Timestamp);

/// <summary>
/// Stands in for the report receiver, which does not exist as a real service. It listens on a
/// free local port, and each test decides how it responds.
/// </summary>
public sealed class StubReportServer : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly ConcurrentQueue<ReceivedCall> _calls = new();
    private readonly ConcurrentDictionary<string, string> _reports = new();
    private int _callCount;

    private StubReportServer(WebApplication app)
    {
        _app = app;
        Respond = StoreAndAcceptAsync;
    }

    public Uri BaseAddress => new(_app.Urls.Single());

    /// <summary>Every call received so far, in order.</summary>
    public IReadOnlyList<ReceivedCall> Calls => _calls.ToArray();

    /// <summary>Stored reports: one per path, so a repeated PUT replaces the earlier one.</summary>
    public IReadOnlyDictionary<string, string> Reports => _reports;

    /// <summary>Handles each call. The default stores the report and returns 204.</summary>
    public Func<ReceivedCall, HttpContext, Task> Respond { get; set; }

    public static async Task<StubReportServer> StartAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");

        var app = builder.Build();
        var server = new StubReportServer(app);
        app.Run(server.HandleAsync);

        await app.StartAsync();
        return server;
    }

    public void Store(ReceivedCall call) => _reports[call.Path] = call.Body;

    public Task StoreAndAcceptAsync(ReceivedCall call, HttpContext context)
    {
        Store(call);
        context.Response.StatusCode = StatusCodes.Status204NoContent;
        return Task.CompletedTask;
    }

    /// <summary>Waits until the client gives up.</summary>
    public static async Task HangAsync(HttpContext context)
    {
        try
        {
            await Task.Delay(Timeout.Infinite, context.RequestAborted);
        }
        catch (OperationCanceledException)
        {
            // The client closed the connection.
        }
    }

    public async Task WaitForCallsAsync(int count)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (_calls.Count < count)
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException($"Expected {count} calls, but received {_calls.Count}.");
            }

            await Task.Delay(10);
        }
    }

    public async ValueTask DisposeAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await _app.StopAsync(timeout.Token);
        await _app.DisposeAsync();
    }

    private async Task HandleAsync(HttpContext context)
    {
        using var reader = new StreamReader(context.Request.Body);
        var body = await reader.ReadToEndAsync();

        var call = new ReceivedCall(
            Interlocked.Increment(ref _callCount),
            context.Request.Method,
            context.Request.Path.Value ?? string.Empty,
            body,
            Stopwatch.GetTimestamp());
        _calls.Enqueue(call);

        await Respond(call, context);
    }
}
