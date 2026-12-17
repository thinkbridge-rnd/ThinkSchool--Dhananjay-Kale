# Day 2: Collection aggregate with Dependency Injection

A small .NET 10 API for collections of quotes. It is independent of `Day2/QuotesApi`.

**Objective:** build a `Collection` aggregate that protects its own rules, store it with EF Core
behind a repository, and make the use of Dependency Injection (DI) explicit.

## Repository Pattern and Dependency Injection are different things

| | Repository Pattern | Dependency Injection |
|---|---|---|
| Question it answers | How is database access hidden from the rest of the code? | Who creates the object a class needs, and how does the class get it? |
| In this project | `ICollectionRepository` and `CollectionRepository` | `AddCollectionServices`, constructor parameters and endpoint parameters |
| Without it | Endpoints would contain EF Core queries | Endpoints would call `new CollectionRepository(new ApplicationDbContext(...), ...)` |

You can have either one without the other. Here they work together: the repository defines the
abstraction, and DI supplies the implementation.

## How Dependency Injection Is Implemented

1. **Register.** [`ServiceCollectionExtensions.cs`](CollectionsApi/DependencyInjection/ServiceCollectionExtensions.cs),
   called from `Program.cs`, is the only place that maps an interface to an implementation:

   ```csharp
   services.AddDbContext<ApplicationDbContext>(options => options.UseSqlite(connectionString));
   services.AddScoped<ICollectionRepository, CollectionRepository>();
   services.AddSingleton(TimeProvider.System);
   ```

2. **Constructor injection.** [`CollectionRepository`](CollectionsApi/Repositories/CollectionRepository.cs)
   states what it needs and does not create it. `ApiExceptionHandler` and `ApplicationDbContext`
   do the same.

   ```csharp
   public CollectionRepository(ApplicationDbContext dbContext, ILogger<CollectionRepository> logger)
   ```

3. **Endpoint injection.** [`CollectionEndpoints`](CollectionsApi/Endpoints/CollectionEndpoints.cs)
   handlers ask for the interface, and ASP.NET Core passes in the registered implementation:

   ```csharp
   AddItemAsync(int id, AddCollectionItemRequest request,
       ICollectionRepository repository, TimeProvider timeProvider, CancellationToken cancellationToken)
   ```

### The complete flow for one request

Take `POST /api/collections/1/items`:

1. At startup, `Program.cs` calls `builder.Services.AddCollectionServices(...)`, which records the
   mappings above. No repository or `DbContext` exists yet.
2. When the request arrives, ASP.NET Core opens a DI scope for it.
3. The `AddItemAsync` handler has an `ICollectionRepository` parameter. The container looks up the
   mapping and finds `CollectionRepository`.
4. `CollectionRepository`'s constructor needs an `ApplicationDbContext` and a logger, so the
   container creates those first and passes them in.
5. The handler receives the repository and the singleton `TimeProvider`, and runs.
6. When the request ends, the scope is disposed, and the `DbContext` with it.

No application code calls `new CollectionRepository(...)` or `new ApplicationDbContext(...)`.
`GetRequiredService` appears once, in `ApplyDatabaseMigrationsAsync`. Migrations run before any
request exists, so that method has to create a scope to use the scoped `DbContext`. Endpoints and
classes never resolve services themselves.

### Tests that prove it

| What is proved | Test |
|---|---|
| Services resolve, with the stated lifetimes, and every constructor dependency is registered | [`ServiceRegistrationTests`](CollectionsApi.Tests/DependencyInjection/ServiceRegistrationTests.cs) |
| The repository's constructor receives its scope's own `DbContext` | `Repository_IsConstructedWithTheDbContextOfItsScope` in [`CollectionRepositoryTests`](CollectionsApi.Tests/Repositories/CollectionRepositoryTests.cs) |
| An unmodified endpoint uses whichever repository is registered | `Endpoint_ReceivesWhicheverRepositoryIsRegistered` in [`ApplicationBehaviourTests`](CollectionsApi.Tests/Api/ApplicationBehaviourTests.cs) |

