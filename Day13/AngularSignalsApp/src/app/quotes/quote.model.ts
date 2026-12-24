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

/** Mirrors `CreateQuoteRequest`, the body of `POST /api/quotes`. */
export interface CreateQuoteRequest {
  readonly author: string;
  readonly text: string;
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
