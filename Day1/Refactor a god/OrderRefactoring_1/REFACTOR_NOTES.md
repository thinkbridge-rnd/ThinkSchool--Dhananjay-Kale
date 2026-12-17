# REFACTOR_NOTES.md

"Original" means `Reference/OrderController.original.cs.txt`, the preserved AI-generated controller. Line numbers refer to that file.

| Mentor requirement | Where to find it |
|---|---|
| Original AI prompt | [Initial_Prompt.md](Initial_Prompt.md) (see [Provenance](#provenance)) |
| Preserved legacy implementation | [Reference/OrderController.original.cs.txt](Reference/OrderController.original.cs.txt) |
| Code smell analysis | [Code Smells](#code-smells) |
| Before-and-after regression tests | [Evidence/BeforeAfterRegressionResults.md](Evidence/BeforeAfterRegressionResults.md) |
| Focused services | [Architecture](#architecture) |
| Concurrency protection | [Evidence/ConcurrencyTestResults.md](Evidence/ConcurrencyTestResults.md) |
| Transaction rollback | [Evidence/TransactionRollbackResults.md](Evidence/TransactionRollbackResults.md) |
| Database cancellation | [Evidence/DatabaseCancellationResults.md](Evidence/DatabaseCancellationResults.md) |
| CI execution | [Evidence/CITestResults.md](Evidence/CITestResults.md) |

# Provenance

- **Prompt:** `Initial_Prompt.md` is unchanged since its first commit, `837db7d`. Whether it is word for word the prompt that was typed cannot be verified from the repository.
- **Original controller:** also unchanged since `837db7d`. Git cannot show whether it was edited before that.
- **Isolation:** the API project never compiles the original. Only the test project does, for the regression tests.
- **Size:** the prompt asked for about 300 lines. The generated file has 554, of which the `CreateOrder` action is 448 (105-552).

# Original Architecture and Problems

```text
HTTP -> OrderController (validation, queries, pricing, stock, credit, saving, response) -> DbContext -> SQLite
```

One action did everything, saved in several separate steps and hid database errors.

# Code Smells

Tests named `Defect_...` and `Missing_...` are in `RegressionTests/OrderRegressionTests.cs`. They fail on the original and pass on the refactored version.

## 1. God Method

- **Original:** one 448-line action (105-552) validated input, loaded data, priced the order, updated stock and credit, saved and built the response.
- **Problem:** unrelated rules share one scope and its variables.
- **Production consequence:** a change to one rule can break another, and reviews miss it.
- **Solution:** a thin controller, a coordinating service and one component per responsibility.
- **New location:** `Controllers/OrderController.cs`, `Services/`, `Repositories/`.
- **Test:** each component has its own unit test class in `UnitTests/`.

## 2. Single Responsibility Violation

- **Original:** validation (123-148), customer rules (170-196), stock (228-325), pricing (345-399), credit (401) and persistence (435-484) in one class. The first refactoring moved most of this into one `OrderService` method, which kept the problem.
- **Problem:** the class changes for many unrelated reasons.
- **Production consequence:** a tax change requires retesting the whole order process.
- **Solution:** separate validator, credit, inventory and pricing components.
- **New location:** `OrderRequestValidator`, `CustomerCreditService`, `InventoryService`, `OrderPricingCalculator`.
- **Test:** `OrderRequestValidatorTests`, `CustomerCreditServiceTests`, `InventoryServiceTests`, `OrderPricingCalculatorTests`. None needs a database or a mock.

## 3. Controller Coupled to EF Core

- **Original:** the controller used `ApplicationDbContext` directly (94, 154, 248, 437).
- **Problem:** business rules cannot run without a database and an HTTP controller.
- **Production consequence:** rules stay untested, and a storage change means rewriting the controller.
- **Solution:** data access behind an injected interface.
- **New location:** `IOrderRepository`, `OrderRepository`, registered in `Program.cs`.
- **Test:** `OrderServiceTests` runs the workflow with a mocked `IOrderRepository`.

## 4. Empty Catch Blocks and Swallowed Exceptions

- **Original:** four `catch { }` blocks: customer lookup (157), product lookup (251), order save (440) and stock save (474).
- **Problem:** failures are neither handled nor logged.
- **Production consequence:** a database outage is reported as "Customer was not found", so nobody is alerted.
- **Solution:** catch only expected order exceptions; `UseExceptionHandler` logs the rest and returns a safe 500.
- **New location:** `Exceptions/OrderExceptions.cs`, `OrderController`, `Program.cs`.
- **Test:** `Defect_DatabaseErrorDuringCustomerLookup_IsServerError`, `PostOrder_UnexpectedException_ReturnsSafeProblemDetails`.

## 5. Synchronous Database Calls in an Async Action

- **Original:** `FirstOrDefault` and `SaveChanges` inside `async Task<object>`, without any `await` (154, 248, 438, 472, 484).
- **Problem:** the request thread is blocked during database work.
- **Production consequence:** the thread pool can run out under load.
- **Solution:** asynchronous EF Core methods.
- **New location:** `Repositories/OrderRepository.cs`.
- **Test:** no test checks this by name, but eight test cases depend on it. They failed when the save and the product query were made synchronous in a scratch copy: four in `DatabaseCancellationTests`, two in `ConcurrencyTests` (`RepeatedConflicts_...`), `RepositoryMethods_CancelledToken_StopDatabaseWork` and `Missing_ClientCancelsBeforeSave_SavesNothing`.

## 6. No Cancellation Token

- **Original:** the action had no `CancellationToken` (106).
- **Problem:** the server cannot learn that the client has gone.
- **Production consequence:** abandoned requests still create orders, and a client that tries again orders twice.
- **Solution:** pass the request token through every layer into EF Core.
- **New location:** `OrderController`, `OrderService`, `OrderRepository`.
- **Test:** `Missing_ClientCancelsBeforeSave_SavesNothing`, `DatabaseCancellationTests`.

## 7. Untyped Responses

- **Original:** the action returned `object` (106) built from anonymous types (525).
- **Problem:** neither the compiler nor Swagger knows the contract.
- **Production consequence:** a renamed field breaks clients without warning.
- **Solution:** response DTOs and `ActionResult<CreateOrderResponse>`.
- **New location:** `DTOs/`.
- **Test:** `PostOrder_ValidRequest_ReturnsOkAndPersistsOrder` reads the typed response.

## 8. Inconsistent Error Bodies

- **Original:** some failures returned an `errors` list (146, 303), others a `message` (163, 172).
- **Problem:** clients must handle two shapes for one kind of failure.
- **Production consequence:** error messages are lost in clients that know only one shape.
- **Solution:** one `ErrorResponse` for all order failures.
- **New location:** `DTOs/ErrorResponse.cs`, `OrderController`.
- **Test:** `AssertErrorAsync` in `OrderApiTests` checks the shape for every tested 400 and 404. `RepeatedConflicts_AreRetriedThenReturnConflict` checks it for 409.

## 9. Magic Numbers and Hardcoded Rules

- **Original:** tax, shipping, coupon, limit and address values were literals in the method (201, 210, 336, 349-361, 381, 385-395).
- **Problem:** the meaning of a value must be guessed.
- **Production consequence:** a rate is changed in one place and forgotten in another.
- **Solution:** named constants next to the rule that uses them.
- **New location:** `OrderPricingCalculator`, `OrderRequestValidator`.
- **Test:** `OrderPricingCalculatorTests` and `OrderRequestValidatorTests` check the values at their limits.

## 10. One Product Query per Line (N+1)

- **Original:** products were queried inside three loops (248, 313, 455), so each line cost three queries.
- **Problem:** the number of queries grows with the order.
- **Production consequence:** large orders are slow and load the database.
- **Solution:** load all products in one query.
- **New location:** `OrderRepository.GetProductsByIdsAsync`.
- **Test:** `Defect_ProductQueries_DoNotGrowWithOrderLines`. The original ran 3 queries for one line and 6 for two.

## 11. Duplicated Stock Check

- **Original:** the stock check was written twice (272, 317), and each line was checked on its own.
- **Problem:** both copies must be kept the same, and neither sees the total per product.
- **Production consequence:** two lines of 6 units are accepted when only 10 exist.
- **Solution:** combine lines per product and check once. The sum is a `long`, so it cannot overflow.
- **New location:** `InventoryService.CombineLines`, `InventoryService.CreateOrderItems`.
- **Test:** `Defect_DuplicateLinesTogetherAboveStock_AreRejected`, `CombineLines_DuplicateProducts_AreAddedWithoutOverflow`.

## 12. Off-by-One Stock Check

- **Original:** `line.Quantity > product.StockQuantity + 1` (272, 317). Negative stock was then reset to 0 (463).
- **Problem:** the comparison allows one unit too many, and the reset hides it.
- **Production consequence:** the shop sells a unit it does not have.
- **Solution:** compare with the real stock.
- **New location:** `InventoryService.CreateOrderItems`.
- **Test:** `Defect_OneMoreThanStock_IsRejected`, `CreateOrderItems_OneMoreThanStock_Throws`.

## 13. Poor Null Handling

- **Original:** `request.ShippingAddress!.Trim()` (199) and null entries in `Items` (230) had no null checks. `customer.Email.Trim()` (180) had none either, but it cannot fail with this schema, because the `Email` column is `NOT NULL`.
- **Problem:** invalid input becomes a `NullReferenceException`.
- **Production consequence:** client mistakes return 500 and look like server failures.
- **Solution:** validate before use.
- **New location:** `OrderRequestValidator`, `CustomerCreditService.EnsureCanOrder`.
- **Test:** `Defect_MissingShippingAddress_IsBadRequest`, `Defect_NullOrderLine_IsBadRequest`. `EnsureCanOrder_MissingEmail_Throws` covers the email check, which is only a precaution for null.

## 14. Missing Transaction Boundary

- **Original:** the order (438), each product (472) and the balance (484) were saved separately.
- **Problem:** the steps can succeed and fail independently.
- **Production consequence:** an order exists although its stock and credit were never updated.
- **Solution:** one `SaveChangesAsync`, which EF Core runs in one transaction.
- **New location:** `OrderRepository.SaveOrderAsync`.
- **Test:** `TransactionRollbackTests` proves the rollback. `Defect_StockUpdateFails_SavesNothing` only shows the original's partial save: the refactored version writes stock before the order, so that test passes even without a transaction.

## 15. Missing Concurrency Protection

- **Original:** stock and balance were read (154, 248), checked, and later overwritten (460, 480). Nothing detected a change in between.
- **Problem:** two requests can pass the same check with the same old values.
- **Production consequence:** the last unit is sold twice, and credit is spent twice but charged once.
- **Solution:** concurrency tokens, with a retry that repeats every check.
- **New location:** `ApplicationDbContext.OnModelCreating`, `OrderRepository.SaveOrderAsync`, `OrderService.CreateOrderAsync`.
- **Test:** `Defect_TwoOrdersForLastUnit_SellItOnce`, `Defect_TwoOrdersForSameCredit_SpendItOnce`, `ConcurrencyTests`.

## 16. Flag-Driven Control Flow

- **Original:** `hasProblem`, `resultCode` and `errors` were declared at the top and changed throughout the method (110-121).
- **Problem:** the reader must track changing state over hundreds of lines.
- **Production consequence:** a forgotten flag check lets an invalid order continue.
- **Solution:** stop at the first failure with a specific exception.
- **New location:** the `throw` statements in the `Services/` components.
- **Test:** the rejection tests in `UnitTests/` check the exact exception type and message.

## 17. Server-Local Timestamps

- **Original:** `DateTime.Now` was stored as the order time (108, 417).
- **Problem:** the value depends on the server's time zone.
- **Production consequence:** orders from different servers sort incorrectly.
- **Solution:** store UTC.
- **New location:** `OrderService.CreateOrder`.
- **Test:** `CreateOrderAsync_ValidRequest_ReturnsSuccess` checks `DateTimeKind.Utc`.

# API Behavior Changes

These are deliberate contract changes, not bug fixes.

| Area | Original | Refactored |
|---|---|---|
| Unknown product | 400 | 404 |
| Several invalid inputs | `errors` list | Only the first error, in `message` |
| Customer name field | `customer` | `customerName`; `customerId` was added |
| Repeated product lines | Separate order items | Merged into one item |
| `createdOn` | Server local time | UTC |
| Credit error | Included `availableCredit` | Message only. The success response has an `availableCredit` field, but it is never set. |
| Unexpected exception | Partly swallowed | Logged, then 500 ProblemDetails without details |
| Repeated conflicts with other orders | Not detected | 409 `ErrorResponse`; the client may try again |

# Architecture

```text
OrderController -> OrderService (coordinates and retries)
                     |- OrderRequestValidator
                     |- CustomerCreditService
                     |- InventoryService
                     |- OrderPricingCalculator
                     |- OrderRepository -> ApplicationDbContext -> SQLite
```

| Class | Its one responsibility |
|---|---|
| `OrderController` | HTTP: maps results and order exceptions to 200, 400, 404 and 409 |
| `OrderService` | The order of the steps, and retrying after a conflict. It contains no pricing, stock or credit rules. |
| `OrderRequestValidator` | Checks the request without database data |
| `CustomerCreditService` | Whether a customer may order, and charging the available credit |
| `InventoryService` | Combines lines, checks products and stock, reserves stock |
| `OrderPricingCalculator` | Amount limits, coupons, tax, shipping and total |
| `OrderResponseMapper` | Converts a saved order into the response. Static, because it has no dependencies or rules. |
| `OrderRepository` | EF Core queries and the atomic save. Translates EF Core's conflict exception. |
| `ApplicationDbContext` | Tables and concurrency tokens |

All services and the repository are injected through interfaces and registered as scoped in `Program.cs`.

# Concurrency Strategy

`Product.StockQuantity` and `Customer.CurrentBalance` are EF Core concurrency tokens. Every order changes both, so each `UPDATE` includes the value that was read:

```sql
UPDATE "Products" SET "StockQuantity" = @new WHERE "Id" = @id AND "StockQuantity" = @read
```

1. If another order changed the value first, no row matches. EF Core rolls back and reports a conflict.
2. The repository forgets the loaded data.
3. `OrderService` repeats the whole attempt, so stock, credit and `WELCOME` eligibility are checked with current data. The loser normally gets the usual 400.
4. After three conflicting attempts the API returns 409.

**Why not only a conditional update** such as `WHERE StockQuantity >= @quantity`? It would protect stock and credit, but two simultaneous orders could still both use the `WELCOME` coupon, which depends on the balance that was read.

**Migration:** `AddOrderConcurrencyTokens` is empty because tokens do not change tables. It keeps the EF Core model snapshot current.

# Transaction Strategy

One `SaveChangesAsync` writes stock, balance, order and order items. EF Core wraps it in one transaction, so an explicit transaction would add code without adding safety. Reads happen before the transaction; the tokens detect changes made in between.

# Cancellation Strategy

ASP.NET Core's request token is passed through the controller and service to every EF Core call. If it is cancelled while saving, EF Core stops before the next statement and the transaction rolls back. ASP.NET Core records status 499.

# Test and Build Results

Run locally on 2026-12-17 with .NET SDK 10.0.405, from `Day1/Refactor a god`:

```powershell
dotnet build .\OrderRefactoring_1\OrderRefactoring_1.csproj --configuration Release
dotnet test .\OrderRefactoring_1.Tests\OrderRefactoring_1.Tests.csproj --configuration Release
```

| Tests | Passed |
|---|---|
| Unit: `OrderRequestValidatorTests` | 16 |
| Unit: `OrderPricingCalculatorTests` | 16 |
| Unit: `OrderServiceTests` | 10 |
| Unit: `CustomerCreditServiceTests` | 7 |
| Unit: `InventoryServiceTests` | 7 |
| Integration: `OrderApiTests` | 14 |
| Integration: `ConcurrencyTests` | 8 |
| Integration: `DatabaseCancellationTests` | 6 |
| Integration: `DevelopmentStartupTests` | 2 |
| Integration: `OrderRepositoryTests` | 1 |
| Integration: `TransactionRollbackTests` | 1 |
| Regression: `OrderRegressionTests` | 13 |
| **Total** | **101** (0 failed, 0 skipped) |

The same 13 regression tests on the original: 3 passed, 10 failed.

**Databases:** `OrderApiTests`, `DevelopmentStartupTests` and `OrderRepositoryTests` use in-memory SQLite. The concurrency, rollback, cancellation and regression tests use a temporary SQLite file for each database, with a separate connection for each request. EF Core InMemory is not used.

**Build:** succeeded with 0 errors and 6 warning lines. They repeat three package advisories; there are no compiler warnings.

**CI:** see [Evidence/CITestResults.md](Evidence/CITestResults.md).

# Known Limitations

- **Retries:** there is no delay between attempts. Under heavy competition some orders get 409 although stock remains. Stock is never oversold.
- **One writer at a time:** SQLite locks the whole database for writing. A writer that waits longer than the timeout (30 seconds by default) gets 500, not 409.
- **Balances edited by hand:** SQLite stores decimals as text. EF Core writes `100.0`; if someone stores `100` with another tool, the token never matches and that customer's orders always return 409. Use the `100.0` format for manual changes.
- **Other changes during an order:** only stock and balance are tokens. If a product's price or availability, or a customer's credit limit or active status, changes after it was read, the order is still saved using the old value.
- **Amounts are not rounded:** discount and tax are stored with all their decimal places, as in the original. In a scratch test, two orders at a price of 33.33 with `SAVE5` left a balance of 232.72586. Rounding needs a business decision (per line or per order).
- **Running SQLite statements** are not interrupted by cancellation. Cancelling after the commit does not undo the order.
- **Duplicate submissions:** there is no idempotency key, so sending the same order twice creates two orders.
- **Package advisories** are not resolved: `SQLitePCLRaw.lib.e_sqlite3` 2.1.11 (high), `System.Security.Cryptography.Pkcs` 9.0.0 (high and moderate).
