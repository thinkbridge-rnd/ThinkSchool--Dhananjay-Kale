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
