using Azure.Identity;
using Azure.Messaging.ServiceBus;
using QuotesApi.Abstractions.Messaging;
using QuotesApi.Messaging;

namespace QuotesApi.Infrastructure;

public static class MessagingExtensions
{
    /// <summary>
    /// Adds the Service Bus publisher and consumers. Nothing here connects to Azure, and
    /// neither invalid settings nor an outage can stop the API from starting.
    /// </summary>
    public static WebApplicationBuilder AddServiceBusMessaging(this WebApplicationBuilder builder)
    {
        var services = builder.Services;
        var options = ServiceBusOptions.Resolve(builder.Configuration);
        services.AddSingleton(options);

        if (options.Enabled)
        {
            // One connection shared by the publisher and all consumers. Signs in with
            // Microsoft Entra ID; connection strings are not supported.
            services.AddSingleton(_ => new ServiceBusClient(
                options.FullyQualifiedNamespace, new DefaultAzureCredential()));
            services.AddSingleton<ServiceBusMessagePublisher>();
            services.AddSingleton<IQuoteEventPublisher>(
                provider => provider.GetRequiredService<ServiceBusMessagePublisher>());
            services.AddSingleton<IOutboxPublisher>(
                provider => provider.GetRequiredService<ServiceBusMessagePublisher>());

            // Only when enabled: otherwise outbox messages wait untouched in the database.
            services.AddHostedService<OutboxRelayService>();
        }
        else
        {
            services.AddSingleton<IQuoteEventPublisher, DisabledMessagePublisher>();
            services.AddSingleton<IOutboxPublisher, DisabledMessagePublisher>();
        }

        if (builder.Environment.IsDevelopment())
        {
            if (options.Enabled)
            {
                services.AddSingleton<IPoisonMessagePublisher>(
                    provider => provider.GetRequiredService<ServiceBusMessagePublisher>());
            }
            else
            {
                services.AddSingleton<IPoisonMessagePublisher, DisabledMessagePublisher>();
            }
        }

        // Scoped: they share one DbContext, and so one transaction, per message.
        services.AddScoped<IIdempotentMessageProcessor, IdempotentMessageProcessor>();
        services.AddKeyedScoped<IQuoteEventHandler, QuoteAuditHandler>(QuoteAuditHandler.ConsumerName);
        services.AddKeyedScoped<IQuoteEventHandler, QuoteStatisticsHandler>(QuoteStatisticsHandler.ConsumerName);

        services.AddSingleton<QuoteEventMessageProcessor>();

        services.AddScoped<IOutboxStore, OutboxStore>();

        // Also runs when messaging is disabled, to log the reason.
        services.AddHostedService<QuoteEventConsumerService>();

        return builder;
    }
}
