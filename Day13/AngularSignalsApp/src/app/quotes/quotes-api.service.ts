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
