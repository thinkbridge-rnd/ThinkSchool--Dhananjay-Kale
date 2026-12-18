# REFACTOR_NOTES.md

These notes cover the Piece 4 refactoring that this project started from, the discount Strategy Pattern, and the testing work. The original controller is kept in `Reference/OrderController.original.cs.txt`.

## 1. Problems in the original controller

| Problem | Consequence | Fix |
|---|---|---|
| One method handled the whole order in the controller | Hard to read, reuse or change safely | Controller, Service and Repository layers |
| Business logic used EF Core directly | Hard to unit test | `IOrderRepository` and `OrderRepository` |
| Validation was scattered and repeated | Rules could drift apart | Request checks at the start of `OrderService` |
| Empty `catch` blocks | Failures were hidden | Removed; the controller maps expected exceptions to 400 or 404 |
| Synchronous EF Core calls with no cancellation | Blocked threads and wasted work | Async calls with `CancellationToken` |
| Hardcoded tax, shipping and limits | Business values were hard to find | Named constants in `OrderService` |
| Anonymous response object | Unclear API contract | Request and response DTOs |
| One product query per item | Extra database calls | One query for all products |
| Stock check allowed one extra unit | Overselling | Compares with the exact stock |
| Possible null email or address | `NullReferenceException` | Null-safe checks |
| Coupon `if / else if` chain | Each new coupon changed the order method | Strategy Pattern (section 2) |

**Flow:** `OrderController` -> `IOrderService` / `OrderService` -> `IOrderRepository` / `OrderRepository` -> `ApplicationDbContext` -> SQLite

## 2. Discount Strategy Pattern

Each coupon rule is its own class, so rules can be added or tested without touching the others.

- **`IDiscountStrategy`** is the shared contract: the `CouponCode` a rule handles, and `CalculateDiscount(subTotal, customerCurrentBalance)`.
- **`Save10DiscountStrategy`** gives 10% of the subtotal.
- **`Save5DiscountStrategy`** gives 5% of the subtotal.
- **`WelcomeDiscountStrategy`** gives a flat 100 when the customer's balance is 0, otherwise nothing.
- **`OrderService`** finds the strategy that matches the coupon, ignoring case and surrounding spaces. An unknown coupon gives no discount and a note in the response message. The result is always kept between 0 and the subtotal.
- **Dependency injection:** `Program.cs` registers each class as `IDiscountStrategy`, and ASP.NET Core passes them all to `OrderService` as `IEnumerable<IDiscountStrategy>`.

**To add a coupon:** write one class and add one registration line in `Program.cs`. `OrderService` does not change.

## 3. Who did what

The task assigned Claude Code to Round 1 (refactoring) and GitHub Copilot to Round 2 (tests). The history below comes from Git and the local Claude Code and Copilot logs.

### Earlier history

| Date | Tool | Work |
|---|---|---|
| 8 Dec 2026 | GitHub Copilot agent in VS Code | Wrote the first Strategy Pattern version. Also added a two-parameter constructor that created strategies with `new`, after being asked to keep the old tests compiling unchanged. |
| 8 Dec 2026 | GitHub Copilot agent in VS Code | Proposed the three validation tests (section 4). They were not applied that day. |
| 14 Dec 2026 | Claude Code | Removed that constructor, made coupon matching case-insensitive on both sides, and strengthened and extended the tests. |

Round 1 therefore did not start with Claude Code. That is a deviation from the task.

### Round 1: Claude-led review and refactoring (17 Dec 2026)

**Changed**

| Change | Why |
|---|---|
| A `null` item is rejected with the existing validation message | It caused a `NullReferenceException` and a 500 response |
| Duplicate product lines are added up as `long` | A very large total caused an `OverflowException` and a 500; it now fails the stock check with a 400 |
| Coupon selection and the discount cap moved into a private `CalculateDiscount` method | They were buried in a method of about 270 lines |
| Removed `ToUpperInvariant()` from coupon matching | The comparison already ignores case |
| `SeedData` moved from `Tests/` to `Data/`, and a repeated `SaveChangesAsync()` removed | `Program.cs` depended on a `Tests` namespace; the second save did nothing |

**Reviewed and kept**

- The interface, the three strategies, their registrations and the single constructor were already correct. No `new ...Strategy()` remains in application code.
- No factory, resolver or base class was added, because three small rules do not need one.
- The discount cap stays in `OrderService` so that it protects every strategy, including future ones.
- The controller, API contract, middleware and database setup were left unchanged.

## 4. Round 2: validation tests

**What Copilot contributed:** on 8 December it proposed tests for negative quantity, zero quantity and invalid product IDs (0 and -1). Each checked only for `ArgumentException`.

**What is not known:** the three tests were saved in VS Code on 14 December. No available log shows whether Copilot or a person typed that version.

**What Claude added later:** all three tests now also check the exact message and that `SaveOrderAsync` is never called. The saved product ID test covered only -1, so 0 was added back.

## 5. Test results

Last run on 17 December 2026: the build had 0 errors and no compiler warnings, and **22 tests passed, 0 failed, 0 skipped** (18 unit, 4 integration).

| Area | Cases |
|---|---|
| Valid order | 1 unit, 1 integration |
| Negative quantity | 1 unit, 1 integration |
| Zero quantity | 1 unit |
| Invalid product ID (0 and -1) | 2 unit |
| `null` item and quantity overflow | 2 unit |
| SAVE10, ` save10 `, SAVE5 and WELCOME | 4 unit |
| WELCOME with a positive balance | 1 unit |
| Unknown coupon | 1 unit |
| New strategy, including discounts below 0 and above the subtotal | 3 unit |
| Stock and credit limits | 2 unit |
| SAVE10 through real dependency injection | 1 integration |
| All three strategies registered | 1 integration |

**Mutation checks:** 12 deliberate faults were made one at a time in a copy of the code, and each made at least one test fail. They covered the discount cap, each strategy registration, the quantity, product ID and `null` checks, the `long` total, and coupon trimming, case and warning. These were manual checks, not a full mutation testing tool.

**API check:** the running application returned the correct discount for each coupon and 400 for each invalid order.

## 6. Known limitations

- Unexpected exceptions use the default ASP.NET Core behavior; there is no central ProblemDetails handler.
- Migrations and seed data run only in Development.
- NuGet reports known vulnerabilities in the transitive packages `SQLitePCLRaw.lib.e_sqlite3` 2.1.11 and `System.Security.Cryptography.Pkcs` 9.0.0.
