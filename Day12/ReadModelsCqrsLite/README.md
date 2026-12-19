# Day 12 – Read Models and CQRS-Lite

## 1. Project Overview

**Project:** ReadModelsCqrsLite  
**Technology:** C#, ASP.NET Core Minimal API, .NET 10, EF Core  
**Database:** SQL Server 2025 – ThinkSchool12  
**Testing:** xUnit, EF Core InMemory, WebApplicationFactory

### Objective

Implement CQRS-lite by separating write operations (Commands) from read operations (Queries).

The application manages authors and quotes and supports:

- Creating authors and quotes.
- Retrieving quote details.
- Retrieving author summaries with quote count and most recent quote.
- Input validation and automated testing.

---

## 2. What Is CQRS and CQRS-Lite?

**CQRS** stands for Command Query Responsibility Segregation.

It separates application operations into two categories:

| Commands | Queries |
|---|---|
| Modify application data | Retrieve application data |
| Perform write operations | Perform read operations |
| Use SaveChangesAsync | Do not modify database |
| Example: CreateQuoteCommand | Example: GetQuoteByIdHandler |

**CQRS-lite** is a simplified implementation of CQRS.

In this project:
- Commands and queries have separate handlers.
- Both use the same DbContext.
- Both use the same SQL Server database.
- Dependency Injection registers the handlers.
- No message broker or separate read database is required.

---

## 3. Complete Project Structure

```text
ReadModelsCqrsLite/
│
├── dotnet-tools.json
├── README.md
├── ReadModelsCqrsLite.slnx
│
├── src/
│   └── QuotesApi/
│       ├── Data/
│       │   ├── Migrations/
│       │   │   ├── 20261219063642_InitialCreate.cs
│       │   │   ├── 20261219063642_InitialCreate.Designer.cs
│       │   │   └── ApplicationDbContextModelSnapshot.cs
│       │   └── ApplicationDbContext.cs
│       │
│       ├── Domain/
│       │   ├── Author.cs
│       │   └── Quote.cs
│       │
│       ├── Features/
│       │   ├── Authors/
│       │   │   ├── Commands/CreateAuthorCommand.cs
│       │   │   ├── Models/AuthorSummaryDto.cs
│       │   │   └── Queries/GetAuthorSummaryHandler.cs
│       │   │
│       │   └── Quotes/
│       │       ├── Commands/CreateQuoteCommand.cs
│       │       ├── Models/QuoteDetailsDto.cs
│       │       └── Queries/GetQuoteByIdHandler.cs
│       │
│       ├── Properties/launchSettings.json
│       ├── appsettings.json
│       ├── appsettings.Development.json
│       ├── Program.cs
│       └── QuotesApi.csproj
│
└── tests/
    └── QuotesApi.Tests/
        ├── Integration/
        │   ├── CustomWebApplicationFactory.cs
        │   └── QuotesApiIntegrationTests.cs
        ├── UnitTest1.cs
        └── QuotesApi.Tests.csproj
```

### Important File Explanations

| File / Folder | Responsibility |
|---|---|
| Program.cs | API endpoints, DI registration and application configuration |
| Domain | Author and Quote entities |
| Data | DbContext and migrations |
| Commands | Write operation handlers |
| Queries | Read operation handlers |
| Models | Response DTOs |
| appsettings.json | SQL Server connection string |
| UnitTest1.cs | Eight unit tests |
| Integration | API integration tests |
| ReadModelsCqrsLite.slnx | Solution containing API and test projects |

---

## 4. Database Design

Database: `ThinkSchool12`

**Authors table**

| Column | Type |
|---|---|
| Id | int (Primary Key) |
| Name | nvarchar(100) |

**Quotes table**

| Column | Type |
|---|---|
| Id | int (Primary Key) |
| Text | nvarchar(1000) |
| AuthorId | int (Foreign Key) |
| CreatedAtUtc | datetime2 |

**Relationship:** One Author can have multiple Quotes (One-to-Many).

The foreign key uses `DeleteBehavior.Restrict`, preventing deletion of an author who has related quotes.

---

## 5. API Endpoints

| Method | Endpoint | Purpose |
|---|---|---|
| POST | `/api/authors` | Create author |
| POST | `/api/quotes` | Create quote |
| GET | `/api/quotes/{id}` | Get quote details |
| GET | `/api/authors/{id}/summary` | Get author summary |

