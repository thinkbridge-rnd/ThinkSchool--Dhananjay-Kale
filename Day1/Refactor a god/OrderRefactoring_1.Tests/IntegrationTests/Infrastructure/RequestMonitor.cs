using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;

namespace OrderRefactoring_1.Tests.IntegrationTests.Infrastructure;

/// <summary>
/// Observes the latest request from outside the API's own middleware. A
/// client that cancels never receives a response, so the server side result
/// must be read here.
/// </summary>
public sealed class RequestMonitor : IStartupFilter
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private readonly TaskCompletionSource<int> _statusCode = new(
        TaskCreationOptions.RunContinuationsAsynchronously);

    private CancellationToken _requestAborted;

    /// <summary>Status code of the first request, once it has ended.</summary>
    public Task<int> StatusCode => _statusCode.Task.WaitAsync(Timeout);

    /// <summary>
    /// Cancels the client call and blocks until the server has noticed.
    /// </summary>
    public void CancelAndWaitForServer(CancellationTokenSource client)
    {
        client.Cancel();

        if (!_requestAborted.WaitHandle.WaitOne(Timeout))
            throw new TimeoutException("The request was not aborted.");
    }

    public Action<IApplicationBuilder> Configure(
        Action<IApplicationBuilder> next) => app =>
    {
        app.Use(async (context, nextMiddleware) =>
        {
            _requestAborted = context.RequestAborted;

            try
            {
                await nextMiddleware(context);
                _statusCode.TrySetResult(context.Response.StatusCode);
            }
            catch (Exception ex)
            {
                _statusCode.TrySetException(ex);
                throw;
            }
        });

        next(app);
    };
}