### Service lifetimes

| Service | Lifetime | Why |
|---|---|---|
| `ApplicationDbContext` | Scoped | It tracks changes for one unit of work and is not thread-safe. One per request keeps requests isolated. |
| `ICollectionRepository` | Scoped | It holds the scoped `DbContext`. As a singleton it would keep one context alive for the whole application. |
| `TimeProvider` | Singleton | The system clock has no state and is thread-safe. Tests replace it with a fixed clock. |
| `ApiExceptionHandler` | Singleton | Set by `AddExceptionHandler`. It only depends on a logger. |

Within one request, loading and saving must use the same `DbContext`, because change tracking is
what detects the added or removed items. Scoped guarantees this. No service needs Transient, so
none is registered that way.

## Folder structure

```text
Day2/DI/
├── README.md
├── CollectionsApi/
│   ├── Program.cs              Startup
│   ├── DependencyInjection/    All service registrations, startup migration
│   ├── Domain/                 Collection, CollectionItem, business-rule exceptions
│   ├── Repositories/           ICollectionRepository, CollectionRepository
│   ├── Data/                   ApplicationDbContext and mapping
│   ├── Endpoints/              The four HTTP endpoints
│   ├── Contracts/              Request and response DTOs
│   ├── Middleware/             ApiExceptionHandler
│   └── Migrations/
└── CollectionsApi.Tests/
    ├── Domain/                 Aggregate rules
    ├── Repositories/           EF Core on SQLite, owned-type mapping, migrations
    ├── DependencyInjection/    Container resolution and lifetimes
    ├── Api/                    HTTP tests: endpoints, restart, server failures
    └── Support/                Test database, clock and application factory
```

## Aggregate and value object

`Collection` is the aggregate root. Its list is private, and `Items` returns a read-only wrapper,
so `AddItem` and `RemoveItem` are the only ways to change it. Casting `Items` to a mutable
collection and modifying it throws `NotSupportedException`.

`CollectionItem` is an immutable record with get-only properties and an internal constructor. It
has no identity of its own and is compared by value.

`AddItem` takes the timestamp as an argument, so the domain never reads the clock. The endpoint
gets the time from the injected `TimeProvider`.

### Invariants

| Rule | Exception |
|---|---|
| Name is not null, empty or whitespace | `InvalidCollectionDataException` (an `ArgumentException`) |
| Name has 3 to 80 characters, after trimming | `InvalidCollectionDataException` |
| Owner ID and quote ID are greater than zero (same as `QuotesApi`) | `InvalidCollectionDataException` |
| No duplicate quote IDs | `CollectionRuleException` (an `InvalidOperationException`) |
| At most 50 items | `CollectionRuleException` |
| A removed quote must be in the collection | `QuoteNotInCollectionException` (an `InvalidOperationException`) |

## EF Core mapping

`ApplicationDbContext` maps the items with `OwnsMany`:

- `Collections` and `CollectionItems` are separate tables.
- `CollectionId` is the foreign key. It is a shadow property, so it exists in the database but not
  on `CollectionItem`. Deleting a collection also deletes its items.
- The primary key `(CollectionId, QuoteId)` makes a quote unique within a collection, while
  different collections can contain the same quote.
- EF Core creates items through their constructor and fills the private `_items` field.
- Owned items are always loaded with their collection, so the rules see every item.

The schema comes from the `InitialCreate` migration, which is applied at startup. To check that the
model and the migrations still match (needs the `dotnet-ef` tool):

```powershell
dotnet ef migrations has-pending-model-changes --project Day2/DI/CollectionsApi
```

## Errors

[`ApiExceptionHandler`](CollectionsApi/Middleware/ApiExceptionHandler.cs) is the only place that
turns exceptions into responses. All error responses are ProblemDetails:

