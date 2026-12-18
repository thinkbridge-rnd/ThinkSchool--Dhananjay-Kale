using System.Reflection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using OrderRefactoring_1.Tests.IntegrationTests.Infrastructure;

namespace OrderRefactoring_1.Tests.RegressionTests;

/// <summary>
/// Hosts either the refactored controller (default) or, when the environment
/// variable ORDER_REGRESSION_TARGET is "original", the preserved original
/// controller. Both use the same host, database schema and data.
/// </summary>
public sealed class RegressionApiFactory(params IInterceptor[] interceptors)
    : SqliteFileApiFactory(interceptors)
{
    private static bool UseOriginal =>
        Environment.GetEnvironmentVariable("ORDER_REGRESSION_TARGET") switch
        {
            null or "" or "refactored" => false,
            "original" => true,
            var other => throw new InvalidOperationException(
                $"Unknown ORDER_REGRESSION_TARGET '{other}'.")
        };

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);

        if (!UseOriginal)
            return;

        builder.ConfigureTestServices(services =>
        {
            services.AddDbContext<LegacyOrders.ApplicationDbContext>(
                options => options
                    .UseSqlite(ConnectionString)
                    .AddInterceptors(Interceptors));

            services.AddControllers().ConfigureApplicationPartManager(parts =>
            {
                parts.ApplicationParts.Clear();
                parts.ApplicationParts.Add(new AssemblyPart(
                    typeof(LegacyOrders.OrderController).Assembly));
                parts.FeatureProviders.Clear();
                parts.FeatureProviders.Add(new OriginalControllerOnly());
            });
        });
    }

    private sealed class OriginalControllerOnly : ControllerFeatureProvider
    {
        protected override bool IsController(TypeInfo typeInfo) =>
            typeInfo == typeof(LegacyOrders.OrderController);
    }
}
