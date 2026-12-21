# Day13 Task 2 – Agent Brief
## A Real Component from a Spec

### Objective

Extend the existing Angular 21 Quotes Dashboard with a quote list and quote detail feature using the real Week-1 ASP.NET Core Quotes API.

Work inside the existing project:

`Day13/AngularSignalsApp`

Do not create a new Angular project or replace the existing implementation.

### Existing API contract

**1. Get quotes list**

`GET /api/quotes?page=1&size=20`

Response fields:
- `items`: array of quotes
- `page`: current page
- `size`: page size
- `totalCount`: total number of quotes

**2. Get quote by ID**

`GET /api/quotes/{id}`

Response fields:
- `id`: number
- `author`: string
- `text`: string

The detail endpoint returns HTTP 404 when the quote does not exist.

These contracts are defined in:
`Day2-JWT-Auth/QuotesApi/Contracts/QuoteContracts.cs`

The actual endpoint implementation is in:
`Day2-JWT-Auth/QuotesApi/Endpoints/QuoteEndpointExtensions.cs`

### Existing Angular implementation

Reuse the existing:
- `Quote` and `QuotePage` interfaces in `src/app/quotes/quote.model.ts`.
- `QuotesApiService` in `src/app/quotes/quotes-api.service.ts`.
- `QuotesDashboard` standalone component.
- Existing signals, computed filtering, pagination, search and error handling.
- Existing proxy and zoneless configuration.

### Implementation requirements

1. Add `getQuoteById(id: number)` to the existing API service.
2. Display the quotes list and allow users to select a quote.
3. Fetch the selected quote using `GET /api/quotes/{id}`.
4. Use Angular `signal()` for selected quote, detail loading state and detail error state.
5. Use `inject()` for service dependency injection.
6. Reuse the existing `Quote` interface. Do not introduce `any`.
7. Handle HTTP 404 and other errors with meaningful messages.
8. Preserve all existing Task 1 functionality, including search and pagination.
9. Prevent stale API responses from overwriting the currently selected quote. Use an appropriate RxJS cancellation strategy, such as `switchMap`, or an equivalent safe approach.
10. Keep the implementation readable and maintainable.

### Verification requirements

Add automated tests for:

- Initial list loading.
- Empty list response.
- List API error.
- Successful quote detail loading.
- Detail API 404 and other errors.
- Selecting a different quote.
- Stale-response race: select Quote A, then Quote B before A responds. Ensure A's response cannot overwrite B's detail.
- Existing Task 1 tests must continue to pass.

Use the project's existing testing setup and test conventions.

### Required output

1. Updated Angular component.
2. Updated API service.
3. Updated component and service tests.
4. `AgentOutput.md` containing the complete final component and service code produced by the agent.
5. Do not fabricate a bug or claim a human review has happened. Leave the concrete issue-caught and correction details for the human reviewer to complete in `VerificationLog.md`.

### Important constraints

- Do not modify the ASP.NET Core backend.
- Do not modify Task 1 submission files.
- Do not change API endpoints or invent response fields.
- Do not use `any`.
- Do not remove existing functionality.
- Do not modify unrelated Day3 or Day11 files.
- Do not commit or push changes.

Before finishing, summarize the files changed, explain the stale-response handling, and report the tests executed with their actual results.