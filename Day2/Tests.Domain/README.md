# Day 2 — Collection Domain Unit Tests

Unit tests for the `Collection` aggregate in `Day2/QuotesApi/Models/Collection.cs`,
written with **xUnit** and **FluentAssertions** on **.NET 10**.

The tests create the aggregate directly with `new Collection(...)`. They use no
DbContext, database, web host or shared fixture. Each test builds its own instance,
so the tests do not depend on each other or on the order they run in.

## Invariants covered

| # | Invariant | Test |
|---|-----------|------|
| 1 | Empty name throws | `Constructor_WithEmptyName_ShouldThrow` |
| 2 | Name longer than 80 characters throws | `Constructor_WithNameLongerThan80Characters_ShouldThrow` |
| 3 | Adding the 51st item throws | `AddItem_WhenAdding51stItem_ShouldThrow` |
| 4 | Adding a duplicate quote ID throws | `AddItem_WithDuplicateQuoteId_ShouldThrow` |
| 5 | Removing a quote ID that is not in the collection throws | `RemoveItem_WithNonExistentQuoteId_ShouldThrow` |
| 6 | Adding then removing an item leaves zero items | `AddThenRemoveItem_ShouldLeaveZeroItems` |

Each test that expects an exception also checks its message. This confirms that the
intended rule threw it, not some other validation.

## Run

```powershell
dotnet test .\Day2\Tests.Domain\Tests.Domain.csproj --configuration Release --logger "console;verbosity=normal"
```

## Latest result (Release, .NET 10)

```text
Test Run Successful.
Total tests: 6
     Passed: 6
     Failed: 0
 Total time: 1.5525 Seconds
```

| Test | Result | Duration |
|------|--------|----------|
| `Constructor_WithNameLongerThan80Characters_ShouldThrow` | Passed | 56 ms |
| `Constructor_WithEmptyName_ShouldThrow` | Passed | 2 ms |
| `RemoveItem_WithNonExistentQuoteId_ShouldThrow` | Passed | 2 ms |
| `AddThenRemoveItem_ShouldLeaveZeroItems` | Passed | 7 ms |
| `AddItem_WithDuplicateQuoteId_ShouldThrow` | Passed | 2 ms |
| `AddItem_WhenAdding51stItem_ShouldThrow` | Passed | 1 ms |

**About the 50 ms target:** the target is not fully met. Five tests finished under
50 ms (1–7 ms each), but the name-length test took 56 ms. That test ran first, so it
paid the one-time cost of JIT compilation and loading FluentAssertions. Earlier runs
showed the same pattern: the first test took about 1 s on a cold start and 81–106 ms
when warm, while the other five stayed in the single or low double digits.

The 1.5525 s "Total time" covers the whole `dotnet test` session: VSTest host startup,
test discovery and reporting. It does not measure the tests themselves.

## Build warning

The build succeeds with warning **NU1903**: `Microsoft.OpenApi` 2.0.0 has a known
high-severity vulnerability (GHSA-v5pm-xwqc-g5wc). The package comes into this project
through the reference to `QuotesApi`, which depends on `Microsoft.AspNetCore.OpenApi`.
It does not affect these tests. Upgrading the dependency is a production change and is
outside the scope of this task, so it is left unchanged here.
