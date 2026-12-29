using Azure.Messaging.ServiceBus;

namespace QuotesApi.Messaging;

/// <summary>
/// Runs the competing consumers: several <see cref="ServiceBusProcessor"/> instances for
/// each subscription. Every consumer runs on its own, so one that fails does not affect
/// the others, and no failure leaves <see cref="ExecuteAsync"/>, where it would stop the
/// whole host.
/// </summary>
public sealed class QuoteEventConsumerService(
    IServiceProvider services,
    ServiceBusOptions options,
    QuoteEventMessageProcessor messageProcessor,
    IHostApplicationLifetime lifetime,
    ILogger<QuoteEventConsumerService> logger) : BackgroundService
{
    private static readonly TimeSpan MaxLockRenewal = TimeSpan.FromMinutes(5);

    /// <summary>Time between attempts to start a consumer. Tests shorten it.</summary>
    public TimeSpan StartRetryDelay { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Half of the host's default shutdown timeout, which all hosted services share.
    /// Tests shorten it.
    /// </summary>
    public TimeSpan StopTimeout { get; init; } = TimeSpan.FromSeconds(15);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Enabled)
        {
            if (options.Error is not null)
            {
                logger.LogError("Service Bus messaging is disabled by an invalid setting: {Error}", options.Error);
            }
            else
            {
                logger.LogInformation("Service Bus messaging is disabled");
            }

            return;
        }

        // ApplicationStopping fires before stoppingToken, which gives running handlers
        // more time to stop.
        using var shutdown = CancellationTokenSource.CreateLinkedTokenSource(
            stoppingToken, lifetime.ApplicationStopping);

        (string Subscription, string ConsumerName)[] subscriptions =
        [
            (options.AuditSubscriptionName, QuoteAuditHandler.ConsumerName),
            (options.StatisticsSubscriptionName, QuoteStatisticsHandler.ConsumerName)
        ];

        await Task.WhenAll(
            from subscription in subscriptions
            from number in Enumerable.Range(1, options.ConsumersPerSubscription)
            select RunConsumerAsync(
                subscription.Subscription, subscription.ConsumerName, number, shutdown.Token));
    }

    private async Task RunConsumerAsync(
        string subscriptionName,
        string consumerName,
        int number,
        CancellationToken cancellationToken)
    {
        // The process ID tells two API instances on one machine apart.
        var processorName = $"{consumerName}-{number}-{Environment.ProcessId}";
        ServiceBusProcessor? processor = null;

        while (processor is null && !cancellationToken.IsCancellationRequested)
        {
            processor = await TryStartAsync(subscriptionName, consumerName, processorName, cancellationToken);

            if (processor is null)
            {
                await WaitAsync(StartRetryDelay, cancellationToken);
            }
        }

        if (processor is null)
        {
            return;
        }

        await WaitAsync(Timeout.InfiniteTimeSpan, cancellationToken);
        await StopAsync(processor, processorName);
    }

    /// <summary>
    /// Starts one processor, or returns null if that failed. Starting does not contact
    /// Azure: when Service Bus is unavailable, the processor reports errors and keeps
    /// reconnecting by itself.
    /// </summary>
    private async Task<ServiceBusProcessor?> TryStartAsync(
        string subscriptionName,
        string consumerName,
        string processorName,
        CancellationToken cancellationToken)
    {
        ServiceBusProcessor? processor = null;

        try
        {
            processor = services.GetRequiredService<ServiceBusClient>().CreateProcessor(
                options.TopicName,
                subscriptionName,
                new ServiceBusProcessorOptions
                {
                    ReceiveMode = ServiceBusReceiveMode.PeekLock,
                    AutoCompleteMessages = false,
                    MaxConcurrentCalls = 1,
                    PrefetchCount = 0,
                    MaxAutoLockRenewalDuration = MaxLockRenewal,
                    Identifier = processorName
                });

            processor.ProcessMessageAsync += args => messageProcessor.ProcessAsync(args, consumerName);
            processor.ProcessErrorAsync += args =>
            {
                logger.LogError(
                    args.Exception,
                    "Service Bus consumer {ProcessorName} failed during {ErrorSource}; it keeps running",
                    processorName, args.ErrorSource);
                return Task.CompletedTask;
            };

            await processor.StartProcessingAsync(cancellationToken);

            logger.LogInformation(
                "Service Bus consumer {ProcessorName} started and is connecting in the background", processorName);
            return processor;
        }
        catch (Exception exception)
        {
            if (!cancellationToken.IsCancellationRequested)
            {
                logger.LogError(
                    exception,
                    "Service Bus consumer {ProcessorName} could not start; next attempt in {RetryDelay}",
                    processorName, StartRetryDelay);
            }

            if (processor is not null)
            {
                await StopAsync(processor, processorName);
            }

            return null;
        }
    }

    // Closing also stops: it cancels the running handler, waits for it and then
    // releases the connection link.
    private async Task StopAsync(ServiceBusProcessor processor, string processorName)
    {
        try
        {
            await processor.CloseAsync(CancellationToken.None).WaitAsync(StopTimeout);
            logger.LogInformation("Service Bus consumer {ProcessorName} stopped", processorName);
        }
        catch (Exception exception)
        {
            // Unfinished messages are redelivered when their lock expires.
            logger.LogWarning(
                exception, "Service Bus consumer {ProcessorName} did not stop cleanly", processorName);
        }
    }

    private static async Task WaitAsync(TimeSpan delay, CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(delay, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // Shutdown.
        }
    }
}
