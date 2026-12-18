# Day 10 – EF Core Query Translation and Projections

## 1. Overview

This project demonstrates how Entity Framework Core translates LINQ queries into SQL and how query projections can improve database performance by retrieving only the required columns.

It also demonstrates how accidental client-side filtering can retrieve unnecessary records and how to move filtering to the database.

### Objectives

1. Understand what SQL Entity Framework Core generates.
2. Enable EF Core SQL logging using `LogTo()`.
3. Compare a full entity query with a DTO projection.
4. Identify accidental client-side filtering.
5. Rewrite filtering logic so that it executes in the database.
6. Verify the implementation using automated tests and console output.

---

## 3. Project Structure

```text
QueryTranslationProjections/
│
├── QueryTranslationProjections.slnx
│
├── src/
│   └── QueryTranslationProjections/
│       │
│       ├── Data/
│       │   ├── AppDbContext.cs
│       │   ├── DatabaseConfiguration.cs
│       │   └── DatabaseInitializer.cs
│       │
│       ├── Models/
│       │   └── Quote.cs
│       │
│       ├── DTOs/
│       │   └── QuoteSummaryDto.cs
│       │
│       ├── Demonstrations/
│       │   ├── EntityQueryDemo.cs
│       │   ├── ProjectionDemo.cs
│       │   └── ClientEvaluationDemo.cs
│       │
│       ├── Program.cs
│       └── QueryTranslationProjections.csproj
│
├── tests/
│   └── QueryTranslationProjections.Tests/
│       ├── QueryTranslationTests.cs
│       └── QueryTranslationProjections.Tests.csproj
│
├── Evidence/
│   ├── OriginalQuery.sql
│   ├── ProjectedQuery.sql
│   ├── ClientEvaluationBefore.sql
│   ├── ClientEvaluationAfter.sql
│   ├── QueryComparison.md
│   └── ConsoleResults.txt
│
└── README.md
```

---

## 4. Database Configuration and SQL Logging

EF Core SQL logging is configured in `DatabaseConfiguration.cs`.

```csharp
optionsBuilder
    .UseSqlite(connectionString)
    .LogTo(Console.WriteLine, LogLevel.Information);

if (isDevelopment)
{
    optionsBuilder.EnableSensitiveDataLogging();
}
```

### Explanation

- `UseSqlite()` configures SQLite as the database provider.
- `LogTo()` displays EF Core logs in the console.
- `LogLevel.Information` includes executed database commands.
- `EnableSensitiveDataLogging()` allows parameter values to appear in development logs.

Sensitive data logging is enabled only in the Development environment because logs may contain sensitive application data.

### Verification

The console displays entries similar to:

```text
Executed DbCommand (0ms)
Parameters=[]
CommandType='Text'
CommandTimeout='30'
```

This confirms that EF Core is logging executed database commands.

---

## 5. Requirement 1 – Inspect the SQL Generated for a Full Entity Query

### LINQ Query

The original query retrieves complete `Quote` entities.

```csharp
var quotes = await context.Quotes
    .OrderBy(q => q.Id)
    .ToListAsync();
```

### Generated SQL

```sql
SELECT "q"."Id", "q"."Author", "q"."CreatedAt", "q"."Text"
FROM "Quotes" AS "q"
ORDER BY "q"."Id";
```

### Explanation

The query retrieves all four mapped columns:

- Id
- Author
- CreatedAt
- Text

Even if the application only needs the author and creation date, the complete entity query retrieves all mapped properties.

### Console Output

```text
========== FULL ENTITY QUERY ==========

Id: 1, Author: Albert Einstein,
Text: Life is like riding a bicycle. To keep your balance, you must keep moving.,
CreatedAt: 2026-01-10T10:00:00.0000000

Id: 2, Author: Mahatma Gandhi,
Text: Be the change that you wish to see in the world.,
CreatedAt: 2026-02-15T11:30:00.0000000

Id: 3, Author: Albert Einstein,
Text: Imagination is more important than knowledge.,
CreatedAt: 2026-03-20T09:15:00.0000000

Id: 4, Author: Steve Jobs,
Text: Stay hungry, stay foolish.,
CreatedAt: 2026-04-05T14:00:00.0000000

Id: 5, Author: A. P. J. Abdul Kalam,
Text: Dream, dream, dream. Dreams transform into thoughts and thoughts result in action.,
CreatedAt: 2026-05-12T08:45:00.0000000
```

**Result:** All five records were successfully retrieved with all four mapped columns.

---

## 6. Requirement 2 – Optimize the Query Using DTO Projection

