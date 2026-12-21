# Day13 Task 2 – Verification Log

## 1. Environment

- Project: `Day13/AngularSignalsApp`
- Framework: Angular 21
- Test runner: Vitest 4.1.12
- Branch: `day13-quotes-list-detail`
- API base URL: `http://localhost:5029/api/quotes`

## 2. Automated Test Results

Command executed:

```powershell
npx ng test --watch=false
```

Result:

- Test files passed: 4
- Tests passed: 36
- Tests failed: 0
- Existing Task 1 regression tests remain passing.

Coverage of tested behaviour includes:

- Initial list loading and successful list response.
- Empty list and search results.
- List API errors and retry.
- Detail loading and successful detail response.
- Detail 404 and other HTTP errors.
- Selecting different quotes.
- Cancelling an earlier pending detail request.
- Ignoring stale responses from an earlier selection.
- Closing the detail panel while a request is pending.
- Continuing search and pagination while a detail is selected.
- HTTP 500 error classification.

## 3. Production Build

Command executed:

```powershell
npx ng build
```

Result: Successful.

- Initial bundle size: 240.66 kB
- Estimated transfer size: 65.99 kB
- Output directory: `dist/quotes-dashboard`

## 4. Error-Handling Issue Identified and Corrected

During review, an incorrect error message was identified in the dashboard's `describeError()` function.

**Original issue:**

All HTTP responses with status codes greater than or equal to 500 were described as if the backend might not be running.

This was misleading because an HTTP 500 response confirms that a server responded, but encountered an internal error.

**Correction:**

- Status 0: Reports a connectivity problem.
- HTTP 500: Reports an internal server error.
- Other 5xx responses: Reports temporary server unavailability.
- Detail 404: Reports that the requested quote was not found.

A regression test was added:

`describes HTTP 500 as an internal server error, not a connectivity problem`

The test verifies the exact HTTP 500 message and ensures it does not incorrectly mention that the backend needs to be running.

## 5. Stale-Response Verification

The detail selection stream uses RxJS `switchMap`.

When the user selects another quote, the previous detail request is cancelled from the observable stream. Its late response cannot replace the currently selected quote.

The test suite includes selection-change and stale-response scenarios.

A temporary `mergeMap` substitution was also tested to demonstrate the regression tests' effectiveness. Three tests failed with that incorrect implementation. The original `switchMap` implementation was restored.

## 6. Live API Verification

Live backend integration was not performed.

The Week-1 API was not running at:

`http://localhost:5029`

Therefore, the successful results documented here are from automated Angular tests and the production build. They do not represent a successful live API smoke test.

## 7. Human Review

The HTTP 500 error-classification issue was identified and corrected during review of the generated implementation.

The correction was verified by the regression test and the complete test suite.

A final independent human review of the complete implementation is still required.

## 8. Git Status

No commit or push was performed as part of this verification.

Unrelated existing Day3 and Day11 working-tree changes were left untouched.