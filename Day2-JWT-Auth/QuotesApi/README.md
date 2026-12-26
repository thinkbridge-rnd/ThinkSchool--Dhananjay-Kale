# Quotes API - Day 2 JWT Auth

The .NET 10 Quotes API supports quote CRUD and pagination under `/api/quotes`, plus collection operations under `/api/collections`.

## Requirements

- .NET 10 SDK
- SQL Server (the only supported database)
- Docker, for the SQL Server-backed tests only

## Run

From the repository root:

```sh
dotnet run --project Day2-JWT-Auth/QuotesApi/QuotesApi.csproj --launch-profile http
```

OpenAPI is enabled in Development. Set up the database (below) and the JWT key first, or the app will not start.

## Database (SQL Server)

| Key | Environment variable | Default |
|---|---|---|
| `DatabaseProvider` | `DatabaseProvider` | `SqlServer` in `appsettings.json`; no other value is accepted |
| `ConnectionStrings:Quotes` | `ConnectionStrings__Quotes` | none: you must set it |

The connection string is not in `appsettings.json`, because it can contain a password. For local development, from the repository root:

```sh
dotnet user-secrets set "ConnectionStrings:Quotes" "Server=localhost;Database=<your database>;Trusted_Connection=True;TrustServerCertificate=True" --project Day2-JWT-Auth/QuotesApi/QuotesApi.csproj
```

`TrustServerCertificate=True` is for local servers only. In other environments, set `ConnectionStrings__Quotes`.

- **Fail fast:** if the provider is missing or unsupported, or the connection string is missing, startup stops with an error that names the setting. There is no fallback database.
- **Migrations run at startup** against the configured database, so check the connection string before you start the app.
- **Migrations live in `../QuotesApi.SqlServerMigrations`.** Building or publishing `QuotesApi` copies `QuotesApi.SqlServerMigrations.dll` next to the app, which loads it at startup.
- **Connection retries** for transient errors (`EnableRetryOnFailure`) are not configured.

To add a migration, from `Day2-JWT-Auth`, set `QUOTES_SQLSERVER_CONNECTION_STRING` (used only by the EF Core tools) and run:

```sh
dotnet ef migrations add <Name> --project QuotesApi.SqlServerMigrations --startup-project QuotesApi.SqlServerMigrations
```

SQLite was the default until December 2026. An old local `quotes.db` is no longer read, and its data is not copied to SQL Server.

## Authentication (JWT)

`POST`, `PUT`, and `DELETE` quote endpoints need a bearer token. `GET` quote endpoints and all collection endpoints stay public.

### Setup

The signing key is read from `Jwt:Key` and is never stored in `appsettings.json` or code. It must be at least 32 bytes (256 bits), or the app will not start. From the repository root:

```sh
dotnet user-secrets set "Jwt:Key" "<at least 32 random characters>" --project Day2-JWT-Auth/QuotesApi/QuotesApi.csproj
# Development only: creates this user (password stored as a BCrypt hash) at startup
dotnet user-secrets set "SeedUser:Email" "user@example.com" --project Day2-JWT-Auth/QuotesApi/QuotesApi.csproj
dotnet user-secrets set "SeedUser:Password" "<your development password>" --project Day2-JWT-Auth/QuotesApi/QuotesApi.csproj
```

In other environments, set the `Jwt__Key` environment variable. Issuer, audience and the access-token lifetime (15 minutes) are in `appsettings.json`. The 7-day refresh-token lifetime is fixed in code (`TokenService.RefreshTokenLifetime`).

### Login

`POST /api/auth/login` with `{ "email": "...", "password": "..." }` returns:

```json
{ "access_token": "<HS256 JWT>", "refresh_token": "<random value>", "expires_in": 900 }
```

A wrong password and an unknown email both return `401`. Send the token as `Authorization: Bearer <access_token>`. Requests with a missing, invalid or expired token get `401` with a `WWW-Authenticate: Bearer ...` header.

### Refresh and logout

The refresh token is a 512-bit random value valid for 7 days. The server stores only its SHA-256 hash in the `RefreshTokens` table, never the raw value.

