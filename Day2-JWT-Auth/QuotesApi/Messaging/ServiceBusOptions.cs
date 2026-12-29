using System.Globalization;

namespace QuotesApi.Messaging;

/// <summary>
/// Service Bus settings, resolved once at startup. Invalid settings disable messaging
/// instead of stopping the API; <see cref="Error"/> then names the setting, never its value.
/// </summary>
public sealed record ServiceBusOptions
{
    public const string SectionName = "ServiceBus";
    public const int DefaultConsumersPerSubscription = 2;
    public const int MaxConsumersPerSubscription = 10;

    // Service Bus limits.
    private const int MaxTopicNameLength = 260;
    private const int MaxSubscriptionNameLength = 50;

    public bool Enabled { get; private init; }

    /// <summary>Why messaging is disabled although it was configured, or null.</summary>
    public string? Error { get; private init; }

    public string FullyQualifiedNamespace { get; private init; } = string.Empty;

    public string TopicName { get; private init; } = string.Empty;

    public string AuditSubscriptionName { get; private init; } = string.Empty;

    public string StatisticsSubscriptionName { get; private init; } = string.Empty;

    /// <summary>Competing consumers per subscription in this API instance.</summary>
    public int ConsumersPerSubscription { get; private init; } = DefaultConsumersPerSubscription;

    public static ServiceBusOptions Resolve(IConfiguration configuration)
    {
        var section = configuration.GetSection(SectionName);

        var enabledValue = Read(section, nameof(Enabled));
        if (enabledValue is null)
        {
            return new ServiceBusOptions();
        }

        if (!bool.TryParse(enabledValue, out var enabled))
        {
            return Invalid(nameof(Enabled), "must be true or false");
        }

        if (!enabled)
        {
            return new ServiceBusOptions();
        }

        var fullyQualifiedNamespace = Read(section, nameof(FullyQualifiedNamespace));
        if (fullyQualifiedNamespace is null
            || !fullyQualifiedNamespace.Contains('.')
            || Uri.CheckHostName(fullyQualifiedNamespace) != UriHostNameType.Dns)
        {
            return Invalid(
                nameof(FullyQualifiedNamespace),
                "must be a host name such as <namespace>.servicebus.windows.net, not a URL or connection string");
        }

        var topicName = Read(section, nameof(TopicName));
        if (topicName is null || topicName.Length > MaxTopicNameLength)
        {
            return Invalid(nameof(TopicName), $"must be between 1 and {MaxTopicNameLength} characters");
        }

        var auditSubscriptionName = Read(section, nameof(AuditSubscriptionName));
        if (auditSubscriptionName is null || auditSubscriptionName.Length > MaxSubscriptionNameLength)
        {
            return Invalid(
                nameof(AuditSubscriptionName), $"must be between 1 and {MaxSubscriptionNameLength} characters");
        }

        var statisticsSubscriptionName = Read(section, nameof(StatisticsSubscriptionName));
        if (statisticsSubscriptionName is null || statisticsSubscriptionName.Length > MaxSubscriptionNameLength)
        {
            return Invalid(
                nameof(StatisticsSubscriptionName), $"must be between 1 and {MaxSubscriptionNameLength} characters");
        }

        // With one shared subscription, each message would reach only one of the two handlers.
        if (auditSubscriptionName.Equals(statisticsSubscriptionName, StringComparison.OrdinalIgnoreCase))
        {
            return Invalid(
                nameof(StatisticsSubscriptionName), $"must differ from {SectionName}:{nameof(AuditSubscriptionName)}");
        }

        var consumersValue = Read(section, nameof(ConsumersPerSubscription));
        var consumers = DefaultConsumersPerSubscription;
        if (consumersValue is not null
            && (!int.TryParse(consumersValue, NumberStyles.None, CultureInfo.InvariantCulture, out consumers)
                || consumers is < 1 or > MaxConsumersPerSubscription))
        {
            return Invalid(
                nameof(ConsumersPerSubscription), $"must be a number from 1 to {MaxConsumersPerSubscription}");
        }

        return new ServiceBusOptions
        {
            Enabled = true,
            FullyQualifiedNamespace = fullyQualifiedNamespace,
            TopicName = topicName,
            AuditSubscriptionName = auditSubscriptionName,
            StatisticsSubscriptionName = statisticsSubscriptionName,
            ConsumersPerSubscription = consumers
        };
    }

    private static string? Read(IConfiguration section, string key)
    {
        var value = section[key]?.Trim();
        return string.IsNullOrEmpty(value) ? null : value;
    }

    private static ServiceBusOptions Invalid(string key, string requirement) =>
        new() { Error = $"{SectionName}:{key} {requirement}." };
}