| Cause | Response |
|---|---|
| Business-rule exception (`IBusinessRuleViolation`) | 400 with the rule's message |
| Unknown collection, or quote not in the collection | 404 |
| Malformed or missing JSON body | 400 with a generic message |
| Anything else | 500 with a generic message; details go only to the log |

Business-rule exceptions derive from `ArgumentException` or `InvalidOperationException` and are
marked with `IBusinessRuleViolation`. The marker matters because EF Core and the DI container also
throw `InvalidOperationException`. Those are server faults, and returning their messages as a 400
would expose internal details. `QuoteNotInCollectionException` is a missing resource rather than a
broken rule, so it has no marker and is matched by its own type.

An unknown collection is not an exception: the endpoint returns the 404 itself.

## Endpoints

| Method and path | Body | Success | Errors |
|---|---|---|---|
| `POST /api/collections` | `{"name":"Favourites","ownerId":7}` | 201 | 400 |
| `GET /api/collections/{id}` | none | 200 | 404 |
| `POST /api/collections/{id}/items` | `{"quoteId":42}` | 200 | 400, 404 |
| `DELETE /api/collections/{id}/items/{quoteId}` | none | 204 | 400, 404 |

## Run the API

Run from the repository root. Migrations are applied at startup, and the data is stored in
`Day2/DI/CollectionsApi/collections.db`, which Git ignores.

```powershell
dotnet run --project Day2/DI/CollectionsApi
```

The API listens on `http://localhost:5210`.

## Reproduce the duplicate-quote 400

In a second PowerShell window (with a new database the first collection has ID 1; otherwise use
the `id` from the first response):

```powershell
$base = "http://localhost:5210/api/collections"

'{"name":"Favourites","ownerId":7}' | curl.exe -s -i -X POST $base -H "Content-Type: application/json" --data '@-'
'{"quoteId":42}' | curl.exe -s -i -X POST "$base/1/items" -H "Content-Type: application/json" --data '@-'
'{"quoteId":42}' | curl.exe -s -i -X POST "$base/1/items" -H "Content-Type: application/json" --data '@-'
```

Actual response to the last command. The API was restarted before it was sent, so the first item
had been read back from the database file:

```http
HTTP/1.1 400 Bad Request
Content-Type: application/problem+json
Date: Thu, 17 Dec 2026 18:59:32 GMT
Server: Kestrel
Cache-Control: no-cache,no-store
Expires: -1
Pragma: no-cache
Transfer-Encoding: chunked

{"title":"Collection rule violated.","status":400,"detail":"Quote 42 already exists in the collection.","instance":"/api/collections/1/items"}
```

Other requests:

```powershell
curl.exe -s -i "$base/1"                      # 200 with the items
curl.exe -s -i -X DELETE "$base/1/items/42"   # 204; repeating it gives 404
```

With the API still running and its tables dropped from the database, creating a collection returned
a 500 that reveals nothing. The SQLite error appeared only in the log:

```json
{"title":"An unexpected error occurred.","status":500,"detail":"The server could not process the request.","instance":"/api/collections"}
```

## Run the tests

```powershell
dotnet test Day2/DI/CollectionsApi.Tests --configuration Release
```

Actual result:

```text
Passed!  - Failed:     0, Passed:    56, Skipped:     0, Total:    56, Duration: 5 s - CollectionsApi.Tests.dll (net10.0)
```

Repository and API tests use temporary SQLite files created by the real migration, not EF Core
InMemory, so keys, foreign keys and owned-type persistence are tested.

## Limitations

- Two simultaneous requests for the same collection can both pass the aggregate's checks. The
  primary key still blocks a duplicate quote, but that request gets a 500 rather than a 400, and
  the 50-item limit could be exceeded. Fixing this needs a concurrency token on `Collection`.
- Quote IDs are not checked against `QuotesApi`, because this project is independent of it.
- There is no authentication, so `ownerId` comes from the request.
- Deleting a whole collection is available in the repository only; there is no endpoint for it.
- The repository's CI workflows do not run this test project.