- `POST /api/auth/refresh` with `{ "refreshToken": "..." }` returns a new access/refresh pair in the same shape as login. Each refresh token works once: the old one is revoked and its replacement's hash is recorded in `ReplacedByToken`. Unknown, expired and revoked tokens get `401`.
- Presenting a refresh token that was already rotated is treated as theft. Every token from that login (its family) is revoked, a `SECURITY EVENT` warning is logged, and the user must log in again.
- `POST /api/auth/logout` with `{ "refreshToken": "..." }` revokes that refresh token.

`../REFRESH-TOKEN-EVIDENCE.md` maps each requirement to its code and tests.

### Postman checks

Import `QuotesApi.postman_collection.json`. Set its `test_email` and `test_password` variables to the Development user configured above. Create/select a Postman environment with `jwt_key` set to the same local `Jwt:Key`; do not commit or export that secret. Run the collection in order:

1. Login — saves `access_token`.
2. Create quote without a token — expects `401` and a Bearer challenge.
3. Create quote with a valid token — expects `201` and saves the quote ID.
4. Create quote with an expired token — expects `401` with `error="invalid_token"` and an expiration detail.

GET stays public. POST, PUT, and DELETE require authentication.

### Curl verification

Use the following commands after starting the API at `http://localhost:5029`.

**1. POST without an access token — expected 401 Unauthorized**

```bash
curl -i -X POST http://localhost:5029/api/quotes \
  -H "Content-Type: application/json" \
  -d "{\"author\":\"Test Author\",\"text\":\"JWT authentication test\"}"
```

Expected response: `401 Unauthorized`.

**2. POST with a valid access token — expected 201 Created**

```bash
curl -i -X POST http://localhost:5029/api/quotes \
  -H "Content-Type: application/json" \
  -H "Authorization: Bearer YOUR_ACCESS_TOKEN" \
  -d "{\"author\":\"Test Author\",\"text\":\"JWT authentication test\"}"
```

Expected response: `201 Created`.

**3. POST with an expired access token — expected 401 Unauthorized**

```bash
curl -i -X POST http://localhost:5029/api/quotes \
  -H "Content-Type: application/json" \
  -H "Authorization: Bearer YOUR_EXPIRED_TOKEN" \
  -d "{\"author\":\"Test Author\",\"text\":\"JWT authentication test\"}"
```

Expected response: `401 Unauthorized`, with a `WWW-Authenticate: Bearer` challenge indicating an invalid or expired token.

Replace the token placeholders with locally generated tokens. Never include real tokens or signing keys in this README.


## Tests

From the repository root:

```sh
dotnet test Day2-JWT-Auth/Quotes.Tests.Unit/Quotes.Tests.Unit.csproj                 # no database
dotnet test Day2-JWT-Auth/QuotesApi.Tests/QuotesApi.Tests.csproj                     # needs Docker
dotnet test Day2-JWT-Auth/Quotes.Tests.Integration/Quotes.Tests.Integration.csproj   # needs Docker
```

The last two each start one SQL Server 2022 container through Testcontainers and give every test its own `QuotesTest_...` database. They never use your configured connection string: a guard blocks any other database.

Run them one at a time, because each container needs about 2 GB of memory. For a solution-wide run, add `-m:1`, as `ci.yml` does.


## Quote business rules

`Quote` is a rich domain model. Every quote is created through `Quote.Create(author, text)`, and the author is changed through `quote.ChangeAuthor(author)`. Both return either the quote or a `DomainError`, which the API returns as a `400` validation problem.

Enforced in the domain (`Models/Quote.cs`):

- **Author:** 1–200 characters after trimming. Runs of whitespace are collapsed into one space. It must contain at least one letter or digit, in any script, and no control characters.
- **Text:** 1–1000 characters after trimming. It must contain at least one letter or digit and no control characters; line breaks and tabs are allowed.
- **Text is immutable** after creation: the property has no setter, and EF Core throws if it is modified after saving.
- **Soft deletion:** deleting sets `IsDeleted`. The row is kept, and deleted quotes are hidden from every normal query.

