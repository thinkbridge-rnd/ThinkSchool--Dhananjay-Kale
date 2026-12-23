import { HttpErrorResponse } from '@angular/common/http';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ElementRef,
  Injector,
  OnInit,
  afterNextRender,
  computed,
  effect,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { EMPTY, Observable, Subject, Subscription, catchError, map, of, switchMap } from 'rxjs';

import { AuthService } from '../auth/auth.service';
import { CreateQuoteForm } from '../create-quote-form/create-quote-form';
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
  imports: [CreateQuoteForm, RouterLink],
  templateUrl: './quotes-dashboard.html',
  styleUrl: './quotes-dashboard.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class QuotesDashboard implements OnInit {
  private readonly api = inject(QuotesApiService);
  private readonly auth = inject(AuthService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly injector = inject(Injector);
  private readonly loginLink = viewChild<ElementRef<HTMLAnchorElement>>('loginLink');
  private request?: Subscription;

  readonly isAuthenticated = this.auth.isAuthenticated;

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

  logout(): void {
    this.auth.logout();
    // The focused Logout button is about to disappear; keep keyboard focus in the same place.
    afterNextRender(() => this.loginLink()?.nativeElement.focus(), { injector: this.injector });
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
