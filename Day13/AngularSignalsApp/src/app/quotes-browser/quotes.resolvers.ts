import { inject } from '@angular/core';
import { ResolveFn } from '@angular/router';
import { catchError, map, of } from 'rxjs';

import { ApiError } from '../core/http/models/api-error.model';
import { Quote } from '../quotes/quote.model';
import { QuotesApiService } from '../quotes/quotes-api.service';

export const PAGE_SIZE = 20;

/** The backend's `page` and `id` are C# ints. */
const MAX_INT = 2_147_483_647;

export type QuoteListResult =
  | {
      readonly kind: 'loaded';
      readonly page: number;
      readonly quotes: readonly Quote[];
      readonly totalPages: number;
    }
  | { readonly kind: 'failed'; readonly message: string };

/** `unavailable` means that trying again cannot help: the id is invalid or has no quote. */
export type QuoteDetailResult =
  | { readonly kind: 'loaded'; readonly quote: Quote }
  | { readonly kind: 'unavailable'; readonly message: string }
  | { readonly kind: 'failed'; readonly message: string };

/*
 * The resolvers load the data before the page is shown, so a View Transition finds the quote in the
 * new page. They never fail: an error would cancel the navigation instead of being shown.
 */

export const quoteListResolver: ResolveFn<QuoteListResult> = (route) => {
  const page = parsePositiveInt(route.queryParamMap.get('page')) ?? 1;
  return inject(QuotesApiService)
    .getQuotes(page, PAGE_SIZE)
    .pipe(
      map(({ items, totalCount }): QuoteListResult => ({
        kind: 'loaded',
        page,
        quotes: items,
        totalPages: Math.max(1, Math.ceil(totalCount / PAGE_SIZE)),
      })),
      catchError((error: unknown) =>
        of<QuoteListResult>({ kind: 'failed', message: describeError(error) }),
      ),
    );
};

export const quoteDetailResolver: ResolveFn<QuoteDetailResult> = (route) => {
  const param = route.paramMap.get('id');
  const id = parsePositiveInt(param);
  if (id === null) {
    return { kind: 'unavailable', message: `“${param}” is not a valid quote id.` };
  }
  return inject(QuotesApiService)
    .getQuoteById(id)
    .pipe(
      map((quote): QuoteDetailResult => ({ kind: 'loaded', quote })),
      catchError((error: unknown) =>
        of<QuoteDetailResult>(
          error instanceof ApiError && error.status === 404
            ? { kind: 'unavailable', message: `Quote #${id} was not found.` }
            : { kind: 'failed', message: describeError(error) },
        ),
      ),
    );
};

/** Route parameters are strings. Returns null unless the value is a whole number from 1 up. */
export function parsePositiveInt(value: string | null): number | null {
  const number = value !== null && /^[1-9]\d*$/.test(value) ? Number(value) : NaN;
  return number <= MAX_INT ? number : null;
}

function describeError(error: unknown): string {
  return error instanceof ApiError ? error.userMessage : 'Something went wrong while loading.';
}
