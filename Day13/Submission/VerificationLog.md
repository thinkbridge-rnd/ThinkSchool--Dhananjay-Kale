# Day 13 - Verification Log

## 1. Actual API Endpoint and Contract

The Angular application connects to the existing Week-1 ASP.NET Core Quotes API.

**Endpoint:**

`GET /api/quotes?page=1&size=20`

**Response structure:**

- `items`: Array of quotes.
- `page`: Current page number.
- `size`: Number of records requested.
- `totalCount`: Total number of quotes.

**Quote fields:**

- `id`: Unique quote ID.
- `author`: Quote author's name.
- `text`: Quote content.

The Angular application uses the actual API contract defined in `Day2-JWT-Auth/QuotesApi/Contracts/QuoteContracts.cs`.

The development proxy forwards `/api` requests to `http://localhost:5029`.

## 2. Angular Features Verified

- Standalone Angular component; no NgModules.
- `signal()` manages the quotes and search term.
- `computed()` derives filtered quotes from both signals.
- `effect()` persists the search term in localStorage.
- `inject()` is used for dependency injection.
- `@if`, `@for`, and `@switch` are used in the template.
- `@for` tracks quote records using `quote.id`.
- `provideZonelessChangeDetection()` enables zoneless change detection.

## 3. States and Edge Cases Tested

- Loading state while the API request is pending.
- Empty API response.
- Search with matching author.
- Search with matching quote text.
- Case-insensitive and whitespace-trimmed search.
- No matching search results.
- Error state and retry action.
- Pagination and page navigation.
- Search term persistence through localStorage.

### Computed Signal Verification

**When the searchTerm signal changes:**

The computed filteredQuotes value recalculates using the existing quotes and the new search term.

**When the quotes signal changes:**

The computed filteredQuotes value recalculates using the new API records and the existing search term.

The component tests verify both dependency paths, including a test where the quotes signal changes while the search term remains unchanged.

## 4. Issue Found and Correction

During the implementation review, the displayed quote-count statistic could show stale values while a new API request was loading or after an error.

The implementation was corrected so that the displayed count shows a dash until the API response has successfully loaded.

This avoids presenting an old count as though it represents the latest request.

## 5. Automated Test Results

Command:

`npx ng test --watch=false`

Result:

- Test files passed: 4
- Tests passed: 23
- Failed tests: 0

## 6. Production Build

Command:

`npx ng build`

Result:

- Production build completed successfully.
- Exit code: 0.
- Output directory: `dist/quotes-dashboard`.
- Initial bundle size: 231.40 kB (estimated transfer size: 63.50 kB).

See `Evidence/02-ng-build.txt`.
## 7. API Proxy Runtime Verification

The application was tested through the Angular development server.

- `GET /api/quotes?page=1&size=20` returned HTTP 200.
- The response contained four quote records with the expected camelCase fields.
- `GET /api/quotes?page=1&size=500` returned HTTP 400, confirming backend page-size validation.
- The Angular application shell loaded successfully.

See `Evidence/04-proxy-runtime-check.txt`.

## 8. What Would Break If the API Contract Changes?

If the backend changes the response structure or field names, the Angular model and application logic may no longer match the API.

For example:

- Renaming `author` to `createdBy` would break author rendering and author search.
- Renaming `text` would break quote display and text search.
- Changing `items` to another property would break the API response handling.
- Changing pagination parameters or validation rules could break page navigation or requests.

The TypeScript interfaces describe the expected contract, but they do not validate the actual JSON received at runtime. Contract tests or runtime validation would help detect incompatible backend changes.

## 9. Known Limitations

- Search filters only the currently loaded page because the API does not expose a search parameter.
- The dashboard is read-only; creating, updating and deleting quotes require authenticated write permissions.
- The UI was verified through automated tests and HTTP runtime checks; a separate manual browser interaction review was not performed.
- `npm audit` reported 16 vulnerabilities (15 moderate and 1 high) in the installed dependency tree. No forced major-version dependency upgrade was applied.

## 10. Evidence Files

- `Evidence/01-ng-test.txt`
- `Evidence/02-ng-build.txt`
- `Evidence/03-dist-contents.txt`
- `Evidence/04-proxy-runtime-check.txt`
- `Evidence/05-npm-audit.txt`
