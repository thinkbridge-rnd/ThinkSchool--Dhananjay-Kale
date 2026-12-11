@'

\# Day 5 — Polly HTTP Resilience



\## Objective



Configure outbound HTTP calls with Polly resilience policies using

Microsoft.Extensions.Http.Resilience.



\## Implementation



Location: `QuotesApi/Infrastructure/HttpClientRegistrationExtensions.cs`



Registered named HTTP client: `my-service`



Resilience configuration:



\- Retry: 3 retries.

\- Backoff: exponential.

\- Jitter: enabled.

\- Retry logging: structured ILogger warning messages.

\- Circuit breaker:

&#x20; - Failure ratio: 50%.

&#x20; - Sampling duration: 30 seconds.

&#x20; - Minimum throughput: 8 requests.

&#x20; - Break duration: 15 seconds.

\- Total request timeout: 10 seconds.



\## External service client



`QuotesApi/Services/ExternalServiceClient.cs`



Uses IHttpClientFactory to create the configured named HTTP client.

The base URL is configurable through:



`ExternalService:BaseUrl`



Default placeholder: `https://example.com/`



Configure a real service URL before making a live external request.



\## Tests



Location: `QuotesApi.Tests/PollyRetryTests.cs`



\### Test 1: Transient failures



\- First three requests return HTTP 503.

\- Fourth request returns HTTP 200.

\- Verifies four total requests.

\- Verifies three retry log messages.



\### Test 2: Persistent failures



\- All requests return HTTP 503.

\- Verifies four total attempts.

\- Verifies HttpRequestException is propagated.



\## Run the tests



```powershell

dotnet test .\\Day5\\PollyResilience\\QuotesApi.Tests\\QuotesApi.Tests.csproj
