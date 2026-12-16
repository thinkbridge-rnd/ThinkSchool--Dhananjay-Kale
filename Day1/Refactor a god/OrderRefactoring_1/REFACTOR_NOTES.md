# REFACTOR_NOTES.md

"Original" means `Reference/OrderController.original.cs.txt`, the preserved AI-generated controller. Line numbers refer to that file. It is kept unchanged as `.txt`, so it is never compiled.

**Size:** the prompt asked for about 300 lines. The generated file has 554 lines: the `CreateOrder` action is 448 lines (105-552), and entities, DTOs and the DbContext fill most of the rest. It was not shortened, because the original must stay as generated.

# Code Smells

## 1. God Method

- **Original problem:** One 448-line action (105-552) validated input, loaded data, priced the order, updated stock and credit, saved and built the response.
- **Consequence:** The method was hard to read, and changing one step risked breaking another.
- **Intended correction:** Split the work into controller, service and repository.
- **Implementation:** `Controllers/OrderController.cs`, `Services/OrderService.cs`, `Repositories/OrderRepository.cs`.

## 2. Controller Coupled to EF Core

- **Original problem:** The controller used `ApplicationDbContext` directly (94, 154, 248, 437).
- **Consequence:** Business rules could not be unit tested without a database and an HTTP controller.
- **Intended correction:** Put data access behind an interface and inject it.
- **Implementation:** `IOrderRepository` and `IOrderService`, registered as scoped in `Program.cs`. The unit tests mock `IOrderRepository`.

## 3. Empty Catch Blocks

- **Original problem:** Four `catch { }` blocks: customer lookup (157), product lookup (251), order save (440) and stock save (474).
- **Consequence:** Failures were hidden. A database error looked like "Customer was not found", and a failed stock update was ignored.
- **Intended correction:** Catch only expected failures and log everything else.
- **Implementation:** `OrderController` catches only `OrderException` types from `Exceptions/OrderExceptions.cs`. `UseExceptionHandler` in `Program.cs` logs anything else and returns a safe 500.

## 4. Synchronous EF Core Calls in an Async Action

- **Original problem:** `FirstOrDefault` and `SaveChanges` ran inside `async Task<object>`, with no `await` anywhere.
- **Consequence:** Request threads were blocked during database work, which limits scalability.
- **Intended correction:** Use asynchronous EF Core methods end to end.
- **Implementation:** `FirstOrDefaultAsync`, `ToListAsync` and `SaveChangesAsync` in `OrderRepository`.

## 5. No Cancellation Support

- **Original problem:** The action had no `CancellationToken` at all (106).
- **Consequence:** Database work continued after the client disconnected.
- **Intended correction:** Pass the request token through every layer.
- **Implementation:** `OrderController.CreateOrder`, `OrderService.CreateOrderAsync` and all three `OrderRepository` methods.

## 6. Untyped Responses

- **Original problem:** The action returned `object` (106) built from anonymous types (525).
- **Consequence:** The contract was invisible to the compiler and to Swagger, so it could change unnoticed.
- **Intended correction:** Return dedicated DTOs.
- **Implementation:** `ActionResult<CreateOrderResponse>`, `OrderItemResponse` and `ErrorResponse` in `DTOs/`.

## 7. Inconsistent Error Bodies

- **Original problem:** Some failures returned an `errors` list (146, 303) and others a single `message` (163, 172).
- **Consequence:** Clients had to handle two shapes for the same kind of failure.
- **Intended correction:** Use one shape for all order failures.
- **Implementation:** Every order failure returns `ErrorResponse`. Malformed JSON and unexpected errors use the framework's ProblemDetails.

## 8. Magic Numbers

- **Original problem:** Tax, shipping, coupon, limit and address-length values were literals in the method (201, 336, 351, 381, 385).
- **Consequence:** The rules were hard to find and easy to change inconsistently.
- **Intended correction:** Use named constants.
- **Implementation:** The constants at the top of `OrderService`, such as `TaxRate`, `Save10Rate` and `MaximumAddressLength`. Coupon code names are still literals in the `switch`.

## 9. One Product Query per Line

