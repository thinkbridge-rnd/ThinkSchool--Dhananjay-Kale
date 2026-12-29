using QuotesApi.Abstractions;
using QuotesApi.Abstractions.BackgroundJobs;
using QuotesApi.Middleware;

namespace QuotesApi.BackgroundJobs;

/// <summary>
/// Drains the background queue, one job at a time in FIFO order. The service is a
/// singleton, so each job's processor is resolved from its own DI scope.
/// </summary>
public sealed class QueuedBackgroundService(
    IBackgroundTaskQueue queue,
    IServiceScopeFactory scopeFactory,
    IHostApplicationLifetime lifetime,
    ILogger<QueuedBackgroundService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // stoppingToken fires only when the host stops this service, which is after
        // the web server has finished its open requests. ApplicationStopping fires
        // first, so linking it gives the running job more time to stop.
        using var shutdown = CancellationTokenSource.CreateLinkedTokenSource(
            stoppingToken, lifetime.ApplicationStopping);
        using var closeQueue = shutdown.Token.Register(queue.CompleteAdding);

        logger.LogInformation("Background worker started");

        try
        {
            while (true)
            {
                var workItem = await queue.DequeueAsync(shutdown.Token);
                await ProcessAsync(workItem, shutdown.Token);
            }
        }
        catch (OperationCanceledException) when (shutdown.IsCancellationRequested)
        {
            // Normal shutdown: stop waiting for work.
        }

        logger.LogInformation(
            "Background worker stopped; {DiscardedJobCount} queued jobs were discarded",
            queue.Count);
    }

    private async Task ProcessAsync(BackgroundWorkItem workItem, CancellationToken cancellationToken)
    {
        // The request's log context does not flow through the queue, so the
        // correlation ID is restored here for every log event the job writes.
        using var logScope = logger.BeginScope(new Dictionary<string, object>
        {
            [CorrelationIdLoggingMiddleware.CorrelationIdPropertyName] = workItem.CorrelationId
        });

        logger.LogInformation(
            "Background job {JobId} ({JobType}) started", workItem.JobId, workItem.JobType);

        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            await DispatchAsync(scope.ServiceProvider, workItem, cancellationToken);

            logger.LogInformation(
                "Background job {JobId} ({JobType}) completed", workItem.JobId, workItem.JobType);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            logger.LogInformation(
                "Background job {JobId} ({JobType}) cancelled by application shutdown",
                workItem.JobId, workItem.JobType);
        }
        catch (Exception exception)
        {
            // An exception that escaped ExecuteAsync would stop the whole host.
            logger.LogError(
                exception, "Background job {JobId} ({JobType}) failed", workItem.JobId, workItem.JobType);
        }
    }

    private static Task DispatchAsync(
        IServiceProvider services,
        BackgroundWorkItem workItem,
        CancellationToken cancellationToken) => workItem.JobType switch
    {
        IQuoteReportJob.JobType => services.GetRequiredService<IQuoteReportJob>()
            .ExecuteAsync(workItem, cancellationToken),
        _ => throw new InvalidOperationException(
            $"No processor is registered for job type '{workItem.JobType}'.")
    };
}