These rules reject content no real quote could have, such as `"..."` or a zero-width space. They deliberately accept short real content such as `老子` (Laozi) or `"Jesus wept."`.

### Open business decisions

The current rules accept short but syntactically valid values such as author `"a"` with text `"bb"`. Rejecting them needs a business decision, because each option also rejects some real quotes:

1. **Minimum meaningful length.** Should Text require, for example, at least 3 letters or digits? That would reject `"仁"` and similar one-character quotes. A minimum for Author would reject `"Q"` or `"孔子"`. If adopted, count letters and digits rather than raw characters, and add it in `Quote.Validate`.
2. **Unknown authors.** Should an unknown author be stored as an agreed value such as `"Anonymous"` or `"Unknown"`, or should Author become optional?
3. **Duplicates.** Should the same author and text be allowed twice? Enforcing this needs the database (a check in the endpoint or repository, or a unique index), not the `Quote` entity.
4. **Placeholder and junk content** (`"test"`, `"asdf"`, `"aaaa"`). Blocklists and repetition rules have false positives and are easy to get around. If this matters, prefer moderation (a review status or user reports) over more validation.
5. **Collections referencing deleted quotes.** A collection keeps the IDs of quotes that are later soft-deleted. Should those items be hidden, removed, or kept?

## Distributed tracing (OpenTelemetry + Jaeger)

Tracing is part of this API (`Infrastructure/TelemetryExtensions.cs`, registered by `builder.AddOpenTelemetryTracing()` in `Program.cs`).

- Instrumentation: ASP.NET Core (incoming requests), EF Core (database calls), HttpClient (outbound calls) and the `QuotesApi` ActivitySource. Its custom spans, such as `quotes.create` and `collections.update`, come from repository decorators in `Diagnostics/`.
- Serilog log events carry the current W3C `TraceId` and `SpanId`. The console template prints both, and they match the trace in Jaeger. `CorrelationId` (`HttpContext.TraceIdentifier`) is still logged separately.
- Spans never carry passwords, tokens, e-mails, quote author/text, owner ids or exception messages. Query strings are redacted, and EF spans contain parameterised SQL only.

### Configuration

| Key (appsettings) | Environment variable | Default |
|---|---|---|
| `OpenTelemetry:ServiceName` | `OpenTelemetry__ServiceName` | `QuotesApi` |
| `OpenTelemetry:Otlp:Endpoint` | `OpenTelemetry__Otlp__Endpoint` (fallback: `OTEL_EXPORTER_OTLP_ENDPOINT`) | empty, so nothing is exported |
| `OpenTelemetry:Otlp:Protocol` | `OpenTelemetry__Otlp__Protocol` (fallback: `OTEL_EXPORTER_OTLP_PROTOCOL`) | `grpc` (or `http/protobuf`) |

- If no endpoint is set, the API runs normally. Spans are still created, so logs keep their TraceId, but nothing is exported. An `Information` log says so.
- If the endpoint or protocol is invalid, the API still starts with export disabled and logs a `Warning`.
- The `http`/`https` launch profiles set `OpenTelemetry__Otlp__Endpoint=http://localhost:4317`. Tests do not use the profiles, so they never export.

### Run with Jaeger

```powershell
# from Day2-JWT-Auth
docker compose -f docker-compose.jaeger.yml up -d      # Jaeger UI http://localhost:16686, OTLP 4317/4318
dotnet run --project QuotesApi --launch-profile http    # exports to http://localhost:4317

# without the launch profile (set Development, otherwise user-secrets such as Jwt:Key are not loaded):
$env:ASPNETCORE_ENVIRONMENT = "Development"
$env:OpenTelemetry__Otlp__Endpoint = "http://localhost:4317"
dotnet run --project QuotesApi --no-launch-profile

curl http://localhost:5029/api/quotes                   # then open Jaeger, service "QuotesApi", Find Traces
docker compose -f docker-compose.jaeger.yml down
```

Tracing tests: `dotnet test QuotesApi.Tests --filter "FullyQualifiedName~Tracing"`. They need Docker for SQL Server, but no Jaeger.
Evidence: `Day4/Submission/OpenTelemetryQuotesApiEvidence.md`.