- **Original problem:** Products were queried inside three loops (248, 313, 455), so each order line cost three queries.
- **Consequence:** Response time grew with the number of lines.
- **Intended correction:** Load all the products in one query.
- **Implementation:** `OrderRepository.GetProductsByIdsAsync`, using `Where` and `Contains`.

## 10. Duplicated Stock Check

- **Original problem:** The same stock check was written twice (272, 317), and each line was checked on its own.
- **Consequence:** Both copies carried the same bug. Two lines for one product could each pass while their total exceeded the stock.
- **Intended correction:** Combine lines per product and check once.
- **Implementation:** The `GroupBy` in `OrderService.CreateOrderAsync`. It sums as `long`, so large quantities cannot overflow.

## 11. Off-by-One Bug

- **Original problem:** The check was `line.Quantity > product.StockQuantity + 1` (272, 317).
- **Consequence:** A customer could buy one unit more than existed. Negative stock was then reset to 0 (463), hiding the oversell.
- **Intended correction:** Compare with the real stock.
- **Implementation:** `line.Quantity > product.StockQuantity` in `OrderService`.

## 12. Null Dereference Bugs

- **Original problem:** `request.ShippingAddress!.Trim()` (199), `customer.Email.Trim()` (180) and null entries in `Items` (230) had no null checks.
- **Consequence:** Bad client input caused a 500 instead of a 400.
- **Intended correction:** Validate before use.
- **Implementation:** The `IsNullOrWhiteSpace` and `x == null` checks in `OrderService`.

## 13. Non-Atomic Saves

- **Original problem:** The order (438), each product (472) and the customer balance (484) were saved separately.
- **Consequence:** A partial failure could leave an order without its stock or balance update.
- **Intended correction:** Save everything together.
- **Implementation:** One `SaveChangesAsync` in `OrderRepository.SaveOrderAsync`, which EF Core runs in a transaction.

## 14. Flag-Driven Control Flow

- **Original problem:** `hasProblem`, `resultCode` and `errors` were declared at the top and changed throughout the method (110-121).
- **Consequence:** The reader had to track mutable state across hundreds of lines.
- **Intended correction:** Stop at the first failure with a specific exception.
- **Implementation:** The `throw` statements in `OrderService`.

## 15. Server-Local Timestamps

- **Original problem:** `DateTime.Now` was stored as the order time (108, 417).
- **Consequence:** Values depended on the server's time zone.
- **Intended correction:** Store UTC.
- **Implementation:** `DateTime.UtcNow` in `OrderService`.

# API Behavior Changes

| Area | Original | Refactored |
|---|---|---|
| Unknown product | 400 | 404 |
| Several invalid inputs | `errors` list | Only the first error, in `message` |
| Customer name field | `customer` | `customerName`; `customerId` was added |
| Repeated product lines | Separate order items | Merged into one item |
| `createdOn` | Server local time | UTC |
| Credit error | Included `availableCredit` | Message only. The success response has an `availableCredit` field, but it is never set. |
| Unexpected exception | Partly swallowed | Logged, then 500 ProblemDetails without details |

`InvalidOperationException`, `ArgumentException` and `KeyNotFoundException` are no longer mapped to 400 or 404. Frameworks throw them too, and their messages reached clients.

# Architecture

```text
HTTP -> OrderController -> IOrderService -> IOrderRepository -> ApplicationDbContext -> SQLite
```

- **Controller:** HTTP only. Maps `OrderNotFoundException` to 404 and other `OrderException` types to 400.
- **Service:** validation, pricing, stock and credit rules. It has no HTTP types.
- **Repository:** asynchronous EF Core access.
- **Data:** `ApplicationDbContext` declares the four `DbSet`s. It has no custom entity configuration; the schema comes from EF Core conventions and `Migrations/`.
- **Development startup:** `Program.cs` applies migrations and then runs `Tests/SeedData.cs`, which adds rows only to empty tables. Restarting keeps balances and stock, so repeated manual orders use up the seeded credit. Delete `orders.db` to start again.

## Test Coverage and Validation Results

### A. Unit tests

File: `OrderRefactoring_1.Tests/UnitTests/OrderServiceTests.cs`. The repository is mocked.

