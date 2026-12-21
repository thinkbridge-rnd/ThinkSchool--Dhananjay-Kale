# Day13 Task 2 – Agent Output

Final code produced by the agent (Claude Code) for the quote list + quote detail feature, working in
`Day13/AngularSignalsApp`. No backend, Task 1 submission, Day3 or Day11 files were changed. Nothing was
committed or pushed.

## Files changed

| File | Change |
| --- | --- |
| `src/app/quotes/quotes-api.service.ts` | Added `getQuoteById(id: number): Observable<Quote>` → `GET /api/quotes/{id}` |
| `src/app/quotes/quotes-api.service.spec.ts` | Tests for the detail URL/method/response and 404 propagation |
| `src/app/quotes-dashboard/quotes-dashboard.ts` | Selection signals, `switchMap` selection stream, detail error messages, corrected HTTP error classification (status 0 / 500 / other 5xx) |
| `src/app/quotes-dashboard/quotes-dashboard.html` | "View details" button per card, detail panel (loading / error / quote / placeholder) |
| `src/app/quotes-dashboard/quotes-dashboard.css` | Two-column grid layout (list + detail), selected-card style, narrow-screen stacking |
| `src/app/quotes-dashboard/quotes-dashboard.spec.ts` | Detail, error, selection-change, stale-race and Task 1 regression tests, plus a regression test for HTTP 500 classification |

## Stale-response handling

`switchMap` makes sure a slow detail response for an earlier selection can never overwrite the quote
the user selected most recently. Every selection is pushed into a `Subject<number | null>` that is piped through `switchMap`:

```ts
this.selections
  .pipe(
    switchMap((id) => (id === null ? EMPTY : this.fetchDetail(id))),
    takeUntilDestroyed(this.destroyRef),
  )
  .subscribe(...);
```

When Quote B is selected while Quote A's request is still pending, `switchMap` unsubscribes from A's
inner observable. Unsubscribing from an `HttpClient` observable aborts the HTTP request, so A's response
is never delivered to the subscriber and cannot overwrite B. Clearing the selection emits `null`, which
switches to `EMPTY` and cancels any pending request the same way. Errors are caught inside
`fetchDetail` (per request) and mapped to a typed `DetailResult`, so a 404/500 never terminates the
outer selection stream. `selectQuote()` resets `selectedQuote`, `detailError` and sets `detailLoading`
synchronously, so the previous quote is never shown while the next one loads.

Two tests cover the race:

- `cancels the in-flight request for A when B is selected before A responds` (HttpTestingController):
  asserts A's `TestRequest` is `cancelled`, flushes B, and asserts B is displayed.
- `ignores A's late response after B was selected` (stub service with `Subject`s): A's subject emits
  both before and after B's response, and errors afterwards; the detail stays on B with no error.

As a check that these tests guard the fix, `switchMap` was temporarily replaced with `mergeMap`: those
two tests and the "close cancels a pending request" test failed (3 failed / 32 passed, run before the
HTTP 500 regression test was added). The file was restored afterwards.

## HTTP error handling

`describeError` (used by the list and, through `describeDetailError`, by the detail panel) classifies
`HttpErrorResponse` failures as follows:

| Case | Message |
| --- | --- |
| Status `0` | Connectivity error: "Could not reach the Quotes API. Make sure it is running on http://localhost:5029." |
| HTTP `500` | Internal server error: "The Quotes API returned 500 …. The server hit an internal error while handling the request." |
| Other `5xx` (`> 500`) | Temporary availability error: "The Quotes API returned … The server is temporarily unable to handle the request." |
| Detail `404` | Quote not found: "Quote #{id} was not found. It may have been deleted." |
| Other statuses | "The Quotes API returned {status}." (detail errors are prefixed with "Could not load quote #{id}.") |

The earlier version treated every status `>= 500` as "check that the backend is running", which made a
genuine HTTP 500 from a running API look like a connectivity problem. A regression test,
`describes HTTP 500 as an internal server error, not a connectivity problem`, now asserts the exact
500 message and that it does not mention the backend running.

## Test results

`npx ng test --watch=false` (Vitest 4.1.12, Angular `@angular/build:unit-test`):

- Baseline before changes: 4 files, **23 passed**.
- Final: **36 tests passed across 4 test files**, 0 failed (13 new tests, including the HTTP 500
  regression test; all 23 Task 1 tests unchanged and passing).

`npx ng build` (production): **succeeded**. Initial bundle size **240.66 kB**, estimated transfer size
**65.99 kB**.

