# Day 10 – EF Core Change Tracker and AsNoTracking

## 1. Objective

Understand how Entity Framework Core tracks entity changes, performs identity resolution, and handles read-only queries using `AsNoTracking()`.

The implementation demonstrates:

- Entity tracking and change detection.
- Identity resolution in tracking queries.
- Difference between tracking and no-tracking queries.
- Performance comparison using 10,000 records.
- Automated tests for change tracking behavior.
- Memory allocation and execution-time comparison using BenchmarkDotNet.

## 2. Technology Stack

- C# and .NET 10
- Entity Framework Core 10.0.16
- SQLite
- xUnit
- BenchmarkDotNet

## 3. Project Folder Structure

```text
Day10/
├── global.json
└── EFCoreChangeTracker/
    ├── EFCoreChangeTracker.sln
    ├── README.md
    │
    ├── src/
    │   └── EFCoreChangeTracker/
    │       ├── Data/
    │       │   ├── AppDbContext.cs
    │       │   └── DatabaseInitializer.cs
    │       │
    │       ├── Models/
    │       │   └── Quote.cs
    │       │
    │       ├── Demonstrations/
    │       │   ├── IdentityResolutionDemo.cs
    │       │   ├── ChangeTrackerDemo.cs
    │       │   └── NoTrackingDemo.cs
    │       │
    │       ├── Program.cs
    │       └── EFCoreChangeTracker.csproj
    │
    ├── tests/
    │   └── EFCoreChangeTracker.Tests/
    │       ├── UnitTest1.cs
    │       └── EFCoreChangeTracker.Tests.csproj
    │
    ├── benchmarks/
    │   └── EFCoreChangeTracker.Benchmarks/
    │       ├── Program.cs
    │       ├── ReadPerformanceBenchmarks.cs
    │       └── EFCoreChangeTracker.Benchmarks.csproj
    │
    └── Evidence/
        └── BenchmarkResults.md
```

## 4. Folder and File Responsibilities

### 4.1 Root Configuration

**global.json**

Pins the .NET SDK to version 10.0.405 to ensure consistent SDK selection when building and running the solution.

**EFCoreChangeTracker.sln**

Contains the application, automated test project, and benchmark project in one solution.

**README.md**

Documents the objective, implementation, project structure, test cases, benchmark results, and execution instructions.

### 4.2 Source Code – src/EFCoreChangeTracker

Contains the main application implementation.

**Models/Quote.cs**

Defines the Quote entity with the following properties:

- Id
- Author
- Text
- CreatedAt

This entity represents the records stored in the SQLite database.

**Data/AppDbContext.cs**

Defines the EF Core DbContext.

Responsibilities:

- Provides access to the Quotes DbSet.
- Configures the primary key.
- Defines required fields and maximum property lengths.
- Connects the entity model with the database.

**Data/DatabaseInitializer.cs**

Initializes the SQLite database and inserts 10,000 sample quote records.

Responsibilities:

- Creates the database using EnsureCreatedAsync().
- Checks whether quote records already exist.
- Seeds sample records only when the table is empty.

**Demonstrations/IdentityResolutionDemo.cs**

Demonstrates identity resolution using tracking and no-tracking queries.

- Executes repeated tracking queries for the same entity.
- Verifies that EF Core returns the same object instance.
- Executes separate AsNoTracking() queries.
- Demonstrates that separate no-tracking queries return different instances.

**Demonstrations/ChangeTrackerDemo.cs**

Demonstrates the five EF Core entity states:

- Added
- Unchanged
- Modified
- Deleted
- Detached

It also demonstrates how SaveChangesAsync() persists changes and how an entity can be detached from the ChangeTracker.

**Demonstrations/NoTrackingDemo.cs**

Compares tracking and no-tracking queries using 10,000 quote records.

It displays:

- Number of records retrieved.
- Number of tracked entities after a tracking query.
- Number of tracked entities after an AsNoTracking() query.

Expected behavior:

- Tracking query: 10,000 records retrieved and 10,000 entities tracked.
- No-tracking query: 10,000 records retrieved and zero entities tracked.

**Program.cs**

Acts as the application entry point.

Execution sequence:

1. Configures the SQLite database connection.
2. Initializes the database and seeds 10,000 records.
3. Runs the identity resolution demonstration.
4. Runs the ChangeTracker states demonstration.
5. Runs the tracking versus no-tracking demonstration.
6. Displays the completion message.

### 4.3 Automated Tests – tests/EFCoreChangeTracker.Tests

Contains the xUnit test project.

**UnitTest1.cs**

Contains five automated tests that verify the expected behavior of EF Core tracking and no-tracking queries.

The tests use SQLite in-memory storage with an open connection so that the database remains available throughout each test.

### 4.4 Benchmark Project – benchmarks/EFCoreChangeTracker.Benchmarks

Contains the BenchmarkDotNet implementation.

**Program.cs**

Starts the BenchmarkDotNet runner for ReadPerformanceBenchmarks.

**ReadPerformanceBenchmarks.cs**

Measures the performance of two query approaches:

- TrackingRead: Retrieves records using a normal tracking query.
- NoTrackingRead: Retrieves records using AsNoTracking().

The benchmark uses a SQLite database containing 10,000 records and measures execution time and memory allocation.