### DTO Class

The `QuoteSummaryDto.cs` class contains only the properties required by the application.

```csharp
public sealed class QuoteSummaryDto
{
    public string Author { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
}
```

### Projected LINQ Query

```csharp
var quotes = await context.Quotes
    .OrderBy(q => q.Id)
    .Select(q => new QuoteSummaryDto
    {
        Author = q.Author,
        CreatedAt = q.CreatedAt
    })
    .ToListAsync();
```

### Generated SQL

```sql
SELECT "q"."Author", "q"."CreatedAt"
FROM "Quotes" AS "q"
ORDER BY "q"."Id";
```

### Console Output

```text
========== DTO PROJECTION ==========

Author: Albert Einstein, CreatedAt: 2026-01-10T10:00:00.0000000
Author: Mahatma Gandhi, CreatedAt: 2026-02-15T11:30:00.0000000
Author: Albert Einstein, CreatedAt: 2026-03-20T09:15:00.0000000
Author: Steve Jobs, CreatedAt: 2026-04-05T14:00:00.0000000
Author: A. P. J. Abdul Kalam, CreatedAt: 2026-05-12T08:45:00.0000000
```

### Comparison

| Full Entity Query                | DTO Projection                     |
| -------------------------------- | ---------------------------------- |
| Retrieves 4 columns              | Retrieves 2 columns                |
| Id, Author, CreatedAt, Text      | Author, CreatedAt                  |
| Returns complete entities        | Returns DTO objects                |
| Retrieves unnecessary properties | Retrieves only required properties |

### Explanation

The `Select()` operator creates a projection that tells EF Core which properties are required.

EF Core translates this projection into a SQL SELECT statement containing only the requested columns.

**Result:** The projected query retrieves only `Author` and `CreatedAt`, reducing the amount of data transferred from the database.

---

## 7. Requirement 3 – Identify and Fix Accidental Client-Side Filtering

### Before – Client-Side Filtering

The original implementation first retrieves all records and then filters them in application memory.

### LINQ Query

```csharp
var allQuotes = await context.Quotes
    .OrderBy(q => q.Id)
    .ToListAsync();

var clientFilteredQuotes = allQuotes
    .Where(q => IsAuthorStartingWithA(q.Author))
    .ToList();
```

### Filtering Method

```csharp
private static bool IsAuthorStartingWithA(string author)
{
    return author.StartsWith(
        "A",
        StringComparison.OrdinalIgnoreCase);
}
```

### Generated SQL

```sql
SELECT "q"."Id", "q"."Author", "q"."CreatedAt", "q"."Text"
FROM "Quotes" AS "q"
ORDER BY "q"."Id";
```

Notice that there is no `WHERE` condition in the SQL.

### Console Output

```text
--- BEFORE: Accidental client-side filtering ---

Records loaded from database: 5
Records remaining after in-memory filtering: 3
```

### Problem

The `ToListAsync()` method executes the database query and materializes all five records.

After that, the `.Where()` operation executes in application memory using LINQ-to-Objects.

This means the application retrieves five records even though it only needs three.

---

### After – Filtering Translated into SQL

The query was rewritten by moving the filtering condition before `ToListAsync()`.

### Optimized LINQ Query

```csharp
var databaseFilteredQuotes = await context.Quotes
    .Where(q => q.Author.StartsWith("A"))
    .OrderBy(q => q.Id)
    .ToListAsync();
```

### Generated SQL

```sql
SELECT "q"."Id", "q"."Author", "q"."CreatedAt", "q"."Text"
FROM "Quotes" AS "q"
WHERE "q"."Author" LIKE 'A%'
ORDER BY "q"."Id";
```

### Console Output

```text
--- AFTER: Filtering translated to SQL ---

Records returned by database: 3

Author: Albert Einstein
Author: Albert Einstein
Author: A. P. J. Abdul Kalam
```

### Improvement

The filtering condition is now included in the SQL WHERE clause.

The database performs filtering before returning the records to the application.

| Before                          | After                             |
| ------------------------------- | --------------------------------- |
| All 5 records retrieved         | Only 3 matching records retrieved |
| Filtering in application memory | Filtering in database             |
| No SQL WHERE clause             | SQL WHERE clause present          |

**Result:** Unnecessary records are no longer loaded into application memory.

### Important EF Core Note

This demonstration shows explicit client-side filtering after materialization using `ToListAsync()`.

It is not an example of EF Core silently evaluating an unsupported `Where()` expression on the client. Modern EF Core generally throws an exception when an untranslatable expression occurs in a filter, rather than silently moving that filtering to application memory.

