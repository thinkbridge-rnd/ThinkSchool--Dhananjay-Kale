using System.Net.Http;

namespace QuotesApi.Services;

public sealed class ExternalServiceClient(IHttpClientFactory httpClientFactory)
{
    public async Task<string> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        var client = httpClientFactory.CreateClient("my-service");

        var response = await client.GetAsync(
            "status",
            cancellationToken);

        response.EnsureSuccessStatusCode();

        return await response.Content.ReadAsStringAsync(cancellationToken);
    }
}
