using System.Collections.Concurrent;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using QuotesApi.BackgroundJobs;
using QuotesApi.Infrastructure;

namespace Quotes.Tests.Unit;

public class BackgroundJobOptionsTests
{
    private const string RetryAfterKey = "BackgroundJobs:RetryAfterSeconds";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [Fact]
    public void RetryAfterSeconds_NotConfigured_FailsStartup()
    {
        using var host = new OptionsHost();

        var act = host.Validate;

        act.Should().Throw<OptionsValidationException>().WithMessage("*RetryAfterSeconds must be between 1 and 3600*");
    }

    [Theory]
    [InlineData("0", false)]
    [InlineData("1", true)]
    [InlineData("3600", true)]
    [InlineData("3601", false)]
    public void StartupValidation_RetryAfterAroundRange_AcceptsOneTo3600(string value, bool expectedValid)
    {
        using var host = new OptionsHost(value);

        var act = host.Validate;

        if (expectedValid)
        {
            act.Should().NotThrow();
        }
        else
        {
            act.Should().Throw<OptionsValidationException>().WithMessage("*RetryAfterSeconds must be between 1 and 3600*");
        }
    }

    [Fact]
    public void StartupValidation_NonNumericRetryAfter_FailsNamingTheSetting()
    {
        using var host = new OptionsHost("abc");

        var act = host.Validate;

        act.Should().Throw<InvalidOperationException>().WithMessage($"*{RetryAfterKey}*");
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("abc")]
    public void Reload_InvalidValue_KeepsLastValidValueAndLaterRecovers(string invalidValue)
    {
        using var host = new OptionsHost("5");
        host.Validate();

        host.Reload("10");
        host.Current.Should().Be(10);

        host.Reload(invalidValue);
        host.Current.Should().Be(10);
        host.Logs.Should().Contain(log => log.Level == LogLevel.Warning && log.Message.Contains("stays at 10 seconds"));

        host.Reload("20");
        host.Current.Should().Be(20);
    }

    [Fact]
    public async Task ChangeLogger_SeveralReloads_ReportsOnlySuccessfulChanges()
    {
        using var host = new OptionsHost("5");
        host.Validate();
        using var changeLogger = ActivatorUtilities.CreateInstance<BackgroundJobOptionsChangeLogger>(host.Services);
        await changeLogger.StartAsync(CancellationToken.None);

        foreach (var value in new[] { "10", "10", "0", "abc", "20" })
        {
            host.Reload(value);
        }

        await changeLogger.StopAsync(CancellationToken.None);
        host.Reload("30");

        host.Logs.Where(log => log.Level == LogLevel.Information).Select(log => log.Message).Should().Equal(
            "Background-job Retry-After changed from 5 to 10 seconds",
            "Background-job Retry-After changed from 10 to 20 seconds");
    }

    [Fact]
    public void AddBackgroundJobs_RegistersChangeLoggerAsHostedService()
    {
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());

        builder.AddBackgroundJobs();

