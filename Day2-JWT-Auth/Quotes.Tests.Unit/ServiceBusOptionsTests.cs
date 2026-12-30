using Azure.Messaging.ServiceBus;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using QuotesApi.Abstractions.Messaging;
using QuotesApi.Infrastructure;
using QuotesApi.Messaging;

namespace Quotes.Tests.Unit;

/// <summary>Settings and the registrations that depend on them. Nothing connects to Azure.</summary>
public class ServiceBusOptionsTests
{
    private const string Namespace = "unit-tests.servicebus.invalid";

    [Fact]
    public void Resolve_ValidSettings_EnablesMessaging()
    {
        var options = Resolve(("ConsumersPerSubscription", "3"));

        options.Enabled.Should().BeTrue();
        options.Error.Should().BeNull();
        options.FullyQualifiedNamespace.Should().Be(Namespace);
        options.TopicName.Should().Be("topic");
        options.AuditSubscriptionName.Should().Be("audit-subscription");
        options.StatisticsSubscriptionName.Should().Be("statistics-subscription");
        options.ConsumersPerSubscription.Should().Be(3);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("false")]
    public void Resolve_NotEnabled_IsDisabledWithoutError(string? enabled)
    {
        // Other invalid settings do not matter while messaging is off.
        var options = Resolve(("Enabled", enabled), ("FullyQualifiedNamespace", "not valid"));

        options.Enabled.Should().BeFalse();
        options.Error.Should().BeNull();
    }

    [Fact]
    public void Resolve_NoConsumerCount_UsesTwo() =>
        Resolve(("ConsumersPerSubscription", null)).ConsumersPerSubscription.Should().Be(2);

    [Theory]
    [InlineData("Enabled", "secret-value")]
    [InlineData("FullyQualifiedNamespace", null)]
    [InlineData("FullyQualifiedNamespace", "secret-value")]
    [InlineData("FullyQualifiedNamespace", "https://secret-value.servicebus.windows.net")]
    [InlineData("FullyQualifiedNamespace", "Endpoint=sb://x.servicebus.windows.net/;SharedAccessKey=secret-value")]
    [InlineData("TopicName", " ")]
    [InlineData("AuditSubscriptionName", "")]
    [InlineData("AuditSubscriptionName", "secret-value-that-is-longer-than-the-limit-of-fifty-characters")]
    [InlineData("StatisticsSubscriptionName", null)]
    [InlineData("StatisticsSubscriptionName", "AUDIT-subscription")] // same as audit
    [InlineData("ConsumersPerSubscription", "0")]
    [InlineData("ConsumersPerSubscription", "11")]
    [InlineData("ConsumersPerSubscription", "-1")]
    [InlineData("ConsumersPerSubscription", "secret-value")]
    public void Resolve_InvalidSetting_DisablesMessagingAndNamesOnlyTheSetting(string key, string? value)
    {
        var options = Resolve((key, value));

        options.Enabled.Should().BeFalse();
        options.Error.Should().StartWith($"ServiceBus:{key} ").And.NotContain("secret-value");
    }

    [Theory]
    [InlineData("Development", true)]
    [InlineData("Production", false)]
    public async Task AddServiceBusMessaging_Enabled_UsesNamespaceAndRegistersPoisonPublisherOnlyInDevelopment(
        string environment, bool expectPoisonPublisher)
    {
        await using var services = BuildServices(environment, enabled: "true");

        // Creating the client does not open a connection.
        services.GetRequiredService<ServiceBusClient>().FullyQualifiedNamespace.Should().Be(Namespace);
        services.GetRequiredService<IQuoteEventPublisher>().Should().BeOfType<ServiceBusMessagePublisher>();
        services.GetRequiredService<IOutboxPublisher>().Should()
            .BeSameAs(services.GetRequiredService<IQuoteEventPublisher>());
        (services.GetService<IPoisonMessagePublisher>() is not null).Should().Be(expectPoisonPublisher);
    }

    [Fact]
    public async Task AddServiceBusMessaging_Disabled_RegistersNoClient()
    {
        await using var services = BuildServices("Development", enabled: "false");

        services.GetService<ServiceBusClient>().Should().BeNull();
        services.GetRequiredService<IQuoteEventPublisher>().Should().BeOfType<DisabledMessagePublisher>();
        services.GetRequiredService<IOutboxPublisher>().Should().BeOfType<DisabledMessagePublisher>();
        services.GetRequiredService<IPoisonMessagePublisher>().Should().BeOfType<DisabledMessagePublisher>();
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData("false", false)]
    [InlineData("not-a-bool", false)]
    public void AddServiceBusMessaging_RegistersTheOutboxRelayOnlyWhenEnabled(string enabled, bool expected) =>
        CreateBuilder("Production", enabled).Services
            .Any(service => service.ServiceType == typeof(IHostedService)
                && service.ImplementationType == typeof(OutboxRelayService))
            .Should().Be(expected);

    private static ServiceProvider BuildServices(string environment, string enabled) =>
        CreateBuilder(environment, enabled).Services.BuildServiceProvider();

    private static WebApplicationBuilder CreateBuilder(string environment, string enabled)
    {
        var builder = WebApplication.CreateEmptyBuilder(
            new WebApplicationOptions { EnvironmentName = environment });
        builder.Configuration.AddInMemoryCollection(Settings(("Enabled", enabled)));
        builder.Services.AddLogging();

        builder.AddServiceBusMessaging();

        return builder;
    }

    private static ServiceBusOptions Resolve(params (string Key, string? Value)[] overrides) =>
        ServiceBusOptions.Resolve(
            new ConfigurationBuilder().AddInMemoryCollection(Settings(overrides)).Build());

    private static Dictionary<string, string?> Settings(params (string Key, string? Value)[] overrides)
    {
        var settings = new Dictionary<string, string?>
        {
            ["ServiceBus:Enabled"] = "true",
            ["ServiceBus:FullyQualifiedNamespace"] = Namespace,
            ["ServiceBus:TopicName"] = "topic",
            ["ServiceBus:AuditSubscriptionName"] = "audit-subscription",
            ["ServiceBus:StatisticsSubscriptionName"] = "statistics-subscription",
            ["ServiceBus:ConsumersPerSubscription"] = "2"
        };
        foreach (var (key, value) in overrides)
        {
            settings[$"ServiceBus:{key}"] = value;
        }

        return settings;
    }
}
