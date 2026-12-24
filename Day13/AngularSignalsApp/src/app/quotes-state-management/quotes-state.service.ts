import { Injectable, computed, effect, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Observable, Subject, catchError, map, of, startWith, switchMap } from 'rxjs';

import { ApiError } from '../core/http/models/api-error.model';
import { Quote, filterQuotes } from '../quotes/quote.model';
import { QuotesApiService } from '../quotes/quotes-api.service';

export const SEARCH_TERM_STORAGE_KEY = 'quotes-dashboard.search-term';
export const PAGE_SIZE = 20;

export type LoadStatus = 'loading' | 'loaded' | 'error';
export type ViewState = 'loading' | 'error' | 'empty' | 'no-results' | 'results';

/** The current page of quotes. The quotes and total exist only once that page has loaded. */
type ListState =
  | { readonly kind: 'loading' }
  | { readonly kind: 'loaded'; readonly quotes: readonly Quote[]; readonly totalCount: number }
  | { readonly kind: 'error'; readonly message: string };

type DetailState =
  | { readonly kind: 'idle' }
  | { readonly kind: 'loading'; readonly id: number }
  | { readonly kind: 'loaded'; readonly id: number; readonly quote: Quote }
  | { readonly kind: 'error'; readonly id: number; readonly message: string };

const NO_QUOTES: readonly Quote[] = [];

/**
 * Owns the dashboard's list, search, pagination and detail state. Provide it on the component that
 * uses it, not in root: the state then starts fresh on each visit, and leaving cancels its requests.
 */
@Injectable()
export class QuotesStateService {
  private readonly api = inject(QuotesApiService);

  // --- Writable state -------------------------------------------------------
  private readonly _page = signal(1);
  private readonly _searchTerm = signal(readSavedSearchTerm());
  private readonly _list = signal<ListState>({ kind: 'loading' });
  private readonly _detail = signal<DetailState>({ kind: 'idle' });

  /*
   * Each kind of request has its own stream, so the list and the detail cannot affect each other.
   * `switchMap` cancels the previous request when a new one starts, so an earlier response can
   * never overwrite a later one.
   */
  private readonly pageRequests = new Subject<number>();
  private readonly selections = new Subject<number | null>();

  // --- List state -----------------------------------------------------------
  readonly page = this._page.asReadonly();
  readonly searchTerm = this._searchTerm.asReadonly();

  readonly status = computed<LoadStatus>(() => this._list().kind);
  readonly quotes = computed(() => {
    const list = this._list();
    return list.kind === 'loaded' ? list.quotes : NO_QUOTES;
  });
  readonly totalCount = computed(() => {
    const list = this._list();
    return list.kind === 'loaded' ? list.totalCount : 0;
  });
  readonly errorMessage = computed(() => {
    const list = this._list();
    return list.kind === 'error' ? list.message : '';
  });

  /** Searches the current page only; the API has no search. */
  readonly filteredQuotes = computed(() => filterQuotes(this.quotes(), this.searchTerm()));

  readonly totalPages = computed(() => countPages(this.totalCount()));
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

  // --- Detail state ---------------------------------------------------------
  /** The id the user picked most recently; the detail panel only ever shows this quote. */
  readonly selectedQuoteId = computed(() => {
    const detail = this._detail();
    return detail.kind === 'idle' ? null : detail.id;
  });
  readonly selectedQuote = computed(() => {
    const detail = this._detail();
    return detail.kind === 'loaded' ? detail.quote : null;
  });
  readonly detailLoading = computed(() => this._detail().kind === 'loading');
  readonly detailError = computed(() => {
    const detail = this._detail();
    return detail.kind === 'error' ? detail.message : '';
  });

  constructor() {
    this.pageRequests
      .pipe(
        switchMap((page) => this.fetchPage(page).pipe(startWith<ListState>({ kind: 'loading' }))),
        takeUntilDestroyed(),
      )
      .subscribe((list) => this._list.set(list));

    this.selections
      .pipe(
        switchMap((id) => (id === null ? of<DetailState>({ kind: 'idle' }) : this.fetchDetail(id))),
        takeUntilDestroyed(),
      )
      .subscribe((detail) => this._detail.set(detail));

    // Side effect only: persist the search term. Derivation stays in computed().
    effect(() => saveSearchTerm(this.searchTerm()));
  }

  /** Loads `page`, or the current page again, replacing any list request in progress. */
  load(page = this._page()): void {
    this._page.set(page);
    this.pageRequests.next(page);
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

  setSearchTerm(term: string): void {
    this._searchTerm.set(term);
  }

  /** Loads the detail of `id`, replacing any earlier selection. */
  selectQuote(id: number): void {
    this.selections.next(id);
  }

  retryDetail(): void {
    const id = this.selectedQuoteId();
    if (id !== null) {
      this.selectQuote(id);
    }
  }

  clearSelection(): void {
    this.selections.next(null);
  }

  /**
   * Quotes can be deleted while the user is paging, so the requested page may no longer exist. The
   * last page is loaded instead. That happens once per load, so a response whose items and
   * `totalCount` contradict each other cannot cause a chain of requests.
   */
  private fetchPage(page: number, mayRecover = true): Observable<ListState> {
    return this.api.getQuotes(page, PAGE_SIZE).pipe(
      switchMap(({ items, totalCount }) => {
        const lastPage = countPages(totalCount);
        if (mayRecover && items.length === 0 && page > lastPage) {
          this._page.set(lastPage);
          return this.fetchPage(lastPage, false);
        }
        return of<ListState>({ kind: 'loaded', quotes: items, totalCount });
      }),
      // Caught per request so one failure does not terminate the stream.
      catchError((error: unknown) =>
        of<ListState>({ kind: 'error', message: describeError(error) }),
      ),
    );
  }

  private fetchDetail(id: number): Observable<DetailState> {
    return this.api.getQuoteById(id).pipe(
      map((quote): DetailState => ({ kind: 'loaded', id, quote })),
      catchError((error: unknown) =>
        of<DetailState>({ kind: 'error', id, message: describeDetailError(id, error) }),
      ),
      startWith<DetailState>({ kind: 'loading', id }),
    );
  }
}

/** An empty list still has one (empty) page. */
function countPages(totalCount: number): number {
  return Math.max(1, Math.ceil(totalCount / PAGE_SIZE));
}

function readSavedSearchTerm(): string {
  try {
    return localStorage.getItem(SEARCH_TERM_STORAGE_KEY) ?? '';
  } catch {
    return '';
  }
}

function saveSearchTerm(term: string): void {
  try {
    if (term) {
      localStorage.setItem(SEARCH_TERM_STORAGE_KEY, term);
    } else {
      localStorage.removeItem(SEARCH_TERM_STORAGE_KEY);
    }
  } catch {
    // Storage can be unavailable (privacy mode, quota); persistence is best-effort.
  }
}

function describeError(error: unknown): string {
  return error instanceof ApiError
    ? error.userMessage
    : 'Something went wrong while loading quotes.';
}

function describeDetailError(id: number, error: unknown): string {
  if (error instanceof ApiError && error.status === 404) {
    return `Quote #${id} was not found. It may have been deleted.`;
  }
  return `Could not load quote #${id}. ${describeError(error)}`;
}
