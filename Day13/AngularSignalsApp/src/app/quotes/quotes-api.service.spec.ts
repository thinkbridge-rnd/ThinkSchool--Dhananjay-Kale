import { HttpErrorResponse, provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';

import { API_BASE_URL, PRODUCTION_API_BASE_URL } from '../core/config/api.config';
import { Quote, QuotePage } from './quote.model';
import { QuotesApiService } from './quotes-api.service';

describe('QuotesApiService', () => {
  let service: QuotesApiService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(QuotesApiService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('GETs the relative /api/quotes URL with page and size', () => {
    const page: QuotePage = { items: [{ id: 7, author: 'A', text: 'T' }], page: 2, size: 5, totalCount: 6 };
    let result: QuotePage | undefined;

    service.getQuotes(2, 5).subscribe((r) => (result = r));

    const req = http.expectOne('/api/quotes?page=2&size=5');
    expect(req.request.method).toBe('GET');
    req.flush(page);
    expect(result).toEqual(page);
  });

  it('defaults to page=1&size=20', () => {
    service.getQuotes().subscribe();
    http.expectOne('/api/quotes?page=1&size=20').flush({ items: [], page: 1, size: 20, totalCount: 0 });
  });

  it('clamps page and size to the ranges the backend accepts', () => {
    service.getQuotes(0, 500).subscribe();
    http.expectOne('/api/quotes?page=1&size=100').flush({ items: [], page: 1, size: 100, totalCount: 0 });
  });

  it('sends every request to the Azure API when that is the configured base URL', () => {
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: API_BASE_URL, useValue: PRODUCTION_API_BASE_URL },
      ],
    });
    service = TestBed.inject(QuotesApiService);
    http = TestBed.inject(HttpTestingController);
    const url = `${PRODUCTION_API_BASE_URL}/api/quotes`;

    service.getQuotes(2, 5).subscribe();
    service.getQuoteById(42).subscribe();
    service.createQuote({ author: 'A', text: 'T' }).subscribe();

    http.expectOne({ method: 'GET', url: `${url}?page=2&size=5` });
    http.expectOne({ method: 'GET', url: `${url}/42` });
    http.expectOne({ method: 'POST', url });
  });

  describe('getQuoteById', () => {
    it('GETs the relative /api/quotes/{id} URL and returns the quote', () => {
      const quote: Quote = { id: 42, author: 'Ada Lovelace', text: 'Imagination is the discovering faculty.' };
      let result: Quote | undefined;

      service.getQuoteById(42).subscribe((r) => (result = r));

      const req = http.expectOne('/api/quotes/42');
      expect(req.request.method).toBe('GET');
      expect(req.request.params.keys()).toEqual([]);
      req.flush(quote);
      expect(result).toEqual(quote);
    });

    it('surfaces a 404 as an HttpErrorResponse', () => {
      let error: unknown;

      service.getQuoteById(999).subscribe({ error: (e: unknown) => (error = e) });

      http.expectOne('/api/quotes/999').flush(null, { status: 404, statusText: 'Not Found' });
      expect(error).toBeInstanceOf(HttpErrorResponse);
      expect((error as HttpErrorResponse).status).toBe(404);
    });
  });
});
