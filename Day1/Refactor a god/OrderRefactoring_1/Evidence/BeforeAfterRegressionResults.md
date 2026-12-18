# Before-and-After Regression Results

Run locally on 2026-12-17 with .NET SDK 10.0.405.

| Target | Passed | Failed | Skipped |
|---|---|---|---|
| Original controller | 3 | 10 | 0 |
| Refactored controller | 13 | 0 | 0 |

## Method

`RegressionTests/OrderRegressionTests.cs` sends the same HTTP requests to either controller. The host, SQLite schema and data are identical. An environment variable selects the target.

The original is compiled directly from the unchanged `Reference/OrderController.original.cs.txt`, only in the test project. SHA-256 of the file in the working copy (Windows line endings): `fca48a387ee2d1d3e1a9f1aabac17fa057e5a562a69825835b9f6632485d6c8c`.

The tests check only status codes, saved data and the number of queries. They ignore the response body, because its changes were deliberate.

## Reproduce

From `Day1/Refactor a god/OrderRefactoring_1.Tests`, in PowerShell:

```powershell
$env:ORDER_REGRESSION_TARGET = "original"
dotnet test --configuration Release --filter "FullyQualifiedName~RegressionTests"

Remove-Item Env:ORDER_REGRESSION_TARGET
dotnet test --configuration Release --filter "FullyQualifiedName~RegressionTests"
```

The first run is expected to fail. CI runs only the refactored target.

## Results

### Shared behavior

These pass on both versions, which shows that the original works in this setup.

| Test | Expected | Original | Refactored |
|---|---|---|---|
| `Shared_ValidOrder_SavesOrderStockAndBalance` | 200; order, stock and balance saved | Pass | Pass |
| `Shared_UnknownCustomer_ReturnsNotFound` | 404, nothing saved | Pass | Pass |
| `Shared_InsufficientCredit_IsRejected` | 400, nothing saved | Pass | Pass |

### Defects now prevented

| Test | Expected | Original | Refactored | Why the original fails |
|---|---|---|---|---|
| `Defect_OneMoreThanStock_IsRejected` | 400 | **Fail:** 200 | Pass | Compares with stock + 1 |
| `Defect_DuplicateLinesTogetherAboveStock_AreRejected` | 400 | **Fail:** 200 | Pass | Checks each line on its own |
| `Defect_MissingShippingAddress_IsBadRequest` | 400 | **Fail:** 500 | Pass | Null dereference |
| `Defect_NullOrderLine_IsBadRequest` | 400 | **Fail:** 500 | Pass | Null dereference |
| `Defect_DatabaseErrorDuringCustomerLookup_IsServerError` | 500 | **Fail:** 404 | Pass | Empty catch block hides the error |
| `Defect_StockUpdateFails_SavesNothing` | No order saved | **Fail:** 1 order saved | Pass | Saves in separate steps |
| `Defect_TwoOrdersForLastUnit_SellItOnce` | 1 order | **Fail:** 2 orders | Pass | No concurrency protection |
| `Defect_TwoOrdersForSameCredit_SpendItOnce` | 1 order | **Fail:** 2 orders | Pass | No concurrency protection |
| `Defect_ProductQueries_DoNotGrowWithOrderLines` | Same number for one and two lines | **Fail:** 3, then 6 queries | Pass | Queries inside loops. A performance defect; the result is correct. |

### Missing capability

| Test | Expected | Original | Refactored | Why the original fails |
|---|---|---|---|---|
| `Missing_ClientCancelsBeforeSave_SavesNothing` | No order saved | **Fail:** 1 order saved | Pass | Accepts no cancellation token |
