# Day 13 - Claude Code Agent Output
This document contains selected key source files generated or modified by the agent. The complete implementation and test files are available in the Day13/AngularSignalsApp project.

## src/app/quotes-dashboard/quotes-dashboard.ts

```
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
import { Subscription } from 'rxjs';

import { Quote, filterQuotes } from '../quotes/quote.model';
import { QuotesApiService } from '../quotes/quotes-api.service';

export const SEARCH_TERM_STORAGE_KEY = 'quotes-dashboard.search-term';
export const PAGE_SIZE = 20;

type LoadStatus = 'loading' | 'loaded' | 'error';
export type ViewState = 'loading' | 'error' | 'empty' | 'no-results' | 'results';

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
    // The dev-server proxy answers 5xx when the backend is down.
    return error.status >= 500
      ? `The Quotes API returned ${status}. Check that the backend is running on http://localhost:5029.`
      : `The Quotes API returned ${status}.`;
  }
  return 'Something went wrong while loading quotes.';
}
```

## src/app/quotes-dashboard/quotes-dashboard.html

```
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
            <li class="quote-card">
              <blockquote>{{ quote.text }}</blockquote>
              <p class="author">— {{ quote.author }}</p>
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
</main>
```

## src/app/quotes-dashboard/quotes-dashboard.css

```
:host {
  display: block;
}

.dashboard {
  max-width: 72rem;
  margin: 0 auto;
  padding: 1.5rem 1rem 3rem;
}

.header {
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
  display: flex;
  align-items: center;
  justify-content: center;
  gap: 1rem;
  margin-top: 1.5rem;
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

## src/app/quotes/quote.model.ts

```
/**
 * Mirrors `QuoteResponse(int Id, string Author, string Text)` in
 * Day2-JWT-Auth/QuotesApi/Contracts/QuoteContracts.cs (camelCase JSON).
 */
export interface Quote {
  readonly id: number;
  readonly author: string;
  readonly text: string;
}

/**
 * Mirrors `QuotePageResponse(Items, Page, Size, TotalCount)` returned by
 * `GET /api/quotes?page=&size=`.
 */
export interface QuotePage {
  readonly items: readonly Quote[];
  readonly page: number;
  readonly size: number;
  readonly totalCount: number;
}

/** Case-insensitive match on author or text. A blank term returns every quote. */
export function filterQuotes(quotes: readonly Quote[], searchTerm: string): readonly Quote[] {
  const term = searchTerm.trim().toLocaleLowerCase();
  if (!term) {
    return quotes;
  }
  return quotes.filter(
    (q) =>
      q.author.toLocaleLowerCase().includes(term) || q.text.toLocaleLowerCase().includes(term),
  );
}
```

## src/app/quotes/quotes-api.service.ts

```
import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';

import { QuotePage } from './quote.model';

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
}
```

## src/app/app.config.ts

```
import {
  ApplicationConfig,
  provideBrowserGlobalErrorListeners,
  provideZonelessChangeDetection,
} from '@angular/core';
import { provideHttpClient, withFetch } from '@angular/common/http';
import { provideRouter } from '@angular/router';

import { routes } from './app.routes';

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    // Signal-driven change detection; zone.js is not installed or loaded.
    provideZonelessChangeDetection(),
    provideHttpClient(withFetch()),
    provideRouter(routes),
  ],
};
```

## src/app/app.ts

```
import { Component } from '@angular/core';
import { RouterOutlet } from '@angular/router';

@Component({
  selector: 'app-root',
  imports: [RouterOutlet],
  templateUrl: './app.html',
  styleUrl: './app.css',
})
export class App {}
```

## proxy.conf.json

```
{
  "/api": {
    "target": "http://localhost:5029",
    "secure": false,
    "changeOrigin": true,
    "logLevel": "debug"
  }
}
```

## angular.json

```
{
  "$schema": "./node_modules/@angular/cli/lib/config/schema.json",
  "version": 1,
  "cli": {
    "packageManager": "npm",
    "analytics": "7dae9458-5478-47f2-a365-bfe952187c4b"
  },
  "newProjectRoot": "projects",
  "projects": {
    "quotes-dashboard": {
      "projectType": "application",
      "schematics": {},
      "root": "",
      "sourceRoot": "src",
      "prefix": "app",
      "architect": {
        "build": {
          "builder": "@angular/build:application",
          "options": {
            "browser": "src/main.ts",
            "tsConfig": "tsconfig.app.json",
            "assets": [
              {
                "glob": "**/*",
                "input": "public"
              }
            ],
            "styles": [
              "src/styles.css"
            ]
          },
          "configurations": {
            "production": {
              "budgets": [
                {
                  "type": "initial",
                  "maximumWarning": "500kB",
                  "maximumError": "1MB"
                },
                {
                  "type": "anyComponentStyle",
                  "maximumWarning": "4kB",
                  "maximumError": "8kB"
                }
              ],
              "outputHashing": "all"
            },
            "development": {
              "optimization": false,
              "extractLicenses": false,
              "sourceMap": true
            }
          },
          "defaultConfiguration": "production"
        },
        "serve": {
          "builder": "@angular/build:dev-server",
          "options": {
            "proxyConfig": "proxy.conf.json"
          },
          "configurations": {
            "production": {
              "buildTarget": "quotes-dashboard:build:production"
            },
            "development": {
              "buildTarget": "quotes-dashboard:build:development"
            }
          },
          "defaultConfiguration": "development"
        },
        "test": {
          "builder": "@angular/build:unit-test"
        }
      }
    }
  }
}
```
