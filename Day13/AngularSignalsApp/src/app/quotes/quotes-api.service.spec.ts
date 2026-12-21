import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';

import { QuotePage } from './quote.model';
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
});
