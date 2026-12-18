# Database Cancellation Results

Run locally on 2026-12-17: **6 passed, 0 failed**. Tests: `IntegrationTests/DatabaseCancellationTests.cs`.

## Method

A SQLite trigger calls a C# function from inside the running write statement. The function cancels the HTTP client and waits until the server has noticed. The cancellation therefore happens during a real database operation, without relying on timing.

## Results

| Cancelled inside | Server status | Saved afterwards |
|---|---|---|
| `UPDATE Products` | 499 | Nothing |
| `UPDATE Customers` | 499 | Nothing |
| `INSERT Orders` | 499 | Nothing |
| `INSERT OrderItems` | 499 | Nothing |

"Nothing" means that stock, balance, orders and order items were all unchanged. Status 499 is ASP.NET Core's "client closed request".

| Other test | Result |
|---|---|
| `SameTriggerWithoutCancellation_SavesOrder` | 200 and saved, so the trigger alone does not stop an order |
| `SqliteProvider_RunningStatement_IsNotInterrupted` | Confirms the limitation below |

## Does the test detect a missing token?

`SaveChangesAsync` was called without the token in a scratch copy. All four cancellation cases failed: the server returned 200 instead of 499.

## Provider limitations

- **A running statement is not interrupted.** SQLite work is synchronous inside the provider. In the test, the first of 1000 rows cancels the token, but all 1000 are processed before the cancellation is reported. Cancellation takes effect between statements.
- **Cancelling after the commit has no effect.** The order stays saved although the client gets no response.

## What the older tests prove

- `PostOrder_ClientCancels_CancelsEveryRepositoryToken` uses a mocked repository. It proves only that the token is forwarded.
- `RepositoryMethods_CancelledToken_StopDatabaseWork` uses a token that is already cancelled. It does not prove cancellation during an operation.
