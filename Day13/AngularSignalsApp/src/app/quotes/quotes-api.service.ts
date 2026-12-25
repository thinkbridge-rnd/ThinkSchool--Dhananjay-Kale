import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';

import { API_BASE_URL } from '../core/config/api.config';
import { CreateQuoteRequest, Quote, QuotePage } from './quote.model';

/** The backend rejects sizes outside 1..100 with a 400 ValidationProblem. */
export const MAX_PAGE_SIZE = 100;

/**
 * Client for the Week-1 Quotes API.
 * URLs start with API_BASE_URL: relative in development, the Azure API in production builds.
 */
@Injectable({ providedIn: 'root' })
export class QuotesApiService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = `${inject(API_BASE_URL)}/api/quotes`;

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

  /** `POST /api/quotes`. The backend requires a bearer token with write access (401/403 otherwise). */
  createQuote(request: CreateQuoteRequest): Observable<Quote> {
    return this.http.post<Quote>(this.baseUrl, request);
  }
}
