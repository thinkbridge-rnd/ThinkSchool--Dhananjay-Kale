# Transaction Rollback Results

Run locally on 2026-12-17: **1 passed, 0 failed**.

Test: `TransactionRollbackTests.SecondItemFails_RollsBackFirstItemOrderStockAndCredit`, through HTTP on a temporary SQLite file.

## Method

The order has two items: 2 units of product 1 and 1 unit of product 2. A SQLite trigger fails the insert of the second item with a real database error. It does so only if, inside the same transaction, it already sees:

- stock of product 1 reduced from 10 to 8, and of product 2 from 10 to 9
- balance increased from 0 to 3540
- the new order row
- the first order item

If any of these had not been written before the failure, the trigger would not fire, the order would succeed and the test would fail.

## Results

| Value | Before | Inside the transaction, at the failure | After the rollback |
|---|---|---|---|
| Stock of product 1 | 10 | 8 | 10 |
| Stock of product 2 | 10 | 9 | 10 |
| Customer balance | 0 | 3540 | 0 |
| Orders | 0 | 1 | 0 |
| Order items | 0 | 1 | 0 |

- The response was 500 and did not contain the database error text.
- After the trigger was removed, the same request returned 200 and saved everything, including both items.

## Does the test detect a missing transaction?

EF Core's automatic transaction was disabled in a scratch copy, and the test failed. The failed request left exactly the partial data from the middle column in the database: 1 order, 1 order item, stock 8 and 9, balance 3540.
