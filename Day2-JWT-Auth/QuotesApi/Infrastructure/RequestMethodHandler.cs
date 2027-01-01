using Polly;

namespace QuotesApi.Infrastructure;

/// <summary>
/// Records the HTTP method of every attempt, so that the retry strategy can tell whether a
/// request is idempotent, also when it failed without a response. Must be added after the
/// resilience handler, because only requests inside the pipeline have a resilience context.
/// </summary>
public sealed class RequestMethodHandler : DelegatingHandler
{
    private static readonly ResiliencePropertyKey<HttpMethod?> MethodKey = new("QuotesApi.RequestMethod");

    private static readonly HashSet<HttpMethod> IdempotentMethods =
        [HttpMethod.Get, HttpMethod.Head, HttpMethod.Options, HttpMethod.Put, HttpMethod.Delete];

    /// <summary>Returns false when the method is unknown, so that such a request is not repeated.</summary>
    public static bool IsIdempotent(ResilienceContext context) =>
        context.Properties.TryGetValue(MethodKey, out var method)
        && method is not null
        && IdempotentMethods.Contains(method);

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        request.GetResilienceContext()?.Properties.Set(MethodKey, request.Method);
        return base.SendAsync(request, cancellationToken);
    }
}