Initial list loading, empty list and list API error are covered by the existing Task 1 tests
(`shows the loading state until the API responds`, `renders the API quotes and the totalCount…`,
`shows the empty state when the API returns no quotes`, `shows the error state and recovers on retry`).

Automated tests and the production build passed. 

**Live backend integration was not verified**: the
Week-1 API was not running at `http://localhost:5029`, so the app was not exercised against the real
backend. Verification is through the automated tests above only.

## Human review

During review, an HTTP 500 error was incorrectly classified as a connectivity problem. This was corrected to distinguish status 0 (connection failure) from HTTP 500 (internal server error), with a regression test added and passed.

The live SQLite database, API response and Angular frontend data were also cross-checked. The issue and its correction are documented in `VerificationLog.md`.

## `src/app/quotes/quotes-api.service.ts`

```ts
import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';

import { Quote, QuotePage } from './quote.model';

/** The backend rejects sizes outside 1..100 with a 400 ValidationProblem. */
export const MAX_PAGE_SIZE = 100;

/**
 * Read-only client for the Week-1 Quotes API.
 * URLs stay relative so `ng serve` forwards them through proxy.conf.json.
 */
@Injectable({ providedIn: 'root' })
export class QuotesApiService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = '/api/quotes';

  getQuotes(page = 1, size = 20): Observable<QuotePage> {
    const params = new HttpParams()
      .set('page', Math.max(1, page))
      .set('size', Math.min(Math.max(1, size), MAX_PAGE_SIZE));
    return this.http.get<QuotePage>(this.baseUrl, { params });
  }

  /** `GET /api/quotes/{id}`. Errors with an HttpErrorResponse (status 404) when the quote does not exist. */
  getQuoteById(id: number): Observable<Quote> {
    return this.http.get<Quote>(`${this.baseUrl}/${id}`);
  }
}
```

## `src/app/quotes-dashboard/quotes-dashboard.ts`