### 4.5 Evidence – Evidence/

**BenchmarkResults.md**

Contains the actual BenchmarkDotNet Markdown report, including execution time, memory allocation, and garbage collection statistics.

## 5. Implementation Details

### 5.1 Identity Resolution

Two tracking queries retrieve the same quote using the same DbContext.

```csharp
var first = await context.Quotes
    .FirstAsync(q => q.Id == 1);

var second = await context.Quotes
    .FirstAsync(q => q.Id == 1);
```

EF Core returns the same object instance because the entity is already tracked.

With separate AsNoTracking() queries, EF Core returns separate object instances.

### 5.2 Change Tracker States

The implementation demonstrates five entity states:

| State | Description |
|---|---|
| Added | A new entity is added to the context. |
| Unchanged | The entity has no detected changes. |
| Modified | A tracked entity has been modified. |
| Deleted | The entity has been marked for deletion. |
| Detached | The entity is no longer tracked. |

Demonstrated state transition:

```text
Added
  |
  | SaveChanges()
  v
Unchanged
  |
  | Modify property
  v
Modified
  |
  | Remove()
  v
Deleted
  |
  | Detach()
  v
Detached
```

### 5.3 Tracking vs AsNoTracking

**Tracking query:**

```csharp
var quotes = await context.Quotes
    .OrderBy(q => q.Id)
    .ToListAsync();
```

**No-tracking query:**

```csharp
var quotes = await context.Quotes
    .AsNoTracking()
    .OrderBy(q => q.Id)
    .ToListAsync();
```

Both queries retrieve the same 10,000 records.

The tracking query registers the returned entities in the ChangeTracker, whereas AsNoTracking() retrieves the records without registering them for change tracking.

## 6. Automated Test Cases

Five xUnit tests were implemented to validate the behavior of Entity Framework Core.

| No. | Test Case | What It Verifies | Expected Result |
|---|---|---|---|
| 1 | TrackingQuery_TracksEntities | Retrieves two quotes and verifies that both entities are tracked by the DbContext. | 2 records retrieved and 2 entities tracked. |
| 2 | NoTrackingQuery_DoesNotTrackEntities | Retrieves quotes using AsNoTracking() and checks the ChangeTracker. | 2 records retrieved and 0 entities tracked. |
| 3 | TrackingQuery_ResolvesSameIdentity | Executes two tracking queries for the same quote and compares object references. | Both queries return the same object instance. |
| 4 | NoTrackingQuery_ReturnsSeparateInstances | Executes two no-tracking queries for the same quote and compares object references. | Different object instances are returned. |
| 5 | ModifiedEntity_IsDetectedAndSaved | Modifies a tracked entity, verifies its Modified state, saves changes, and checks the persisted value using another DbContext. | Modification is detected and successfully persisted. |

### Test Execution Result

```text
Total:     5
Passed:    5
Failed:    0
Skipped:   0
```

All five automated tests passed successfully.

## 7. Benchmark Results

BenchmarkDotNet was used to compare both query approaches with 10,000 SQLite records.

### Performance Comparison

| Metric | Tracking | AsNoTracking |
|---|---:|---:|
| Mean execution time | 45.00 ms | 19.27 ms |
| Memory allocated | 9.88 MB | 4.49 MB |

### Observed Improvement

- Execution time reduced by approximately 57.2%.
- Memory allocation reduced by approximately 54.6%.
- The no-tracking query was approximately 2.34 times faster in this benchmark.

These measurements are specific to the local test environment and workload.

Detailed BenchmarkDotNet output is available in:

`Evidence/BenchmarkResults.md`

## 8. Execution Commands

Run all commands from the `Day10/EFCoreChangeTracker` directory.

**Build the solution:**

```powershell
dotnet build .\EFCoreChangeTracker.sln --configuration Release
```

**Run the application:**

```powershell
dotnet run --project .\src\EFCoreChangeTracker\EFCoreChangeTracker.csproj --configuration Release
```

**Run automated tests:**

```powershell
dotnet test .\tests\EFCoreChangeTracker.Tests\EFCoreChangeTracker.Tests.csproj --configuration Release
```

**Run benchmarks:**

```powershell
dotnet run --project .\benchmarks\EFCoreChangeTracker.Benchmarks\EFCoreChangeTracker.Benchmarks.csproj --configuration Release
```

**Check package vulnerabilities:**

```powershell
dotnet list .\src\EFCoreChangeTracker\EFCoreChangeTracker.csproj package --vulnerable --include-transitive
```

## 9. When Not to Use AsNoTracking()

Do not use AsNoTracking() when retrieved entities need to be modified and persisted through the same DbContext using SaveChanges(), unless you explicitly attach or otherwise manage those entities.

For read-only queries, AsNoTracking() can reduce the overhead associated with change tracking.

## 10. Conclusion

This exercise demonstrates how EF Core change tracking supports entity modification, identity resolution, and persistence.

It also demonstrates how AsNoTracking() reduces tracking overhead for read-only workloads.

Using 10,000 SQLite records, the benchmark showed lower execution time and memory allocation for the no-tracking query in the tested environment.

The implementation was validated through a successful Release build, five passing automated tests, and a package vulnerability check that reported no vulnerable packages.