        builder.Services.Should().ContainSingle(service =>
            service.ServiceType == typeof(IHostedService)
            && service.ImplementationType == typeof(BackgroundJobOptionsChangeLogger));
    }

    [Fact]
    public async Task Reload_JsonFileSaved_UpdatesValueWithoutRestart()
    {
        var directory = Directory.CreateTempSubdirectory("quotes-reload-");
        try
        {
            var path = Path.Combine(directory.FullName, "appsettings.json");
            await File.WriteAllTextAsync(path, """{"BackgroundJobs":{"RetryAfterSeconds":5}}""");
            using (var host = new OptionsHost(configure: configuration =>
                configuration.AddJsonFile(path, optional: false, reloadOnChange: true)))
            {
                host.Validate();
                var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                using var subscription = host.Monitor.OnChange(options =>
                {
                    if (options.RetryAfterSeconds == 10)
                    {
                        changed.TrySetResult();
                    }
                });

                await File.WriteAllTextAsync(path, """{"BackgroundJobs":{"RetryAfterSeconds":10}}""");

                await changed.Task.WaitAsync(Timeout);
                host.Current.Should().Be(10);
            }
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void Snapshot_ValidReload_KeepsValueWithinScopeAndUpdatesInNextScope()
    {
        using var host = new OptionsHost("5");
        host.Validate();
        using var firstRequest = host.Services.CreateScope();
        var first = SnapshotOf(firstRequest);
        first.Should().BeOfType<BackgroundJobOptionsSnapshot>();
        first.Value.RetryAfterSeconds.Should().Be(5);

        host.Reload("10");

        first.Value.RetryAfterSeconds.Should().Be(5);
        first.Get(Options.DefaultName).Should().BeSameAs(first.Value);
        first.Get(null).Should().BeSameAs(first.Value);
        using var nextRequest = host.Services.CreateScope();
        SnapshotOf(nextRequest).Value.RetryAfterSeconds.Should().Be(10);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("abc")]
    public void Snapshot_InvalidReload_KeepsLastValidValueWithoutRepeatingTheWarning(string invalidValue)
    {
        using var host = new OptionsHost("5");
        host.Validate();
        host.Reload("10");
        host.Reload(invalidValue);
        var warnings = host.Logs.Count(log => log.Level == LogLevel.Warning);
        warnings.Should().BePositive();

        for (var request = 0; request < 3; request++)
        {
            using var scope = host.Services.CreateScope();
            SnapshotOf(scope).Value.RetryAfterSeconds.Should().Be(10);
        }

        host.Logs.Count(log => log.Level == LogLevel.Warning).Should().Be(warnings);
    }

    [Fact]
    public void Snapshot_OtherName_HasItsOwnValueAndKeepsTheLastValidDefaultValue()
    {
        using var host = new OptionsHost(
            "5",
            configure: configuration => configuration.AddInMemoryCollection(
                new Dictionary<string, string?> { ["OtherJobs:RetryAfterSeconds"] = "7" }),
            configureServices: services =>
                services.AddOptions<BackgroundJobOptions>("other").Configure<IConfiguration>(
                    (options, configuration) => configuration.GetSection("OtherJobs").Bind(options)));
        host.Validate();
        host.Reload("10");

        using (var scope = host.Services.CreateScope())
        {
            var snapshot = SnapshotOf(scope);
            snapshot.Get("other").RetryAfterSeconds.Should().Be(7);
            snapshot.Get("other").Should().BeSameAs(snapshot.Get("other"));
            snapshot.Value.RetryAfterSeconds.Should().Be(10);
        }

        host.Reload("0");

        using var nextScope = host.Services.CreateScope();
        SnapshotOf(nextScope).Value.RetryAfterSeconds.Should().Be(10);
    }

    [Fact]
    public async Task Snapshot_JsonFileSavedWithSyntaxError_KeepsLastValidValue()
    {
        var directory = Directory.CreateTempSubdirectory("quotes-broken-json-");
        try
        {
            var path = Path.Combine(directory.FullName, "appsettings.json");
            await File.WriteAllTextAsync(path, """{"BackgroundJobs":{"RetryAfterSeconds":10}}""");
            var loadFailed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using (var host = new OptionsHost(configure: configuration => configuration.AddJsonFile(source =>
            {
                source.Path = path;
                source.ReloadOnChange = true;
                source.ResolveFileProvider();
                source.OnLoadException = _ => loadFailed.TrySetResult();
            })))
            {
                host.Validate();

                await File.WriteAllTextAsync(path, """{"BackgroundJobs":{"RetryAfterSeconds":""");
                await loadFailed.Task.WaitAsync(Timeout);

                // The provider has dropped the file's values, but has not announced a change.
                host.ConfiguredValue.Should().BeNull();
                using var scope = host.Services.CreateScope();
                SnapshotOf(scope).Value.RetryAfterSeconds.Should().Be(10);
                host.Current.Should().Be(10);
            }
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Reload_OtherProviderAfterJsonSyntaxError_KeepsLastValidValue()
    {
        var directory = Directory.CreateTempSubdirectory("quotes-other-reload-");
        try
        {
            var path = Path.Combine(directory.FullName, "appsettings.json");
            await File.WriteAllTextAsync(path, """{"BackgroundJobs":{"RetryAfterSeconds":10}}""");
            var loadFailed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var otherProvider = new ManualReloadProvider();
            using (var host = new OptionsHost(configure: configuration => configuration
                .AddJsonFile(source =>
                {
                    source.Path = path;
                    source.ReloadOnChange = true;
                    source.ResolveFileProvider();
                    source.OnLoadException = _ => loadFailed.TrySetResult();
                })
                .Add(otherProvider)))
            {
                host.Validate();
                host.Current.Should().Be(10);

                await File.WriteAllTextAsync(path, """{"BackgroundJobs":{"RetryAfterSeconds":""");
                await loadFailed.Task.WaitAsync(Timeout);

                // The value is gone from the configuration, but nothing has bound the options again.
                host.ConfiguredValue.Should().BeNull();
                host.Logs.Should().NotContain(log => log.Level == LogLevel.Warning);

                // Not host.Reload(): that would load the broken file again and throw.
                otherProvider.AnnounceReload();

                host.Current.Should().Be(10);
                using (var scope = host.Services.CreateScope())
                {
                    SnapshotOf(scope).Value.RetryAfterSeconds.Should().Be(10);
                }

                host.Logs.Should().Contain(log =>
                    log.Level == LogLevel.Warning && log.Message.Contains("stays at 10 seconds"));

                var repaired = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                using var subscription = host.Monitor.OnChange(options =>
                {
                    if (options.RetryAfterSeconds == 20)
                    {
                        repaired.TrySetResult();
                    }
                });
                await File.WriteAllTextAsync(path, """{"BackgroundJobs":{"RetryAfterSeconds":20}}""");
                await repaired.Task.WaitAsync(Timeout);

                host.Current.Should().Be(20);
                using var nextScope = host.Services.CreateScope();
                SnapshotOf(nextScope).Value.RetryAfterSeconds.Should().Be(20);
            }
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void AddBackgroundJobs_RegistersSnapshotAsScoped()
    {
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());

        builder.AddBackgroundJobs();

        builder.Services.Should().ContainSingle(service =>
            service.ServiceType == typeof(IOptionsSnapshot<BackgroundJobOptions>)
            && service.Lifetime == ServiceLifetime.Scoped);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OverlappingChanges_OlderOneFinishesLast_KeepsNewestValidValue(bool callFactoryDirectly)
    {
        using var olderValueRead = new ManualResetEventSlim();
        using var finishOlder = new ManualResetEventSlim();
        using var host = new OptionsHost("5", configureServices: services =>
            services.PostConfigure<BackgroundJobOptions>(options =>
            {
                // Pauses the older change after it has read its value, before it is stored.
                if (options.RetryAfterSeconds == 10)
                {
                    olderValueRead.Set();
                    finishOlder.Wait(Timeout).Should().BeTrue("the test should release the older change");
                }
            }));
        host.Validate();
        var factory = host.Services.GetRequiredService<IOptionsFactory<BackgroundJobOptions>>();
        factory.Should().BeOfType<LastValidBackgroundJobOptionsFactory>();

        // IOptionsMonitor may run overlapping reloads one after the other, so the
        // factory is also called directly to make the two calls really overlap.
        Action applyChange = callFactoryDirectly ? () => factory.Create(Options.DefaultName) : host.Reload;

        host.SetValue("10");
        var older = Task.Factory.StartNew(applyChange, TaskCreationOptions.LongRunning);
        olderValueRead.Wait(Timeout).Should().BeTrue("the older change should read its value");

        host.SetValue("20");
        Thread? newerThread = null;
        var newer = Task.Factory.StartNew(
            () =>
            {
                Volatile.Write(ref newerThread, Thread.CurrentThread);
                applyChange();
            },
            TaskCreationOptions.LongRunning);

        // The newer change either completes or has to wait for the older one.
        SpinWait.SpinUntil(
            () => newer.IsCompleted
                || Volatile.Read(ref newerThread)?.ThreadState.HasFlag(ThreadState.WaitSleepJoin) == true,
            Timeout).Should().BeTrue("the newer change should finish or wait");

        finishOlder.Set();
        await Task.WhenAll(older, newer).WaitAsync(Timeout);

        // An invalid change falls back to the value the factory remembers.
        host.Reload("0");
        host.Current.Should().Be(20);
    }

    [Fact]
    public void PostConfigure_StartupAndReload_AdjustsBoundValueBeforeValidation()
    {
        using var host = new OptionsHost("5", configureServices: DoubleRetryAfter);

        host.Validate();
        host.Current.Should().Be(10);

        host.Reload("20");
        host.Current.Should().Be(40);

        // 2000 is in range, but the post-configured 4000 is not.
        host.Reload("2000");
        host.Current.Should().Be(40);

        host.Reload("30");
        host.Current.Should().Be(60);
    }

    [Fact]
    public void PostConfigure_MakesInitialValueInvalid_FailsStartup()
    {
        using var host = new OptionsHost("2000", configureServices: DoubleRetryAfter);

        var act = host.Validate;

        act.Should().Throw<OptionsValidationException>().WithMessage("*RetryAfterSeconds must be between 1 and 3600*");
    }

    private static IOptionsSnapshot<BackgroundJobOptions> SnapshotOf(IServiceScope scope) =>
        scope.ServiceProvider.GetRequiredService<IOptionsSnapshot<BackgroundJobOptions>>();

    // The property is init-only, so it is set by reflection, as the configuration binder does.
    private static void DoubleRetryAfter(IServiceCollection services) =>
        services.PostConfigure<BackgroundJobOptions>(options =>
            typeof(BackgroundJobOptions)
                .GetProperty(nameof(BackgroundJobOptions.RetryAfterSeconds))!
                .SetValue(options, options.RetryAfterSeconds * 2));

    /// <summary>The application's own registrations on top of in-memory configuration.</summary>
    private sealed class OptionsHost : IDisposable
    {
        private readonly ConfigurationManager _configuration;
        private readonly ListLoggerProvider _logs = new();

        public OptionsHost(
            string? retryAfter = null,
            Action<IConfigurationBuilder>? configure = null,
            Action<IServiceCollection>? configureServices = null)
        {
            var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
            _configuration = builder.Configuration;
            configure?.Invoke(_configuration);
            if (retryAfter is not null)
            {
                _configuration.AddInMemoryCollection(
                    new Dictionary<string, string?> { [RetryAfterKey] = retryAfter });
            }

            builder.Logging.AddProvider(_logs);
            builder.AddBackgroundJobs();
            configureServices?.Invoke(builder.Services);
            Services = builder.Services.BuildServiceProvider();
        }

        public ServiceProvider Services { get; }

        public IOptionsMonitor<BackgroundJobOptions> Monitor =>
            Services.GetRequiredService<IOptionsMonitor<BackgroundJobOptions>>();

        public string? ConfiguredValue => _configuration[RetryAfterKey];

        public int Current => Monitor.CurrentValue.RetryAfterSeconds;

        public IEnumerable<(LogLevel Level, string Message)> Logs => _logs.Entries;

        public void Validate() => Services.GetRequiredService<IStartupValidator>().Validate();

        /// <summary>Changes the configured value without announcing it.</summary>
        public void SetValue(string value) => _configuration[RetryAfterKey] = value;

        /// <summary>Announces a configuration change.</summary>
        public void Reload() => ((IConfigurationRoot)_configuration).Reload();

        public void Reload(string value)
        {
            SetValue(value);
            Reload();
        }

        public void Dispose()
        {
            Services.Dispose();
            _configuration.Dispose();
        }
    }

    /// <summary>An empty provider that announces a reload on request, like an unrelated settings file.</summary>
    private sealed class ManualReloadProvider : ConfigurationProvider, IConfigurationSource
    {
        public IConfigurationProvider Build(IConfigurationBuilder builder) => this;

        public void AnnounceReload() => OnReload();
    }

    private sealed class ListLoggerProvider : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<(LogLevel Level, string Message)> Entries { get; } = new();

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Enqueue((logLevel, formatter(state, exception)));

        public void Dispose()
        {
        }
    }
}