```ts
import { HttpErrorResponse } from '@angular/common/http';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  OnInit,
  computed,
  effect,
  inject,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { EMPTY, Observable, Subject, Subscription, catchError, map, of, switchMap } from 'rxjs';

import { Quote, filterQuotes } from '../quotes/quote.model';
import { QuotesApiService } from '../quotes/quotes-api.service';

export const SEARCH_TERM_STORAGE_KEY = 'quotes-dashboard.search-term';
export const PAGE_SIZE = 20;

type LoadStatus = 'loading' | 'loaded' | 'error';
export type ViewState = 'loading' | 'error' | 'empty' | 'no-results' | 'results';

/** Outcome of one `GET /api/quotes/{id}` call, so errors stay inside the selection stream. */
type DetailResult =
  | { readonly kind: 'loaded'; readonly quote: Quote }
  | { readonly kind: 'failed'; readonly message: string };

@Component({
  selector: 'app-quotes-dashboard',
  templateUrl: './quotes-dashboard.html',
  styleUrl: './quotes-dashboard.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class QuotesDashboard implements OnInit {
  private readonly api = inject(QuotesApiService);
  private readonly destroyRef = inject(DestroyRef);
  private request?: Subscription;

  // --- Writable state -------------------------------------------------------
  /** Signal 1: the quotes returned by the API for the current page. */
  readonly quotes = signal<readonly Quote[]>([]);
  /** Signal 2: the user's search text, independent of the quotes. */
  readonly searchTerm = signal(readSavedSearchTerm());

  readonly page = signal(1);
  readonly totalCount = signal(0);
  readonly status = signal<LoadStatus>('loading');
  readonly errorMessage = signal('');

  // --- Detail state ---------------------------------------------------------
  /** The id the user picked most recently; the detail panel only ever shows this quote. */
  readonly selectedQuoteId = signal<number | null>(null);
  readonly selectedQuote = signal<Quote | null>(null);
  readonly detailLoading = signal(false);
  readonly detailError = signal('');

  /**
   * Every selection (or `null` to clear) goes through this stream. `switchMap` unsubscribes from
   * the previous `getQuoteById` call when a new id arrives, which cancels that HTTP request, so a
   * slower response for an earlier selection can never overwrite the current one.
   */
  private readonly selections = new Subject<number | null>();

  // --- Derived state --------------------------------------------------------
  /** Re-evaluates whenever either `quotes` or `searchTerm` changes. */
  readonly filteredQuotes = computed(() => filterQuotes(this.quotes(), this.searchTerm()));

  readonly totalPages = computed(() => Math.max(1, Math.ceil(this.totalCount() / PAGE_SIZE)));
  readonly hasPreviousPage = computed(() => this.page() > 1);
  readonly hasNextPage = computed(() => this.page() < this.totalPages());

  readonly viewState = computed<ViewState>(() => {
    const status = this.status();
    if (status !== 'loaded') {
      return status;
    }
    if (this.quotes().length === 0) {
      return 'empty';
    }
    return this.filteredQuotes().length === 0 ? 'no-results' : 'results';
  });

  constructor() {
    // Side effect only: persist the search term. Derivation stays in computed().
    effect(() => {
      const term = this.searchTerm();
      try {
        if (term) {
          localStorage.setItem(SEARCH_TERM_STORAGE_KEY, term);
        } else {
          localStorage.removeItem(SEARCH_TERM_STORAGE_KEY);
        }
      } catch {
        // Storage can be unavailable (privacy mode, quota); persistence is best-effort.
      }
    });

    this.destroyRef.onDestroy(() => this.request?.unsubscribe());

    this.selections
      .pipe(
        switchMap((id) => (id === null ? EMPTY : this.fetchDetail(id))),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((result) => {
        this.detailLoading.set(false);
        if (result.kind === 'loaded') {
          this.selectedQuote.set(result.quote);
        } else {
          this.detailError.set(result.message);
        }
      });
  }

  ngOnInit(): void {
    this.load();
  }

  load(page = this.page()): void {
    this.request?.unsubscribe();
    this.page.set(page);
    this.status.set('loading');
    this.errorMessage.set('');

    this.request = this.api.getQuotes(page, PAGE_SIZE).subscribe({
      next: (result) => {
        this.quotes.set(result.items);
        this.totalCount.set(result.totalCount);
        this.status.set('loaded');
      },
      error: (error: unknown) => {
        this.errorMessage.set(describeError(error));
        this.status.set('error');
      },
    });
  }

  retry(): void {
    this.load();
  }

  previousPage(): void {
    if (this.hasPreviousPage()) {
      this.load(this.page() - 1);
    }
  }

  nextPage(): void {
    if (this.hasNextPage()) {
      this.load(this.page() + 1);
    }
  }

  onSearch(event: Event): void {
    this.searchTerm.set((event.target as HTMLInputElement).value);
  }

  clearSearch(): void {
    this.searchTerm.set('');
  }

  /** Shows the detail panel for `id`, replacing (and cancelling) any earlier selection. */
  selectQuote(id: number): void {
    this.selectedQuoteId.set(id);
    this.selectedQuote.set(null);
    this.detailError.set('');
    this.detailLoading.set(true);
    this.selections.next(id);
  }

  retryDetail(): void {
    const id = this.selectedQuoteId();
    if (id !== null) {
      this.selectQuote(id);
    }
  }

  clearSelection(): void {
    this.selectedQuoteId.set(null);
    this.selectedQuote.set(null);
    this.detailError.set('');
    this.detailLoading.set(false);
    this.selections.next(null); // switchMap to EMPTY cancels any in-flight detail request
  }

  private fetchDetail(id: number): Observable<DetailResult> {
    return this.api.getQuoteById(id).pipe(
      map((quote): DetailResult => ({ kind: 'loaded', quote })),
      // Caught per request so one failure does not terminate the selection stream.
      catchError((error: unknown) =>
        of<DetailResult>({ kind: 'failed', message: describeDetailError(id, error) }),
      ),
    );
  }
}

function readSavedSearchTerm(): string {
  try {
    return localStorage.getItem(SEARCH_TERM_STORAGE_KEY) ?? '';
  } catch {
    return '';
  }
}

function describeError(error: unknown): string {
  if (error instanceof HttpErrorResponse) {
    if (error.status === 0) {
      return 'Could not reach the Quotes API. Make sure it is running on http://localhost:5029.';
    }
    const status = `${error.status}${error.statusText ? ` ${error.statusText}` : ''}`;
    if (error.status === 500) {
      return `The Quotes API returned ${status}. The server hit an internal error while handling the request.`;
    }
    return error.status > 500
      ? `The Quotes API returned ${status}. The server is temporarily unable to handle the request.`
      : `The Quotes API returned ${status}.`;
  }
  return 'Something went wrong while loading quotes.';
}

function describeDetailError(id: number, error: unknown): string {
  if (error instanceof HttpErrorResponse && error.status === 404) {
    return `Quote #${id} was not found. It may have been deleted.`;
  }
  return `Could not load quote #${id}. ${describeError(error)}`;
}
```

## `src/app/quotes-dashboard/quotes-dashboard.html`

```html
<main class="dashboard">
  <header class="header">
    <div>
      <h1>Quotes Dashboard</h1>
      <p class="subtitle">Read-only view of the Quotes API</p>
    </div>
    <dl class="stats">
      <div class="stat">
        <dt>Total quotes</dt>
        <dd data-testid="total-count">
          @if (status() === 'loaded') {
            {{ totalCount() }}
          } @else {
            –
          }
        </dd>
      </div>
      <div class="stat">
        <dt>Shown</dt>
        <dd data-testid="shown-count">
          @if (status() === 'loaded') {
            {{ filteredQuotes().length }} / {{ quotes().length }}
          } @else {
            –
          }
        </dd>
      </div>
    </dl>
  </header>

  <section class="toolbar" aria-label="Search quotes">
    <label class="search">
      <span class="visually-hidden">Search by author or text</span>
      <input
        type="search"
        placeholder="Search by author or text…"
        autocomplete="off"
        [value]="searchTerm()"
        (input)="onSearch($event)"
      />
    </label>
    @if (searchTerm()) {
      <button type="button" class="secondary" (click)="clearSearch()">Clear</button>
    }
    <button type="button" class="secondary" (click)="load()" [disabled]="status() === 'loading'">
      Refresh
    </button>
  </section>

  <section class="content" aria-live="polite">
    @switch (viewState()) {
      @case ('loading') {
        <div class="state" data-testid="state-loading">
          <span class="spinner" aria-hidden="true"></span>
          Loading quotes…
        </div>
      }
      @case ('error') {
        <div class="state state-error" role="alert" data-testid="state-error">
          <p>{{ errorMessage() }}</p>
          <button type="button" (click)="retry()">Retry</button>
        </div>
      }
      @case ('empty') {
        <div class="state" data-testid="state-empty">
          <p>The API returned no quotes.</p>
        </div>
      }
      @case ('no-results') {
        <div class="state" data-testid="state-no-results">
          <p>No quotes on this page match “{{ searchTerm() }}”.</p>
          <button type="button" class="secondary" (click)="clearSearch()">Clear search</button>
        </div>
      }
      @case ('results') {
        <ul class="quote-grid" data-testid="quote-list">
          @for (quote of filteredQuotes(); track quote.id) {
            <li class="quote-card" [class.selected]="selectedQuoteId() === quote.id">
              <blockquote>{{ quote.text }}</blockquote>
              <p class="author">— {{ quote.author }}</p>
              <button
                type="button"
                class="secondary view-detail"
                [attr.aria-pressed]="selectedQuoteId() === quote.id"
                [attr.data-testid]="'select-quote-' + quote.id"
                (click)="selectQuote(quote.id)"
              >
                View details
              </button>
            </li>
          }
        </ul>
      }
    }
  </section>

  @if (status() === 'loaded' && totalPages() > 1) {
    <nav class="pager" aria-label="Pagination">
      <button type="button" class="secondary" (click)="previousPage()" [disabled]="!hasPreviousPage()">
        Previous
      </button>
      <span>Page {{ page() }} of {{ totalPages() }}</span>
      <button type="button" class="secondary" (click)="nextPage()" [disabled]="!hasNextPage()">
        Next
      </button>
    </nav>
  }

  <aside class="detail" aria-label="Quote details" aria-live="polite" data-testid="quote-detail">
    <h2>Quote details</h2>
    @if (detailLoading()) {
      <div class="state" data-testid="detail-loading">
        <span class="spinner" aria-hidden="true"></span>
        Loading quote #{{ selectedQuoteId() }}…
      </div>
    } @else if (detailError()) {
      <div class="state state-error" role="alert" data-testid="detail-error">
        <p>{{ detailError() }}</p>
        <div class="detail-actions">
          <button type="button" (click)="retryDetail()">Retry</button>
          <button type="button" class="secondary" (click)="clearSelection()">Close</button>
        </div>
      </div>
    } @else if (selectedQuote(); as quote) {
      <article class="detail-card" data-testid="detail-quote">
        <p class="detail-id">Quote #{{ quote.id }}</p>
        <blockquote>{{ quote.text }}</blockquote>
        <p class="author">— {{ quote.author }}</p>
        <button type="button" class="secondary" (click)="clearSelection()">Close</button>
      </article>
    } @else {
      <div class="state" data-testid="detail-empty">
        <p>Select a quote to see its details.</p>
      </div>
    }
  </aside>