---

## 8. Automated Test Results

The project includes four automated tests.

| Test                                                        | Purpose                            |
| ----------------------------------------------------------- | ---------------------------------- |
| `FullEntityQuery_ReturnsAllMappedProperties`                | Verifies full entity retrieval     |
| `ProjectionQuery_SelectsOnlyRequestedColumns`               | Verifies DTO projection            |
| `AccidentalClientSideFiltering_LoadsAllRowsBeforeFiltering` | Demonstrates client-side filtering |
| `TranslatableFilter_IsExecutedInDatabase`                   | Verifies database-side filtering   |

### Test Command

Run from the project root:

```powershell
dotnet test .\QueryTranslationProjections.slnx --configuration Release
```

### Test Summary

```text
Test summary:
Total: 4
Failed: 0
Succeeded: 4
Skipped: 0
```

**Result:** All four automated tests passed successfully.

---

## 9. Console Execution Results

The application was executed using the .NET CLI.

### Execution Command

Run from `src/QueryTranslationProjections`:

```powershell
dotnet run
```

The complete console output was captured in:

`Evidence/ConsoleResults.txt`

### A. SQL Logging Verification

EF Core successfully logged executed database commands.

```text
Executed DbCommand (11ms)
Executed DbCommand (2ms)
Executed DbCommand (0ms)
Executed DbCommand (0ms)
Executed DbCommand (0ms)
Executed DbCommand (0ms)
```

The logs include database initialization commands and the SQL generated by the demonstrations.

### B. Full Entity Query Verification

```text
========== FULL ENTITY QUERY ==========

Id: 1, Author: Albert Einstein
Id: 2, Author: Mahatma Gandhi
Id: 3, Author: Albert Einstein
Id: 4, Author: Steve Jobs
Id: 5, Author: A. P. J. Abdul Kalam
```

All five records were retrieved.

### C. DTO Projection Verification

```text
========== DTO PROJECTION ==========

Author: Albert Einstein
Author: Mahatma Gandhi
Author: Albert Einstein
Author: Steve Jobs
Author: A. P. J. Abdul Kalam
```

Only the projected properties were returned.

### D. Client-Side Filtering Verification

```text
--- BEFORE: Accidental client-side filtering ---

Records loaded from database: 5
Records remaining after in-memory filtering: 3
```

All five records were loaded before filtering.

### E. Database-Side Filtering Verification

```text
--- AFTER: Filtering translated to SQL ---

Records returned by database: 3

Author: Albert Einstein
Author: Albert Einstein
Author: A. P. J. Abdul Kalam
```

The database returned only three matching records.

### F. Final Application Output

```text
All demonstrations completed.
```

**Result:** All demonstrations executed successfully.

---

## 10. Evidence Files

The `Evidence` directory contains the SQL and console output used to verify the exercise.

| File                         | Description                                                    |
| ---------------------------- | -------------------------------------------------------------- |
| `OriginalQuery.sql`          | SQL generated by the full entity query                         |
| `ProjectedQuery.sql`         | SQL generated by the DTO projection                            |
| `ClientEvaluationBefore.sql` | SQL before fixing client-side filtering                        |
| `ClientEvaluationAfter.sql`  | SQL after moving filtering to the database                     |
| `QueryComparison.md`         | Comparison of the original and optimized queries               |
| `ConsoleResults.txt`         | Captured EF Core SQL logs and actual console execution results |

---

## 11. Final Requirement Verification

| Requirement                         | Status | Verification                         |
| ----------------------------------- | ------ | ------------------------------------ |
| Enable EF Core SQL logging          | Passed | Executed DbCommand logs              |
| Inspect original generated SQL      | Passed | Full entity SELECT statement         |
| Rewrite using DTO projection        | Passed | Only two columns selected            |
| Identify client-side filtering      | Passed | Five records loaded before filtering |
| Fix filtering using SQL translation | Passed | WHERE clause returns three records   |
| Run automated tests                 | Passed | 4 passed, 0 failed                   |

---

## 12. Final Conclusion

This exercise demonstrates how to inspect and optimize EF Core queries.

The original full entity query retrieved all four mapped columns, while the DTO projection retrieved only the two required columns.

The client-side filtering example initially loaded all five records into memory. After optimization, the filtering condition was translated into SQL and the database returned only three matching records.

SQL logging, console execution, evidence files, and automated tests were used to verify the implementation.

**Final Status: All exercise requirements demonstrated successfully.**

**Build/Test Status: 4 tests passed, 0 failed.**