### Expected HTTP Responses

- 201 Created – Resource created successfully.
- 200 OK – Data retrieved successfully.
- 400 Bad Request – Invalid input.
- 404 Not Found – Requested resource does not exist.

### Author Summary Response

The author summary includes:

- Author ID and name.
- Total quote count.
- Most recent quote.
- Most recent quote timestamp.

For an author without quotes, the count is zero and the most recent quote fields are null.


## 6. Important Implementation Concepts

- **ApplicationDbContext:** Connects application entities to database tables.
- **DbSet:** Represents an entity collection.
- **SaveChangesAsync:** Persists database changes.
- **AsNoTracking:** Avoids change tracking for read-only queries.
- **Select:** Projects database results into DTOs.
- **AnyAsync:** Checks whether a matching record exists.
- **FirstOrDefaultAsync:** Returns the first matching record or null.
- **DTO:** Defines the data returned by the API.
- **CancellationToken:** Supports cancellation of asynchronous operations.
- **Dependency Injection:** Registers and provides handlers to API endpoints.
- **EF Core Migration:** Tracks and applies database schema changes.

### Why Use DTOs?

DTOs expose only the required response fields instead of returning complete database entities.

This improves separation between database models and API responses.

---

## 7. Testing

Unit Test Cases
1. CreateAuthor_WithValidName_SavesAuthor — Passed
2. CreateAuthor_WithEmptyName_ThrowsArgumentException — Passed
3. CreateQuote_WithValidData_SavesQuote — Passed
4. CreateQuote_WithInvalidAuthorId_ThrowsArgumentException — Passed
5. GetQuoteById_WithExistingQuote_ReturnsQuoteDetails — Passed
6. GetQuoteById_WithMissingId_ReturnsNull — Passed
7. GetAuthorSummary_ReturnsQuoteCountAndMostRecentQuote — Passed
8. GetAuthorSummary_WithNoQuotes_ReturnsZeroCount — Passed
Integration Test Cases
1. Create author with valid data — Expected: 201 Created — Passed
2. Create author with empty name — Expected: 400 Bad Request — Passed
3. Create quote with valid data — Expected: 201 Created — Passed
4. Create quote with invalid AuthorId — Expected: 400 Bad Request — Passed
5. Get existing quote by ID — Expected: 200 OK — Passed
6. Get quote with a missing ID — Expected: 404 Not Found — Passed
7. Get summary for an existing author — Expected: 200 OK — Passed
8. Get summary for a missing author — Expected: 404 Not Found — Passed


### Verified Test Results

| Test Type | Passed | Failed |
|---|---:|---:|
| Unit Tests | 8 | 0 |
| Integration Tests | 8 | 0 |
| **Total** | **16** | **0** |

Run integration tests:

```powershell
dotnet test .\tests\QuotesApi.Tests\QuotesApi.Tests.csproj --filter "FullyQualifiedName~QuotesApiIntegrationTests"
```

Run complete test suite:

```powershell
dotnet test .\ReadModelsCqrsLite.slnx
```

---

## 8. EF Core Migration and SQL Verification

Create migration:

```powershell
dotnet ef migrations add InitialCreate --project .\src\QuotesApi\QuotesApi.csproj --startup-project .\src\QuotesApi\QuotesApi.csproj --output-dir Data\Migrations
```

Apply migration:

```powershell
dotnet ef database update --project .\src\QuotesApi\QuotesApi.csproj --startup-project .\src\QuotesApi\QuotesApi.csproj
```

Verify records in SSMS:

```sql
USE ThinkSchool12;
GO

SELECT * FROM dbo.Authors;
SELECT * FROM dbo.Quotes;
```

Verify author summaries:

```sql
SELECT
    a.Id,
    a.Name,
    COUNT(q.Id) AS QuoteCount,
    (
        SELECT TOP 1 q2.Text
        FROM dbo.Quotes q2
        WHERE q2.AuthorId = a.Id
        ORDER BY q2.CreatedAtUtc DESC
    ) AS MostRecentQuote
FROM dbo.Authors a
LEFT JOIN dbo.Quotes q ON a.Id = q.AuthorId
GROUP BY a.Id, a.Name;
```

The LEFT JOIN ensures that authors without quotes are also returned.