| Test | Verifies | Expected | Actual |
|---|---|---|---|
| `CreateOrderAsync_ValidRequest_ReturnsSuccess` | Totals and a single save | Grand total 118000, saved once | PASS |
| `CreateOrderAsync_QuantityExceedsStock_ThrowsException` | 11 requested, 10 in stock, enough credit | `OrderRuleException` with the stock message, no save | PASS |
| `CreateOrderAsync_InsufficientCredit_ThrowsException` | Total above available credit | `OrderRuleException` with the credit message, no save | PASS |
| `CreateOrderAsync_Coupon_AppliesExpectedDiscount` (4 cases) | `SAVE10`, `save5`, `WELCOME`, unknown code | Discounts 10000, 5000, 100, 0 | PASS (4) |
| `CreateOrderAsync_ForwardsCallerTokenToEveryRepositoryCall` | The exact token reaches all three repository calls | Each called once with that token | PASS |

### B. Integration tests

Folder: `OrderRefactoring_1.Tests/IntegrationTests/`. `OrderApiFactory` uses `WebApplicationFactory` and gives each test its own in-memory SQLite database, built from the real migrations.

`OrderApiTests.cs`, all sending `POST /api/orders`:

| Test | Verifies | Expected | Actual |
|---|---|---|---|
| `PostOrder_ValidRequest_ReturnsOkAndPersistsOrder` | Response and saved data | 200; order saved, stock 8, balance 2360 | PASS |
| `PostOrder_OneMoreThanStock_ReturnsBadRequestAndSavesNothing` | Off-by-one regression | 400, nothing saved | PASS |
| `PostOrder_UnknownCustomer_ReturnsNotFound` | Unknown customer | 404 | PASS |
| `PostOrder_UnknownProduct_ReturnsNotFound` | Unknown product | 404, nothing saved | PASS |
| `PostOrder_InsufficientCredit_ReturnsBadRequestAndSavesNothing` | Credit rule | 400, nothing saved | PASS |
| `PostOrder_MissingShippingAddress_ReturnsBadRequest` | Null address regression | 400 | PASS |
| `PostOrder_NullOrderLine_ReturnsBadRequest` | Null line regression | 400 | PASS |
| `PostOrder_DuplicateLinesOverflowInt_ReturnsBadRequest` | Combined quantity above the `int` range | 400, nothing saved | PASS |
| `PostOrder_DatabaseFailure_ReturnsProblemDetailsWithoutInternals` | `DbUpdateException` | 500 ProblemDetails, no details | PASS |
| `PostOrder_UnexpectedException_ReturnsSafeProblemDetails` (4 cases) | `InvalidOperationException` in Testing and Development; `ArgumentException` and `KeyNotFoundException` in Testing | 500 ProblemDetails without message, type or stack trace | PASS (4) |
| `PostOrder_ClientCancels_CancelsEveryRepositoryToken` | Client cancels during the save | All three repository tokens are cancelled | PASS |

Other files:

| Test | Verifies | Expected | Actual |
|---|---|---|---|
| `OrderRepositoryTests.RepositoryMethods_CancelledToken_StopDatabaseWork` | The real EF Core repository uses its token | All three methods throw `OperationCanceledException` | PASS |
| `DevelopmentStartupTests.Startup_EmptyDatabase_AppliesMigrationsAndSeeds` | Development start on an empty database | No pending migrations, one customer, one product | PASS |
| `DevelopmentStartupTests.Startup_Again_KeepsExistingDataAndAddsNoDuplicates` | Second start on the same database | Balance, credit limit and stock kept, no duplicates | PASS |

**What the cancellation tests prove:** the HTTP test uses a fake repository, so it proves forwarding from the request through the controller and service. The repository test covers the last step, into EF Core. Together they cover the whole chain, but not in a single test.

**Do the tests detect defects?** Eleven defects were added one at a time to scratch copies, and at least one test failed for each:

- the token dropped at each of seven places (controller, three service calls, three repository calls)
- migration removed
- seed resetting the balance
- controller catching every exception
- the off-by-one bug restored

### C. Regression tests against the original controller

In a separate scratch copy, the original controller replaced the refactored one, with only a DbContext registration added. The seven integration tests that existed then were run. Six of the seven failed. These results are not part of the totals in section D.