</main>
```

## `src/app/quotes-dashboard/quotes-dashboard.css`

```css
:host {
  display: block;
}

.dashboard {
  display: grid;
  grid-template-columns: minmax(0, 1fr) 20rem;
  grid-template-areas:
    'header header'
    'toolbar toolbar'
    'content detail'
    'pager detail';
  grid-template-rows: auto auto auto 1fr;
  column-gap: 1.5rem;
  max-width: 84rem;
  margin: 0 auto;
  padding: 1.5rem 1rem 3rem;
}

.content {
  grid-area: content;
}

.detail {
  grid-area: detail;
  align-self: start;
  position: sticky;
  top: 1rem;
}

.detail h2 {
  margin: 0 0 0.75rem;
  font-size: 1.125rem;
}

.detail-card {
  padding: 1.25rem;
  border: 1px solid var(--accent);
  border-radius: 0.75rem;
  background: var(--surface);
}

.detail-id {
  margin: 0 0 0.5rem;
  font-size: 0.75rem;
  color: var(--muted);
  text-transform: uppercase;
}

.detail-card .author {
  margin-bottom: 1rem;
}

.detail-actions {
  display: flex;
  gap: 0.5rem;
}

.view-detail {
  align-self: flex-start;
  margin-top: 0.75rem;
}

