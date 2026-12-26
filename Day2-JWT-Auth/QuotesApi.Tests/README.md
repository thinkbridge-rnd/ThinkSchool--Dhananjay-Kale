# QuotesApi.Tests

xUnit tests for the Day 2 Quotes API. They run the full HTTP pipeline on SQL Server, using the Testcontainers fixture from `Quotes.Tests.Integration`.

## Requirements

- .NET 10 SDK
- Docker, running (one SQL Server 2022 container, about 2 GB of memory)

## Run

From the repository root:

```sh
dotnet test Day2-JWT-Auth/QuotesApi.Tests/QuotesApi.Tests.csproj
```