| Test | Result on the original | Reason |
|---|---|---|
| Valid order | Failed | Response shape differs; not a bug |
| Quantity exceeding stock | Failed: 200, expected 400 | Off-by-one bug |
| Unknown customer | Passed | Same behavior |
| Missing shipping address | Failed: 500, expected 400 | Null dereference |
| Null order line | Failed: 500, expected 400 | Null dereference |
| Duplicate-line overflow | Failed | Error shape differs; not a bug |
| Database failure | Failed | The original does not use the mocked repository |

Three failures therefore show original bugs; the other three only show design differences. The tests added later were not run against the original.

### D. Final test summary

Run locally on 2026-12-16 from `Day1/Refactor a god`:

```powershell
dotnet build .\OrderRefactoring_1\OrderRefactoring_1.csproj --configuration Release
dotnet test .\OrderRefactoring_1.Tests\OrderRefactoring_1.Tests.csproj --configuration Release
```

| Result | Count |
|---|---|
| Unit tests passed | 8 (5 methods) |
| Integration tests passed | 17 (14 methods) |
| **Total** | **25 (19 methods)** |
| Failed | 0 |
| Skipped | 0 |

Build: succeeded, 0 errors, 6 warning lines. They repeat three advisories from package dependencies; there are no compiler warnings:

- `SQLitePCLRaw.lib.e_sqlite3` 2.1.11, high (NU1903), through EF Core Sqlite
- `System.Security.Cryptography.Pkcs` 9.0.0, high (NU1903) and moderate (NU1902), through EF Core Design

Clean-database check: the built application was started twice in Development, with `ConnectionStrings__DefaultConnection` pointing to a new file. The first start created the schema and seed data, and an order returned 200. After the second start the balance was still 118000 and the stock 8.

### E. Requirement compliance checklist

| # | Requirement | Status | Evidence |
|---|---|---|---|
| 1 | Original generated and preserved | PASS | `Reference/OrderController.original.cs.txt` is unchanged since its first commit, `837db7d`. Git cannot show whether it was edited before that. |
| 2 | Approximately 300 lines | PARTIAL | 554 lines; see "Size" above |
| 3 | One giant POST `/api/orders` action | PASS | Original 91, 105-552 |
| 4 | Mixed logic, EF, validation and HTTP | PASS | Original 123, 154, 345, 525 |
| 5 | Four empty catch blocks | PASS | Original 157, 251, 440, 474 |
| 6 | Synchronous EF in an async action | PASS | Original 154, 438, 472, 484 |
| 7 | Returns `object` | PASS | Original 106 |
| 8 | Off-by-one bug | PASS | Original 272, 317 |
| 9 | Null-dereference bug | PASS | Original 180, 199, 230 |
| 10 | Initial prompt saved | PASS | `Initial_Prompt.md` |
| 11 | At least 10 distinct smells | PASS | 15 above |
| 12 | Problem, consequence and fix for each | PASS | Every smell above |
| 13 | Controller/Service/Repository separation | PASS | `Controllers/`, `Services/`, `Repositories/` |
| 14 | Dependency injection | PASS | `Program.cs` |
| 15 | Specific or centralized exception handling | PASS | `Exceptions/OrderExceptions.cs`, `UseExceptionHandler`, `PostOrder_UnexpectedException_ReturnsSafeProblemDetails` |
| 16 | Async end to end | PASS | `Repositories/OrderRepository.cs` |
| 17 | `CancellationToken` support | PASS | The three cancellation tests in sections A and B |
| 18 | Typed response shape | PASS | `DTOs/CreateOrderResponse.cs`, `DTOs/ErrorResponse.cs` |
| 19 | At least three meaningful unit tests | PASS | Section A |
| 20 | At least one `WebApplicationFactory` test | PASS | Section B |
| 21 | Integration tests detect original defects | PASS | Section C |
| 22 | CI workflow covers Day 1 | PASS | `.github/workflows/dotnet.yml` builds and tests both projects on pushes and pull requests to `practice` |
| 23 | Green CI evidence | NOT VERIFIED | This version has not been pushed. Earlier green runs tested older code. |

# Known Limitations

- Stock and balance have no concurrency token, so two simultaneous orders could both pass the checks.
- `Controller/LegacyOrders.cs` is an older, fully commented-out copy of the original. It is not used.
- The package advisories in section D are not resolved.
