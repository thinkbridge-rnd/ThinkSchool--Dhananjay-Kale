# Concurrency Test Results

Run locally on 2026-12-17: **8 passed, 0 failed**. Tests: `IntegrationTests/ConcurrencyTests.cs`.

## Method

- Real HTTP requests run against the real application and a temporary SQLite file. Each request has its own connection.
- In the two-request races, an EF Core interceptor holds both requests until each has read the products. Both therefore hold the same old stock and balance before either saves.
- Each race checks that exactly three product reads happened: two first attempts and one retry. This proves that the conflict occurred.
- Every race is repeated 10 times inside its test, each time on a new database.

## Results

| Test | Situation | Result |
|---|---|---|
| `TwoCustomers_LastUnit_OnlyOneOrderSucceeds` | 1 unit, two customers | One 200, one 400 "Not enough stock"; stock 0, one order |
| `SameCustomer_CreditForOneOrder_OnlyOneOrderSucceeds` | Credit 1500, two orders of 1259 for different products | One 200, one 400 "Order exceeds available customer credit."; balance 1259 |
| `SameCustomer_WelcomeCouponTwice_IsDiscountedOnce` | Two orders with `WELCOME` | Both 200, only one gets the discount |
| `TwoCustomers_EnoughStock_BothSucceedAndNoUpdateIsLost` | 10 units, two orders | Both 200; stock 8 |
| `ManyRequests_LimitedStock_NeverOversell` | 5 units, 12 uncontrolled requests | Never more than 5 sold; orders, stock and balances agree |
| `RepeatedConflicts_AreRetriedThenReturnConflict` (2 conflicts) | Stock changes before the first two saves | 200 on the third attempt |
| `RepeatedConflicts_AreRetriedThenReturnConflict` (3 conflicts) | Stock changes before every save | 409, nothing saved |
| `DatabaseLockedPastTimeout_ReturnsServerErrorAndSavesNothing` | Another writer holds the lock past a 1-second timeout | 500, nothing saved; the next order succeeds |

## Do the tests detect missing protection?

The concurrency tokens were removed in a scratch copy. **7 of the 8 tests failed**; for example, 9 orders succeeded for 5 units. The lock timeout test still passed, because it does not depend on the tokens.

## Repeated runs

The complete test suite was run 10 times in a row: each run passed 101 of 101 tests, with 0 failed and 0 skipped.

## SQLite limitations

- SQLite has no row locks. One writer locks the whole database, and others wait up to the timeout (30 seconds by default).
- Waiting for the lock does not prevent overselling by itself, because both requests may already have read the old stock. The tokens prevent it.
- A lock timeout returns 500, not 409.
- Token comparison uses SQLite's text form of decimals. In a scratch test, a balance stored by hand as `100` instead of `100.0` always produced 409.
