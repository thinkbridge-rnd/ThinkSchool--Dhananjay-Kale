# Day 2 — Domain Unit Tests (Quote and Collection)

Unit tests for the `Quote` entity (`Day2/QuotesApi/Models/Quote.cs`) and the
`Collection` aggregate (`Day2/QuotesApi/Models/Collection.cs`), written with
**xUnit** and **FluentAssertions** on **.NET 10**.

The tests create the domain objects directly (`Quote.Create(...)`, `new Collection(...)`). They use no
DbContext, database, web host or shared fixture. Each test builds its own instance,
so the tests do not depend on each other or on the order they run in.

## Quote invariants covered (`QuoteTests.cs`)

| Rule | Test |
|------|------|
| Valid input returns `Success` holding the Quote | `Create_WithValidInput_ReturnsSuccessWithQuote` |
| No public constructor; `Create` is the only entry point | `Quote_HasNoPublicConstructor_SoCreateIsTheOnlyEntryPoint` |
| Null / empty / whitespace author rejected | `Create_WithMissingOrWhitespaceAuthor_ReturnsAuthorRequiredError` |
| Author length 1 and 200 accepted | `Create_WithAuthorAtLengthBoundary_Succeeds` |
| Author length 201 rejected | `Create_WithAuthorOf201Characters_ReturnsAuthorLengthError` |
| Null / empty / whitespace text rejected | `Create_WithMissingOrWhitespaceText_ReturnsTextRequiredError` |
| Text length 1 and 1000 accepted | `Create_WithTextAtLengthBoundary_Succeeds` |
| Text length 1001 rejected | `Create_WithTextOf1001Characters_ReturnsTextLengthError` |
| Invalid input returns `Failure` and no Quote | `Create_WhenInvalid_ProducesNoQuote` |
| Text setter is private (EF Core only) | `Text_HasNoPublicOrInternalSetter` |
| Only `UpdateAuthor` and `Delete` mutate a Quote | `Quote_ExposesNoPublicOperationThatTakesNewText` |
| `UpdateAuthor` never touches Text | `UpdateAuthor_WithValidAuthor_ChangesAuthorAndLeavesTextUnchanged` |
| Invalid `UpdateAuthor` throws and keeps the old author | `UpdateAuthor_WithBlankAuthor_ThrowsAndKeepsOriginalAuthor`, `UpdateAuthor_WithAuthorOf201Characters_ThrowsAndKeepsOriginalAuthor` |
| `Delete` sets `IsDeleted` and keeps the data | `Delete_SetsIsDeletedAndKeepsData` |
| Deleting twice is harmless | `Delete_CalledTwice_StaysDeletedWithoutError` |

The API-level checks (domain errors mapped to 400, soft-deleted rows kept in the database
but hidden from reads, Text unchanged by `PUT`) are in `Day2/QuotesApi.Tests/QuoteEndpointTests.cs`.

## Collection invariants covered (`CollectionTests.cs`)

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

## Latest result (Release, .NET 10, 2026-12-20)

```text
Total tests: 31
     Passed: 31
 Total time: 3.7280 Seconds
```

25 Quote tests (including theory cases) and 6 Collection tests. Nearly every test
finishes in under 7 ms. The first test in the run takes about 640 ms because it pays
the one-time cost of JIT compilation and loading FluentAssertions, and the reflection
test `Quote_ExposesNoPublicOperationThatTakesNewText` takes about 50 ms. The
"Total time" covers the whole `dotnet test` session (VSTest host startup, discovery
and reporting), not just the tests themselves.

## Build warning

The build succeeds with warning **NU1903**: `Microsoft.OpenApi` 2.0.0 has a known
high-severity vulnerability (GHSA-v5pm-xwqc-g5wc). The package comes into this project
through the reference to `QuotesApi`, which depends on `Microsoft.AspNetCore.OpenApi`.
It does not affect these tests. Upgrading the dependency is a production change and is
outside the scope of this task, so it is left unchanged here.