.quote-card.selected {
  border-color: var(--accent);
  box-shadow: 0 0 0 1px var(--accent);
}

.header {
  grid-area: header;
  display: flex;
  flex-wrap: wrap;
  align-items: flex-end;
  justify-content: space-between;
  gap: 1rem;
  margin-bottom: 1.5rem;
}

h1 {
  margin: 0;
  font-size: clamp(1.5rem, 4vw, 2.25rem);
}

.subtitle {
  margin: 0.25rem 0 0;
  color: var(--muted);
}

.stats {
  display: flex;
  gap: 0.75rem;
  margin: 0;
}

.stat {
  min-width: 7rem;
  padding: 0.75rem 1rem;
  border: 1px solid var(--border);
  border-radius: 0.75rem;
  background: var(--surface);
}

.stat dt {
  font-size: 0.75rem;
  color: var(--muted);
  text-transform: uppercase;
  letter-spacing: 0.04em;
}

.stat dd {
  margin: 0.25rem 0 0;
  font-size: 1.5rem;
  font-weight: 600;
}

.toolbar {
  grid-area: toolbar;
  display: flex;
  flex-wrap: wrap;
  gap: 0.5rem;
  margin-bottom: 1.5rem;
}

.search {
  flex: 1 1 16rem;
}

.search input {
  width: 100%;
  padding: 0.625rem 0.875rem;
  border: 1px solid var(--border);
  border-radius: 0.5rem;
  font: inherit;
}

.quote-grid {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(18rem, 1fr));
  gap: 1rem;
  margin: 0;
  padding: 0;
  list-style: none;
}

.quote-card {
  display: flex;
  flex-direction: column;
  justify-content: space-between;
  padding: 1.25rem;
  border: 1px solid var(--border);
  border-radius: 0.75rem;
  background: var(--surface);
}

blockquote {
  margin: 0 0 1rem;
  line-height: 1.5;
}

.author {
  margin: 0;
  color: var(--muted);
  font-weight: 600;
}

.state {
  display: flex;
  flex-direction: column;
  align-items: center;
  gap: 0.75rem;
  padding: 3rem 1rem;
  border: 1px dashed var(--border);
  border-radius: 0.75rem;
  text-align: center;
  color: var(--muted);
}

.state p {
  margin: 0;
}

.state-error {
  border-color: var(--danger);
  color: var(--danger);
}

.spinner {
  width: 1.5rem;
  height: 1.5rem;
  border: 3px solid var(--border);
  border-top-color: var(--accent);
  border-radius: 50%;
  animation: spin 0.8s linear infinite;
}

@keyframes spin {
  to {
    transform: rotate(360deg);
  }
}

.pager {
  grid-area: pager;
  align-self: start;
  display: flex;
  align-items: center;
  justify-content: center;
  gap: 1rem;
  margin-top: 1.5rem;
}

@media (max-width: 56rem) {
  .dashboard {
    grid-template-columns: minmax(0, 1fr);
    grid-template-areas: 'header' 'toolbar' 'detail' 'content' 'pager';
    grid-template-rows: none;
  }

  .detail {
    position: static;
    margin-bottom: 1.5rem;
  }
}

@media (max-width: 40rem) {
  .stats {
    width: 100%;
  }

  .stat {
    flex: 1;
  }
}
```
