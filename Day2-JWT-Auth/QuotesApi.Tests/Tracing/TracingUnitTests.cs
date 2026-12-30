using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using Microsoft.Extensions.Configuration;
using OpenTelemetry.Exporter;
using QuotesApi.Diagnostics;
using QuotesApi.Infrastructure;
using QuotesApi.Models;
using QuotesApi.Repositories;

namespace QuotesApi.Tests.Tracing;

public sealed class TracingUnitTests : IDisposable
{
    private readonly ConcurrentQueue<Activity> _stopped = new();
    private readonly ActivityListener _listener;

    public TracingUnitTests()
    {
        _listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == QuotesApiTelemetry.ActivitySourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity => _stopped.Enqueue(activity)
        };
        ActivitySource.AddActivityListener(_listener);
    }

    public void Dispose() => _listener.Dispose();

    // ---------- OTLP configuration resolution ----------

    private static IConfiguration Config(params (string Key, string? Value)[] values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Key, v.Value)))
            .Build();

    [Fact]
    public void Resolve_NoEndpoint_DisabledButNotMisconfigured()
    {
        var status = TelemetryExtensions.ResolveOtlpExport(Config());
        Assert.False(status.Enabled);
        Assert.False(status.Misconfigured);
        Assert.Null(status.Endpoint);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Resolve_BlankEndpoint_TreatedAsNotConfigured(string endpoint)
    {
        var status = TelemetryExtensions.ResolveOtlpExport(Config((TelemetryExtensions.OtlpEndpointKey, endpoint)));
        Assert.False(status.Enabled);
        Assert.False(status.Misconfigured);
    }

    [Theory]
    [InlineData("localhost:4317")]
    [InlineData("not a uri")]
    [InlineData("ftp://collector:4317")]
    [InlineData("/relative/path")]
    public void Resolve_InvalidEndpoint_DisabledAndMisconfigured(string endpoint)
    {
        var status = TelemetryExtensions.ResolveOtlpExport(Config((TelemetryExtensions.OtlpEndpointKey, endpoint)));
        Assert.False(status.Enabled);
        Assert.True(status.Misconfigured);
    }

    [Fact]
    public void Resolve_UnsupportedProtocol_DisabledAndMisconfigured()
    {
        var status = TelemetryExtensions.ResolveOtlpExport(Config(
            (TelemetryExtensions.OtlpEndpointKey, "http://localhost:4317"),
            (TelemetryExtensions.OtlpProtocolKey, "carrier-pigeon")));
        Assert.False(status.Enabled);
        Assert.True(status.Misconfigured);
    }

    [Fact]
    public void Resolve_GrpcEndpoint_EnabledAsGiven()
    {
        var status = TelemetryExtensions.ResolveOtlpExport(Config(
            (TelemetryExtensions.OtlpEndpointKey, "http://jaeger:4317")));
        Assert.True(status.Enabled);
        Assert.Equal(OtlpExportProtocol.Grpc, status.Protocol);
        Assert.Equal(new Uri("http://jaeger:4317"), status.Endpoint);
    }

    [Fact]
    public void Resolve_HttpProtobufBaseAddress_AppendsTracesPath()
    {
        var status = TelemetryExtensions.ResolveOtlpExport(Config(
            (TelemetryExtensions.OtlpEndpointKey, "http://localhost:4318"),
            (TelemetryExtensions.OtlpProtocolKey, "http/protobuf")));
        Assert.True(status.Enabled);
        Assert.Equal(OtlpExportProtocol.HttpProtobuf, status.Protocol);
        Assert.Equal(new Uri("http://localhost:4318/v1/traces"), status.Endpoint);
    }

    [Fact]
    public void Resolve_FallsBackToStandardOtelVariables()
    {
        var status = TelemetryExtensions.ResolveOtlpExport(Config(
            (TelemetryExtensions.StandardEndpointVariable, "http://collector:4318/v1/traces"),
            (TelemetryExtensions.StandardProtocolVariable, "http/protobuf")));
        Assert.True(status.Enabled);
        Assert.Equal(new Uri("http://collector:4318/v1/traces"), status.Endpoint);
    }

    [Fact]
    public void Resolve_AppSettingTakesPrecedenceOverStandardVariable()
    {
        var status = TelemetryExtensions.ResolveOtlpExport(Config(
            (TelemetryExtensions.OtlpEndpointKey, "http://from-appsettings:4317"),
            (TelemetryExtensions.StandardEndpointVariable, "http://from-otel-variable:4317")));
        Assert.Equal(new Uri("http://from-appsettings:4317"), status.Endpoint);
    }

    // ---------- custom span status ----------

    private Activity StoppedSpan(string name) => Assert.Single(_stopped, a => a.DisplayName == name);

    [Fact]
    public async Task Decorator_Success_SetsOkStatusAndResult()
    {
        var repository = new TracingQuoteRepository(new StubQuoteRepository(deleteResult: true));

        Assert.True(await repository.DeleteAsync(7, CancellationToken.None));

        var span = Assert.Single(_stopped, a => a.DisplayName == "quotes.delete" && Equals(a.GetTagItem(QuotesApiTelemetry.QuoteIdTag), 7));
        Assert.Equal(ActivityStatusCode.Ok, span.Status);
        Assert.Equal("deleted", span.GetTagItem(QuotesApiTelemetry.ResultTag));
        Assert.Empty(span.Events);
    }

    [Fact]
    public async Task Decorator_Create_ForwardsTheCorrelationId_ButDoesNotTagIt()
    {
        const string correlationId = "correlation-decorator-create";
        var inner = new StubQuoteRepository();
        var quote = Quote.Create("Author", "Text").Value;

        Assert.Same(quote, await new TracingQuoteRepository(inner)
            .CreateAsync(quote, correlationId, CancellationToken.None));

        Assert.Equal(correlationId, inner.CreatedWithCorrelationId);
        Assert.Contains(_stopped, a => a.DisplayName == "quotes.create");
        Assert.DoesNotContain(_stopped.SelectMany(a => a.TagObjects), t => Equals(t.Value, correlationId));
    }

    [Fact]
    public async Task Decorator_Failure_RethrowsSameException_AndSetsErrorStatus()
    {
        var failure = new TimeoutException("secret-detail");
        var repository = new TracingQuoteRepository(new StubQuoteRepository(throwOnGet: failure));

        var thrown = await Assert.ThrowsAsync<TimeoutException>(() => repository.GetByIdAsync(11, CancellationToken.None));
        Assert.Same(failure, thrown);

        var span = Assert.Single(_stopped, a => a.DisplayName == "quotes.get_by_id" && Equals(a.GetTagItem(QuotesApiTelemetry.QuoteIdTag), 11));
        Assert.Equal(ActivityStatusCode.Error, span.Status);
        Assert.Equal(nameof(TimeoutException), span.StatusDescription);
        Assert.Equal(typeof(TimeoutException).FullName, span.GetTagItem(QuotesApiTelemetry.ErrorTypeTag));
        var exceptionEvent = Assert.Single(span.Events);
        Assert.Equal("exception", exceptionEvent.Name);
        Assert.DoesNotContain(exceptionEvent.Tags, t => Convert.ToString(t.Value)!.Contains("secret-detail"));
    }

    [Fact]
    public async Task Decorator_Cancellation_IsRecordedAsCancelledError_AndRethrown()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var repository = new TracingQuoteRepository(new StubQuoteRepository());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => repository.GetPageAsync(1, 10, cts.Token));

        var span = StoppedSpan("quotes.get_page");
        Assert.Equal(ActivityStatusCode.Error, span.Status);
        Assert.Equal("Operation cancelled", span.StatusDescription);
        Assert.Equal("cancelled", span.GetTagItem(QuotesApiTelemetry.ErrorTypeTag));
        Assert.Equal("cancelled", span.GetTagItem(QuotesApiTelemetry.ResultTag));
    }

    [Fact]
    public void MarkFailed_DownstreamHttpFailure_RecordsStatusCode_NotMessage()
    {
        using (var activity = QuotesApiTelemetry.StartOperation("unit.downstream", "downstream"))
        {
            activity.MarkFailed(new HttpRequestException("token=abc123", null, HttpStatusCode.BadGateway));
        }

        var span = StoppedSpan("unit.downstream");
        Assert.Equal(ActivityStatusCode.Error, span.Status);
        Assert.Equal(502, span.GetTagItem(QuotesApiTelemetry.HttpStatusTag));
        Assert.DoesNotContain(span.TagObjects.Concat(span.Events.SelectMany(e => e.Tags)),
            t => Convert.ToString(t.Value)!.Contains("abc123"));
    }

    [Fact]
    public void Helpers_AreNoOps_WhenNoListenerSamplesTheSpan()
    {
        Activity? none = null;
        none.MarkSucceeded("ok");
        none.MarkFailed(new InvalidOperationException());
    }

    private sealed class StubQuoteRepository(
        bool deleteResult = false,
        Exception? throwOnGet = null) : IQuoteRepository
    {
        public Task<(IReadOnlyList<Quote> Items, int TotalCount)> GetPageAsync(
            int page, int size, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult<(IReadOnlyList<Quote>, int)>(([], 0));
        }

        public Task<Quote?> GetByIdAsync(int id, CancellationToken cancellationToken) =>
            throwOnGet is null ? Task.FromResult<Quote?>(null) : Task.FromException<Quote?>(throwOnGet);

        public string? CreatedWithCorrelationId { get; private set; }

        public Task<Quote> CreateAsync(Quote quote, string correlationId, CancellationToken cancellationToken)
        {
            CreatedWithCorrelationId = correlationId;
            return Task.FromResult(quote);
        }

        public Task<bool> DeleteAsync(int id, CancellationToken cancellationToken) => Task.FromResult(deleteResult);

        public Task<Result<Quote>?> UpdateAuthorAsync(int id, string author, CancellationToken cancellationToken) =>
            Task.FromResult<Result<Quote>?>(null);
    }
}
